using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BeenMiner
{
    public class CoinSpec
    {
        public string Code;
        public string Name;
        public string Target;
        public int MinThreads;
        public double MinVramGB;
        public string MinerName;
        public string ExeRelPath;
        public string DefaultPool;
        public bool Tls;
        public double EstDailyUsdPerUnit;
    }

    public class CoinConfigEntry
    {
        public string coin { get; set; }
        public string coinName { get; set; }
        public string target { get; set; }
        public string minerName { get; set; }
        public string exeRelPath { get; set; }
        public string wallet { get; set; }
        public string worker { get; set; }
        public string pool { get; set; }
        public bool tls { get; set; }
    }

    public class UserSetup
    {
        public string mode { get; set; }
        public int threadsHint { get; set; }
        public int cpuMaxPct { get; set; }
        public string priority { get; set; }
        public bool autoReduce { get; set; }
        public bool shadowMode { get; set; }
        public bool consentAccepted { get; set; }
        public string worker { get; set; }
        public List<CoinConfigEntry> coins { get; set; }
        public string updatedAt { get; set; }
    }

    public static class CryptoConfigHelper
    {
        private const string OuterPrefix = "BEEN1:";
        private const string InnerMagic = "BEEN_CFG_V1|";

        public static string Encrypt(string plainJson, string passphrase)
        {
            if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("Passphrase cannot be empty.");
            byte[] salt = new byte[16];
            byte[] iv = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(salt);
                rng.GetBytes(iv);
            }

            byte[] plainBytes = Encoding.UTF8.GetBytes(InnerMagic + plainJson);
            using (Rfc2898DeriveBytes kdf = new Rfc2898DeriveBytes(passphrase, salt, 100000))
            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = kdf.GetBytes(32);
                aes.IV = iv;

                using (MemoryStream ms = new MemoryStream())
                {
                    ms.Write(salt, 0, salt.Length);
                    ms.Write(iv, 0, iv.Length);
                    using (CryptoStream cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(plainBytes, 0, plainBytes.Length);
                        cs.FlushFinalBlock();
                    }
                    return OuterPrefix + Convert.ToBase64String(ms.ToArray());
                }
            }
        }

        public static string Decrypt(string encryptedPayload, string passphrase)
        {
            if (string.IsNullOrWhiteSpace(encryptedPayload)) throw new ArgumentException("Encrypted text/file is empty.");
            if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("Passphrase cannot be empty.");

            string trimmed = encryptedPayload.Trim();
            if (!trimmed.StartsWith(OuterPrefix)) throw new Exception("Invalid format (missing BEEN1: header).");
            byte[] all = Convert.FromBase64String(trimmed.Substring(OuterPrefix.Length));
            if (all.Length < 48) throw new Exception("Corrupted encrypted payload.");

            byte[] salt = new byte[16];
            byte[] iv = new byte[16];
            byte[] cipher = new byte[all.Length - 32];
            Buffer.BlockCopy(all, 0, salt, 0, 16);
            Buffer.BlockCopy(all, 16, iv, 0, 16);
            Buffer.BlockCopy(all, 32, cipher, 0, cipher.Length);

            using (Rfc2898DeriveBytes kdf = new Rfc2898DeriveBytes(passphrase, salt, 100000))
            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = kdf.GetBytes(32);
                aes.IV = iv;

                using (MemoryStream ms = new MemoryStream())
                using (CryptoStream cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Write))
                {
                    cs.Write(cipher, 0, cipher.Length);
                    cs.FlushFinalBlock();
                    string decoded = Encoding.UTF8.GetString(ms.ToArray());
                    if (!decoded.StartsWith(InnerMagic)) throw new Exception("Wrong passphrase or corrupted data.");
                    return decoded.Substring(InnerMagic.Length);
                }
            }
        }
    }

    public class EarnedStats
    {
        public double totalMinutes { get; set; }
        public double totalEstUsd { get; set; }
        public Dictionary<string, double> coinEstAmount { get; set; }
        public string lastUpdated { get; set; }
    }

    public class MainForm : Form
    {
        private const string AppVersion = "1.0.6";
        private const string LatestReleaseApi = "https://api.github.com/repos/alchemist4real/been-miner/releases/latest";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        private enum AdaptiveTier { Eco, Reduced, Standard, Boost }

        private readonly string _baseDir;
        private readonly string _configsDir;
        private readonly string _logsDir;
        private readonly string _setupPath;
        private readonly string _statsPath;
        private readonly bool _startInShadow;

        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private Timer _monitorTimer;

        private string _model = "Scanning...";
        private string _cpuName = "";
        private int _cores = 1;
        private int _threads = 1;
        private double _ramGB = 0;
        private string _gpuName = "None";
        private double _vramGB = 0;
        private string _gpuTemp = "N/A";
        private List<CoinSpec> _compatibleCoins = new List<CoinSpec>();

        private readonly List<Process> _activeMiners = new List<Process>();
        private bool _isMining = false;
        private AdaptiveTier _currentTier = AdaptiveTier.Standard;
        private int _calmStreak = 0;
        private Dictionary<int, TimeSpan> _prevProcCpu = new Dictionary<int, TimeSpan>();
        private DateTime _prevCpuSample = DateTime.MinValue;
        private DateTime _sessionStart = DateTime.MinValue;
        private UserSetup _setup;
        private EarnedStats _stats;

        private Label _lblStatusBadge;
        private Label _lblHardware;
        private Label _lblPowerTemp;
        private ComboBox _cmbMode;
        private CheckBox _chkShadow;
        private CheckedListBox _clbCoins;
        private ListBox _lstConfigCoins;
        private TextBox _txtWallet;
        private Label _lblWalletValid;
        private TextBox _txtPool;
        private TextBox _txtWorker;
        private Label _lblEarnedTotal;
        private Label _lblSessionInfo;
        private Label _lblLiveRates;
        private TextBox _txtLog;
        private Button _btnStartStop;
        private Button _btnSave;
        private Panel _pnlConfigSection;
        private Panel _pnlDashboard;
        private Label _lblSummaryConfig;
        private Button _btnToggleConfig;
        private bool _configExpanded = true;

        // Live public API rates (defaults used until fetched)
        private double _rateIdr = 16000.0;
        private double _rateEur = 0.92;
        private double _rateSgd = 1.34;
        private double _rateJpy = 150.0;
        private double _rateMyr = 4.45;
        private string _cryptoPriceLine = "Live Crypto: fetching from CoinGecko...";
        private int _rateTickCounter = 0;

        private readonly Dictionary<string, string> _draftWallets = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _draftPools = new Dictionary<string, string>();
        private bool _allowShow = true;
        private bool _consentAccepted = false;

        protected override void SetVisibleCore(bool value)
        {
            if (!_allowShow)
            {
                if (!this.IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        // White Minimalistic HD Palette
        private static readonly Color BgCanvas = Color.FromArgb(248, 250, 252);   // #F8FAFC
        private static readonly Color BgCard   = Color.FromArgb(255, 255, 255);   // #FFFFFF
        private static readonly Color BorderSubtle = Color.FromArgb(226, 232, 240); // #E2E8F0
        private static readonly Color TextPrimary  = Color.FromArgb(15, 23, 42);    // #0F172A
        private static readonly Color TextMuted    = Color.FromArgb(100, 116, 139); // #64748B
        private static readonly Color AccentSky    = Color.FromArgb(2, 132, 199);   // #0284C7
        private static readonly Color AccentGreen  = Color.FromArgb(16, 185, 129);  // #10B981

        public MainForm(bool startInShadow)
        {
            _startInShadow = startInShadow;
            if (_startInShadow) _allowShow = false;
            _baseDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrEmpty(_baseDir)) _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _configsDir = Path.Combine(_baseDir, "configs");
            _logsDir = Path.Combine(_baseDir, "logs");
            Directory.CreateDirectory(_configsDir);
            Directory.CreateDirectory(_logsDir);
            Directory.CreateDirectory(Path.Combine(_baseDir, "miners"));
            _setupPath = Path.Combine(_configsDir, "user-setup.json");
            _statsPath = Path.Combine(_logsDir, "earned-stats.json");

            InitializeComponent();
            InitializeTray();
            LoadStats();

            if (_startInShadow)
            {
                this.ShowInTaskbar = false;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    DiagnoseHardware();
                    this.BeginInvoke(new Action(delegate
                    {
                        LoadSetup();
                        RefreshEarnedPanel();
                        StartMining(true);
                        CheckForUpdatesAsync(true);
                        FetchLiveRatesAsync();
                    }));
                });
            }
            else
            {
                this.Shown += delegate
                {
                    _lblHardware.Text = "Scanning laptop hardware (CPU, GPU, RAM)...";
                    Application.DoEvents();
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        DiagnoseHardware();
                        this.BeginInvoke(new Action(delegate
                        {
                            LoadSetup();
                            RefreshEarnedPanel();
                            CheckForUpdatesAsync(true);
                            FetchLiveRatesAsync();
                        }));
                    });
                };
            }

            _monitorTimer = new Timer();
            _monitorTimer.Interval = 5000;
            _monitorTimer.Tick += MonitorTimer_Tick;
            _monitorTimer.Start();
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.Text = "Been Miner";
            this.AutoScaleMode = AutoScaleMode.Font;
            this.ClientSize = new Size(880, 486);
            this.MinimumSize = new Size(896, 525);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = BgCanvas;
            this.ForeColor = TextPrimary;
            this.Font = new Font("Segoe UI", 9.5f);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // White Minimalist Header (64px)
            Panel pnlHeader = new Panel();
            pnlHeader.Size = new Size(880, 64);
            pnlHeader.Dock = DockStyle.Top;
            pnlHeader.BackColor = BgCard;
            pnlHeader.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.DrawLine(new Pen(BorderSubtle, 1), 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
            };

            PictureBox picLogo = new PictureBox();
            picLogo.Size = new Size(38, 38);
            picLogo.Location = new Point(20, 13);
            picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            try
            {
                Icon appIco = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIco != null) picLogo.Image = appIco.ToBitmap();
            }
            catch { }

            Label lblTitle = new Label();
            lblTitle.Text = "Been Miner";
            lblTitle.Font = new Font("Segoe UI Semibold", 15f, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(68, 9);

            Label lblSub = new Label();
            lblSub.Text = "v" + AppVersion + "  |  Minimalist Hardware-Aware Crypto Dashboard";
            lblSub.Font = new Font("Segoe UI", 8.5f);
            lblSub.ForeColor = TextMuted;
            lblSub.AutoSize = true;
            lblSub.Location = new Point(70, 36);

            FlowLayoutPanel pnlHeaderRight = new FlowLayoutPanel();
            pnlHeaderRight.Dock = DockStyle.Right;
            pnlHeaderRight.AutoSize = true;
            pnlHeaderRight.WrapContents = false;
            pnlHeaderRight.FlowDirection = FlowDirection.RightToLeft;
            pnlHeaderRight.Padding = new Padding(0, 17, 20, 0);
            pnlHeaderRight.BackColor = Color.Transparent;

            _lblStatusBadge = new Label();
            _lblStatusBadge.Text = "IDLE";
            _lblStatusBadge.Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold);
            _lblStatusBadge.BackColor = Color.FromArgb(241, 245, 249);
            _lblStatusBadge.ForeColor = TextMuted;
            _lblStatusBadge.AutoSize = false;
            _lblStatusBadge.Size = new Size(150, 30);
            _lblStatusBadge.TextAlign = ContentAlignment.MiddleCenter;
            _lblStatusBadge.Margin = new Padding(10, 0, 0, 0);

            Button btnUpdate = new Button();
            btnUpdate.Text = "Update App";
            btnUpdate.Size = new Size(112, 30);
            btnUpdate.FlatStyle = FlatStyle.Flat;
            btnUpdate.FlatAppearance.BorderColor = BorderSubtle;
            btnUpdate.BackColor = BgCanvas;
            btnUpdate.ForeColor = TextPrimary;
            btnUpdate.Font = new Font("Segoe UI Semibold", 8.5f);
            btnUpdate.Margin = new Padding(0, 0, 0, 0);
            btnUpdate.Click += delegate { CheckForUpdatesAsync(false); };

            pnlHeaderRight.Controls.Add(_lblStatusBadge);
            pnlHeaderRight.Controls.Add(btnUpdate);

            pnlHeader.Controls.Add(picLogo);
            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(lblSub);
            pnlHeader.Controls.Add(pnlHeaderRight);

            // Hardware Banner (48px)
            Panel pnlHw = new Panel();
            pnlHw.Size = new Size(880, 48);
            pnlHw.Dock = DockStyle.Top;
            pnlHw.BackColor = BgCanvas;
            pnlHw.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.DrawLine(new Pen(BorderSubtle, 1), 0, pnlHw.Height - 1, pnlHw.Width, pnlHw.Height - 1);
            };

            _lblHardware = new Label();
            _lblHardware.Text = "Scanning hardware...";
            _lblHardware.Location = new Point(20, 6);
            _lblHardware.AutoSize = false;
            _lblHardware.AutoEllipsis = true;
            _lblHardware.Size = new Size(698, 18);
            _lblHardware.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblHardware.ForeColor = TextPrimary;
            _lblHardware.Font = new Font("Segoe UI Semibold", 9f);

            _lblPowerTemp = new Label();
            _lblPowerTemp.Text = "Power & Temp: checking...";
            _lblPowerTemp.Location = new Point(20, 25);
            _lblPowerTemp.AutoSize = false;
            _lblPowerTemp.AutoEllipsis = true;
            _lblPowerTemp.Size = new Size(698, 17);
            _lblPowerTemp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblPowerTemp.ForeColor = TextMuted;
            _lblPowerTemp.Font = new Font("Segoe UI", 8.5f);

            Button btnDiag = new Button();
            btnDiag.Text = "Re-Diagnose";
            btnDiag.Size = new Size(126, 30);
            btnDiag.Location = new Point(734, 9);
            btnDiag.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnDiag.FlatStyle = FlatStyle.Flat;
            btnDiag.FlatAppearance.BorderColor = BorderSubtle;
            btnDiag.BackColor = BgCard;
            btnDiag.ForeColor = TextPrimary;
            btnDiag.Font = new Font("Segoe UI Semibold", 8.5f);
            btnDiag.Click += delegate { DiagnoseHardware(); PopulateCoinLists(); };

            pnlHw.Controls.Add(_lblHardware);
            pnlHw.Controls.Add(_lblPowerTemp);
            pnlHw.Controls.Add(btnDiag);

            // Summary & View-Switch Bar (44px, right button flush at X=734..860)
            Panel pnlSummaryBar = new Panel();
            pnlSummaryBar.Size = new Size(880, 44);
            pnlSummaryBar.Dock = DockStyle.Top;
            pnlSummaryBar.BackColor = BgCard;
            pnlSummaryBar.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.DrawLine(new Pen(BorderSubtle, 1), 0, pnlSummaryBar.Height - 1, pnlSummaryBar.Width, pnlSummaryBar.Height - 1);
            };

            _lblSummaryConfig = new Label();
            _lblSummaryConfig.Text = "Profile: Not configured yet — set up Mode, Cryptos & Wallet below.";
            _lblSummaryConfig.Location = new Point(20, 12);
            _lblSummaryConfig.AutoSize = false;
            _lblSummaryConfig.AutoEllipsis = true;
            _lblSummaryConfig.Size = new Size(698, 20);
            _lblSummaryConfig.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _lblSummaryConfig.ForeColor = TextPrimary;
            _lblSummaryConfig.Font = new Font("Segoe UI Semibold", 9f);

            _btnToggleConfig = new Button();
            _btnToggleConfig.Text = "Dashboard";
            _btnToggleConfig.Size = new Size(126, 30);
            _btnToggleConfig.Location = new Point(734, 7);
            _btnToggleConfig.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnToggleConfig.FlatStyle = FlatStyle.Flat;
            _btnToggleConfig.FlatAppearance.BorderColor = BorderSubtle;
            _btnToggleConfig.BackColor = BgCanvas;
            _btnToggleConfig.ForeColor = TextPrimary;
            _btnToggleConfig.Font = new Font("Segoe UI Semibold", 8.5f);
            _btnToggleConfig.Click += delegate { SetConfigExpanded(!_configExpanded); };

            pnlSummaryBar.Controls.Add(_lblSummaryConfig);
            pnlSummaryBar.Controls.Add(_btnToggleConfig);

            // View 1: Configuration Section (Dock = Fill, 880 x 330, symmetrical 412px + 16px + 412px = 840px)
            _pnlConfigSection = new Panel();
            _pnlConfigSection.Size = new Size(880, 330);
            _pnlConfigSection.Dock = DockStyle.Fill;
            _pnlConfigSection.BackColor = BgCanvas;

            // Card 1: Intensity & Shadow Mode (X=20..432, Y=12..134)
            GroupBox grpMode = CreateMinimalCard("1. Intensity & Shadow Mode", new Point(20, 12), new Size(412, 122));
            Label lblMode = new Label();
            lblMode.Text = "Intensity:";
            lblMode.ForeColor = TextPrimary;
            lblMode.Location = new Point(14, 26);
            lblMode.AutoSize = true;

            _cmbMode = new ComboBox();
            _cmbMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMode.Location = new Point(82, 23);
            _cmbMode.Size = new Size(316, 26);
            _cmbMode.BackColor = BgCard;
            _cmbMode.ForeColor = TextPrimary;
            _cmbMode.Items.Add("Hard - Budget Laptop / Full Throttle (100% CPU)");
            _cmbMode.Items.Add("Auto - Smart Adaptive (Auto Boost & Reduce)");
            _cmbMode.Items.Add("Low - Quiet & Cool (50% threads, low heat)");
            _cmbMode.SelectedIndex = 1;

            _chkShadow = new CheckBox();
            _chkShadow.Text = "Shadow Mode (Silent auto-start in System Tray)";
            _chkShadow.ForeColor = TextPrimary;
            _chkShadow.Location = new Point(14, 60);
            _chkShadow.Size = new Size(384, 24);

            Label lblShadowNote = new Label();
            lblShadowNote.Text = "Auto-runs invisibly on Windows startup via Tray.";
            lblShadowNote.ForeColor = TextMuted;
            lblShadowNote.Font = new Font("Segoe UI", 8f);
            lblShadowNote.Location = new Point(14, 88);
            lblShadowNote.AutoSize = false;
            lblShadowNote.Size = new Size(384, 20);

            grpMode.Controls.Add(lblMode);
            grpMode.Controls.Add(_cmbMode);
            grpMode.Controls.Add(_chkShadow);
            grpMode.Controls.Add(lblShadowNote);

            // Card 2: Compatible Cryptos (X=20..432, Y=142..316)
            GroupBox grpCoins = CreateMinimalCard("2. Multiple Compatible Cryptos", new Point(20, 142), new Size(412, 174));
            _clbCoins = new CheckedListBox();
            _clbCoins.Location = new Point(14, 24);
            _clbCoins.Size = new Size(384, 138);
            _clbCoins.BackColor = BgCanvas;
            _clbCoins.ForeColor = TextPrimary;
            _clbCoins.BorderStyle = BorderStyle.FixedSingle;
            _clbCoins.CheckOnClick = true;
            _clbCoins.ItemCheck += ClbCoins_ItemCheck;
            grpCoins.Controls.Add(_clbCoins);

            // Card 3: Wallet & Pool Configuration (X=448..860, Y=12..316)
            GroupBox grpWallet = CreateMinimalCard("3. Wallet & Pool Configuration", new Point(448, 12), new Size(412, 304));
            grpWallet.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _lstConfigCoins = new ListBox();
            _lstConfigCoins.Location = new Point(14, 24);
            _lstConfigCoins.Size = new Size(96, 266);
            _lstConfigCoins.BackColor = BgCanvas;
            _lstConfigCoins.ForeColor = TextPrimary;
            _lstConfigCoins.BorderStyle = BorderStyle.FixedSingle;
            _lstConfigCoins.SelectedIndexChanged += LstConfigCoins_SelectedIndexChanged;

            Label lblW = new Label();
            lblW.Text = "Wallet Address:";
            lblW.ForeColor = TextPrimary;
            lblW.Location = new Point(122, 22);
            lblW.AutoSize = true;

            _txtWallet = new TextBox();
            _txtWallet.Location = new Point(122, 42);
            _txtWallet.Size = new Size(276, 24);
            _txtWallet.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtWallet.BackColor = BgCanvas;
            _txtWallet.ForeColor = TextPrimary;
            _txtWallet.BorderStyle = BorderStyle.FixedSingle;
            _txtWallet.TextChanged += DraftField_Changed;

            _lblWalletValid = new Label();
            _lblWalletValid.Text = "";
            _lblWalletValid.Font = new Font("Segoe UI", 7.5f);
            _lblWalletValid.Location = new Point(122, 67);
            _lblWalletValid.AutoSize = false;
            _lblWalletValid.AutoEllipsis = true;
            _lblWalletValid.Size = new Size(276, 16);
            _lblWalletValid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            Label lblP = new Label();
            lblP.Text = "Pool URL:";
            lblP.ForeColor = TextPrimary;
            lblP.Location = new Point(122, 88);
            lblP.AutoSize = true;

            _txtPool = new TextBox();
            _txtPool.Location = new Point(122, 108);
            _txtPool.Size = new Size(276, 24);
            _txtPool.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtPool.BackColor = BgCanvas;
            _txtPool.ForeColor = TextPrimary;
            _txtPool.BorderStyle = BorderStyle.FixedSingle;
            _txtPool.TextChanged += DraftField_Changed;

            Label lblWk = new Label();
            lblWk.Text = "Worker Name:";
            lblWk.ForeColor = TextPrimary;
            lblWk.Location = new Point(122, 140);
            lblWk.AutoSize = true;

            _txtWorker = new TextBox();
            _txtWorker.Location = new Point(122, 160);
            _txtWorker.Size = new Size(144, 24);
            _txtWorker.BackColor = BgCanvas;
            _txtWorker.ForeColor = TextPrimary;
            _txtWorker.BorderStyle = BorderStyle.FixedSingle;
            _txtWorker.Text = Environment.MachineName;

            _btnSave = new Button();
            _btnSave.Text = "Save & Apply";
            _btnSave.Location = new Point(274, 158);
            _btnSave.Size = new Size(124, 28);
            _btnSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnSave.FlatStyle = FlatStyle.Flat;
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.BackColor = AccentSky;
            _btnSave.ForeColor = Color.White;
            _btnSave.Font = new Font("Segoe UI Semibold", 9f);
            _btnSave.Click += delegate { SaveSetupFromUI(true); };

            Label lblEncNote = new Label();
            lblEncNote.Text = "Encrypted Backup (100% Local AES-256):";
            lblEncNote.ForeColor = TextMuted;
            lblEncNote.Font = new Font("Segoe UI", 8f);
            lblEncNote.Location = new Point(122, 204);
            lblEncNote.AutoSize = true;

            Button btnImportEnc = new Button();
            btnImportEnc.Text = "Import Encrypted";
            btnImportEnc.Location = new Point(122, 226);
            btnImportEnc.Size = new Size(134, 32);
            btnImportEnc.FlatStyle = FlatStyle.Flat;
            btnImportEnc.FlatAppearance.BorderColor = BorderSubtle;
            btnImportEnc.BackColor = BgCanvas;
            btnImportEnc.ForeColor = TextPrimary;
            btnImportEnc.Click += delegate { ShowImportEncryptedDialog(); };

            Button btnExportEnc = new Button();
            btnExportEnc.Text = "Export Encrypted";
            btnExportEnc.Location = new Point(264, 226);
            btnExportEnc.Size = new Size(134, 32);
            btnExportEnc.FlatStyle = FlatStyle.Flat;
            btnExportEnc.FlatAppearance.BorderColor = BorderSubtle;
            btnExportEnc.BackColor = BgCanvas;
            btnExportEnc.ForeColor = TextPrimary;
            btnExportEnc.Click += delegate { ShowExportEncryptedDialog(); };

            Label lblLocalOnly = new Label();
            lblLocalOnly.Text = "100% local-only. Never uploaded to any server.";
            lblLocalOnly.ForeColor = TextMuted;
            lblLocalOnly.Font = new Font("Segoe UI", 8f);
            lblLocalOnly.Location = new Point(122, 268);
            lblLocalOnly.AutoSize = false;
            lblLocalOnly.AutoEllipsis = true;
            lblLocalOnly.Size = new Size(276, 18);

            grpWallet.Controls.Add(_lstConfigCoins);
            grpWallet.Controls.Add(lblW);
            grpWallet.Controls.Add(_txtWallet);
            grpWallet.Controls.Add(_lblWalletValid);
            grpWallet.Controls.Add(lblP);
            grpWallet.Controls.Add(_txtPool);
            grpWallet.Controls.Add(lblWk);
            grpWallet.Controls.Add(_txtWorker);
            grpWallet.Controls.Add(_btnSave);
            grpWallet.Controls.Add(lblEncNote);
            grpWallet.Controls.Add(btnImportEnc);
            grpWallet.Controls.Add(btnExportEnc);
            grpWallet.Controls.Add(lblLocalOnly);

            _pnlConfigSection.Controls.Add(grpMode);
            _pnlConfigSection.Controls.Add(grpCoins);
            _pnlConfigSection.Controls.Add(grpWallet);

            // View 2: Main Dashboard Panel (Dock = Fill, 880 x 330)
            _pnlDashboard = new Panel();
            _pnlDashboard.Size = new Size(880, 330);
            _pnlDashboard.Dock = DockStyle.Fill;
            _pnlDashboard.BackColor = BgCanvas;
            _pnlDashboard.Visible = false;

            // Card 4: Crypto Earned Dashboard (X=20..860, Y=12..130)
            GroupBox grpEarned = CreateMinimalCard("Crypto Earned & Live Multi-Currency", new Point(20, 12), new Size(840, 118));
            grpEarned.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _lblEarnedTotal = new Label();
            _lblEarnedTotal.Text = "Total Asset: Rp 0 IDR ($0.00000)";
            _lblEarnedTotal.Font = new Font("Segoe UI Semibold", 12.5f, FontStyle.Bold);
            _lblEarnedTotal.ForeColor = AccentGreen;
            _lblEarnedTotal.Location = new Point(14, 22);
            _lblEarnedTotal.AutoSize = false;
            _lblEarnedTotal.AutoEllipsis = true;
            _lblEarnedTotal.Size = new Size(684, 26);
            _lblEarnedTotal.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            Button btnRefreshRates = new Button();
            btnRefreshRates.Text = "Refresh Rates";
            btnRefreshRates.Size = new Size(118, 28);
            btnRefreshRates.Location = new Point(708, 21);
            btnRefreshRates.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnRefreshRates.FlatStyle = FlatStyle.Flat;
            btnRefreshRates.FlatAppearance.BorderColor = BorderSubtle;
            btnRefreshRates.BackColor = BgCanvas;
            btnRefreshRates.ForeColor = TextPrimary;
            btnRefreshRates.Font = new Font("Segoe UI Semibold", 8.5f);
            btnRefreshRates.Click += delegate { FetchLiveRatesAsync(); };

            _lblSessionInfo = new Label();
            _lblSessionInfo.Text = "Session: 0.0 min | Total: 0.0 min";
            _lblSessionInfo.ForeColor = TextPrimary;
            _lblSessionInfo.Font = new Font("Segoe UI", 9f);
            _lblSessionInfo.Location = new Point(14, 52);
            _lblSessionInfo.AutoSize = false;
            _lblSessionInfo.AutoEllipsis = true;
            _lblSessionInfo.Size = new Size(812, 20);
            _lblSessionInfo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _lblLiveRates = new Label();
            _lblLiveRates.Text = "Live Rates: fetching...";
            _lblLiveRates.ForeColor = TextMuted;
            _lblLiveRates.Font = new Font("Segoe UI", 8.5f);
            _lblLiveRates.Location = new Point(14, 74);
            _lblLiveRates.AutoSize = false;
            _lblLiveRates.Size = new Size(812, 36);
            _lblLiveRates.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            grpEarned.Controls.Add(_lblEarnedTotal);
            grpEarned.Controls.Add(btnRefreshRates);
            grpEarned.Controls.Add(_lblSessionInfo);
            grpEarned.Controls.Add(_lblLiveRates);

            // Action Buttons + Log (X=20..860)
            _btnStartStop = new Button();
            _btnStartStop.Text = "START MINING";
            _btnStartStop.Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold);
            _btnStartStop.Location = new Point(20, 140);
            _btnStartStop.Size = new Size(210, 38);
            _btnStartStop.FlatStyle = FlatStyle.Flat;
            _btnStartStop.FlatAppearance.BorderSize = 0;
            _btnStartStop.BackColor = TextPrimary;
            _btnStartStop.ForeColor = Color.White;
            _btnStartStop.Click += BtnStartStop_Click;

            Button btnHideTray = new Button();
            btnHideTray.Text = "Hide to Tray (Shadow)";
            btnHideTray.Location = new Point(242, 140);
            btnHideTray.Size = new Size(190, 38);
            btnHideTray.FlatStyle = FlatStyle.Flat;
            btnHideTray.FlatAppearance.BorderColor = BorderSubtle;
            btnHideTray.BackColor = BgCard;
            btnHideTray.ForeColor = TextPrimary;
            btnHideTray.Click += delegate { MinimizeToTray(); };

            Button btnClearLog = new Button();
            btnClearLog.Text = "Clear Log";
            btnClearLog.Location = new Point(734, 140);
            btnClearLog.Size = new Size(126, 38);
            btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClearLog.FlatStyle = FlatStyle.Flat;
            btnClearLog.FlatAppearance.BorderColor = BorderSubtle;
            btnClearLog.BackColor = BgCard;
            btnClearLog.ForeColor = TextMuted;
            btnClearLog.Click += delegate { _txtLog.Clear(); };

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.Location = new Point(20, 188);
            _txtLog.Size = new Size(840, 128);
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _txtLog.BackColor = BgCard;
            _txtLog.ForeColor = TextMuted;
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Font = new Font("Consolas", 8.5f);

            _pnlDashboard.Controls.Add(grpEarned);
            _pnlDashboard.Controls.Add(_btnStartStop);
            _pnlDashboard.Controls.Add(btnHideTray);
            _pnlDashboard.Controls.Add(btnClearLog);
            _pnlDashboard.Controls.Add(_txtLog);

            // Add docked controls (bottom-to-top z-order for DockStyle.Top!)
            this.Controls.Add(_pnlDashboard);
            this.Controls.Add(_pnlConfigSection);
            this.Controls.Add(pnlSummaryBar);
            this.Controls.Add(pnlHw);
            this.Controls.Add(pnlHeader);
            this.ResumeLayout(true);
            this.FormClosing += MainForm_FormClosing;
        }

        private void SetConfigExpanded(bool expanded)
        {
            _configExpanded = expanded;
            if (_pnlConfigSection != null) _pnlConfigSection.Visible = expanded;
            if (_pnlDashboard != null) _pnlDashboard.Visible = !expanded;
            if (_btnToggleConfig != null) _btnToggleConfig.Text = expanded ? "Dashboard ▶" : "Edit Config ▾";
        }

        private void UpdateSummaryBar()
        {
            if (_lblSummaryConfig == null) return;
            if (_setup == null || _setup.coins == null || _setup.coins.Count == 0)
            {
                _lblSummaryConfig.Text = "Profile: Not configured yet — set up Mode, Cryptos & Wallet.";
                return;
            }
            List<string> codes = new List<string>();
            foreach (CoinConfigEntry c in _setup.coins) codes.Add(c.coin);
            _lblSummaryConfig.Text = string.Format("Active Profile: {0} Mode  |  Shadow: {1}  |  Coins ({2}): {3}  |  Worker: {4}",
                _setup.mode, _setup.shadowMode ? "ON" : "OFF", codes.Count, string.Join(", ", codes.ToArray()), _setup.worker);
        }

        private GroupBox CreateMinimalCard(string title, Point loc, Size sz)
        {
            GroupBox gb = new GroupBox();
            gb.Text = title;
            gb.Location = loc;
            gb.Size = sz;
            gb.BackColor = BgCard;
            gb.ForeColor = TextPrimary;
            gb.Font = new Font("Segoe UI Semibold", 9.5f);
            return gb;
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Items.Add("Open Been Miner Dashboard", null, delegate { RestoreFromTray(); });
            _trayMenu.Items.Add("Start / Stop Mining", null, delegate { BtnStartStop_Click(this, EventArgs.Empty); });
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Exit Been Miner", null, delegate
            {
                StopMining();
                _trayIcon.Visible = false;
                Application.Exit();
            });

            _trayIcon = new NotifyIcon();
            _trayIcon.Text = "Been Miner";
            try { _trayIcon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { _trayIcon.Icon = SystemIcons.Application; }
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
        }

        private void MinimizeToTray()
        {
            this.Hide();
            this.ShowInTaskbar = false;
            _trayIcon.ShowBalloonTip(1500, "Been Miner", "Running in Shadow / Tray mode. Double-click icon to open.", ToolTipIcon.Info);
        }

        private void RestoreFromTray()
        {
            _allowShow = true;
            this.Show();
            this.ShowInTaskbar = true;
            this.WindowState = FormWindowState.Normal;
            this.BringToFront();
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && _chkShadow.Checked)
            {
                e.Cancel = true;
                MinimizeToTray();
                return;
            }
            StopMining();
            if (_trayIcon != null) _trayIcon.Visible = false;
        }

        private List<CoinSpec> GetCoinCatalog()
        {
            return new List<CoinSpec>
            {
                new CoinSpec { Code="XMR", Name="Monero (RandomX)", Target="CPU", MinThreads=1, MinVramGB=0, MinerName="xmrig", ExeRelPath="miners\\xmrig\\xmrig.exe", DefaultPool="pool.supportxmr.com:443", Tls=true, EstDailyUsdPerUnit=0.035 },
                new CoinSpec { Code="VRSC", Name="VerusCoin (VerusHash)", Target="CPU", MinThreads=1, MinVramGB=0, MinerName="hellminer", ExeRelPath="miners\\hellminer\\hellminer.exe", DefaultPool="na.luckpool.net:3956", Tls=false, EstDailyUsdPerUnit=0.025 },
                new CoinSpec { Code="RTM", Name="Raptoreum (GhostRider)", Target="CPU", MinThreads=2, MinVramGB=0, MinerName="cpuminer-gr", ExeRelPath="miners\\cpuminer-gr\\cpuminer-avx2.exe", DefaultPool="stratum+tcps://us.flockpool.com:5555", Tls=true, EstDailyUsdPerUnit=0.02 },
                new CoinSpec { Code="BTC_NICEHASH", Name="Bitcoin Payout (NiceHash XMR)", Target="CPU", MinThreads=1, MinVramGB=0, MinerName="xmrig", ExeRelPath="miners\\xmrig\\xmrig.exe", DefaultPool="randomxmonero.auto.nicehash.com:9200", Tls=false, EstDailyUsdPerUnit=0.035 },
                new CoinSpec { Code="ERG", Name="Ergo (Autolykos2)", Target="GPU", MinThreads=1, MinVramGB=3.0, MinerName="lolMiner", ExeRelPath="miners\\lolMiner\\lolMiner.exe", DefaultPool="erg.2miners.com:8888", Tls=false, EstDailyUsdPerUnit=0.06 },
                new CoinSpec { Code="RVN", Name="Ravencoin (KawPow)", Target="GPU", MinThreads=1, MinVramGB=4.5, MinerName="rigel", ExeRelPath="miners\\rigel\\rigel.exe", DefaultPool="rvn.2miners.com:6060", Tls=false, EstDailyUsdPerUnit=0.08 }
            };
        }

        private void DiagnoseHardware()
        {
            try
            {
                foreach (ManagementObject obj in new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem").Get())
                {
                    _model = string.Format("{0} {1}", obj["Manufacturer"], obj["Model"]).Trim();
                    _ramGB = Math.Round(Convert.ToDouble(obj["TotalPhysicalMemory"]) / (1024.0 * 1024.0 * 1024.0), 2);
                }
                foreach (ManagementObject obj in new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor").Get())
                {
                    _cpuName = Convert.ToString(obj["Name"]).Trim();
                    _cores = Convert.ToInt32(obj["NumberOfCores"]);
                    _threads = Convert.ToInt32(obj["NumberOfLogicalProcessors"]);
                    break;
                }
            }
            catch { }

            _vramGB = 0;
            _gpuName = "Integrated / None";
            _gpuTemp = "N/A";
            try
            {
                Process p = new Process();
                p.StartInfo.FileName = "nvidia-smi";
                p.StartInfo.Arguments = "--query-gpu=name,memory.total,temperature.gpu --format=csv,noheader,nounits";
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.CreateNoWindow = true;
                p.Start();
                string outStr = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(3000);
                if (!string.IsNullOrEmpty(outStr))
                {
                    string[] parts = outStr.Split(',');
                    if (parts.Length >= 2)
                    {
                        _gpuName = parts[0].Trim();
                        double mib;
                        if (double.TryParse(parts[1].Trim(), out mib)) _vramGB = Math.Round(mib / 1024.0, 2);
                        if (parts.Length >= 3) _gpuTemp = parts[2].Trim() + " C";
                    }
                }
            }
            catch { }

            _compatibleCoins.Clear();
            foreach (CoinSpec c in GetCoinCatalog())
            {
                if (c.Target == "CPU" && _threads >= c.MinThreads) _compatibleCoins.Add(c);
                else if (c.Target == "GPU" && _vramGB >= c.MinVramGB) _compatibleCoins.Add(c);
            }

            string hwText = string.Format("{0}  |  {1} ({2}C/{3}T)  |  {4} GB RAM  |  GPU: {5} ({6} GB)", _model, _cpuName, _cores, _threads, _ramGB, _gpuName, _vramGB);
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(delegate
                {
                    _lblHardware.Text = hwText;
                    UpdatePowerTempLabel();
                    Log(string.Format("Diagnosed: {0} | Compatible coins: {1}", _model, _compatibleCoins.Count));
                }));
            }
            else
            {
                _lblHardware.Text = hwText;
                UpdatePowerTempLabel();
                Log(string.Format("Diagnosed: {0} | Compatible coins: {1}", _model, _compatibleCoins.Count));
            }
        }

        private void UpdatePowerTempLabel()
        {
            string ac = "AC / Desktop";
            try
            {
                foreach (ManagementObject b in new ManagementObjectSearcher("SELECT BatteryStatus, EstimatedChargeRemaining FROM Win32_Battery").Get())
                {
                    int st = Convert.ToInt32(b["BatteryStatus"]);
                    int pct = Convert.ToInt32(b["EstimatedChargeRemaining"]);
                    ac = (st == 2 ? "AC Plugged In" : "On Battery") + " (" + pct + "%)";
                    break;
                }
            }
            catch { }
            _lblPowerTemp.Text = string.Format("Power: {0}  |  GPU Temp: {1}", ac, _gpuTemp);
        }

        private void PopulateCoinLists()
        {
            _clbCoins.Items.Clear();
            foreach (CoinSpec c in _compatibleCoins)
            {
                _clbCoins.Items.Add(string.Format("{0} - {1} [{2}]", c.Code, c.Name, c.Target));
            }
        }

        private void LoadSetup()
        {
            PopulateCoinLists();
            if (!File.Exists(_setupPath))
            {
                if (_clbCoins.Items.Count > 0) _clbCoins.SetItemChecked(0, true);
                return;
            }
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                _setup = js.Deserialize<UserSetup>(File.ReadAllText(_setupPath));
                if (_setup == null) return;

                if (_setup.mode == "Hard") _cmbMode.SelectedIndex = 0;
                else if (_setup.mode == "Low") _cmbMode.SelectedIndex = 2;
                else _cmbMode.SelectedIndex = 1;

                _chkShadow.Checked = _setup.shadowMode;
                _consentAccepted = _setup.consentAccepted;
                if (!string.IsNullOrEmpty(_setup.worker)) _txtWorker.Text = _setup.worker;

                if (_setup.coins != null)
                {
                    foreach (CoinConfigEntry entry in _setup.coins)
                    {
                        _draftWallets[entry.coin] = entry.wallet ?? "";
                        _draftPools[entry.coin] = entry.pool ?? "";
                        for (int i = 0; i < _compatibleCoins.Count; i++)
                        {
                            if (_compatibleCoins[i].Code == entry.coin)
                                _clbCoins.SetItemChecked(i, true);
                        }
                    }
                }
                RefreshConfigCoinSelector();
                UpdateSummaryBar();
                if (_setup.coins != null && _setup.coins.Count > 0) SetConfigExpanded(false);
            }
            catch (Exception ex)
            {
                Log("LoadSetup error: " + ex.Message);
            }
        }

        private void ClbCoins_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            BeginInvoke(new Action(RefreshConfigCoinSelector));
        }

        private void RefreshConfigCoinSelector()
        {
            string prev = _lstConfigCoins.SelectedItem as string;
            _lstConfigCoins.Items.Clear();
            foreach (int idx in _clbCoins.CheckedIndices)
            {
                _lstConfigCoins.Items.Add(_compatibleCoins[idx].Code);
            }
            if (_lstConfigCoins.Items.Count > 0)
            {
                int sel = prev != null ? _lstConfigCoins.Items.IndexOf(prev) : 0;
                _lstConfigCoins.SelectedIndex = sel >= 0 ? sel : 0;
            }
            else
            {
                _txtWallet.Text = "";
                _txtPool.Text = "";
            }
        }

        private void LstConfigCoins_SelectedIndexChanged(object sender, EventArgs e)
        {
            string code = _lstConfigCoins.SelectedItem as string;
            if (string.IsNullOrEmpty(code)) return;
            CoinSpec spec = _compatibleCoins.Find(delegate(CoinSpec c) { return c.Code == code; });
            _txtWallet.Text = _draftWallets.ContainsKey(code) ? _draftWallets[code] : "";
            _txtPool.Text = _draftPools.ContainsKey(code) ? _draftPools[code] : (spec != null ? spec.DefaultPool : "");
            UpdateWalletValidationLabel(code, _txtWallet.Text);
        }

        private void DraftField_Changed(object sender, EventArgs e)
        {
            string code = _lstConfigCoins.SelectedItem as string;
            if (string.IsNullOrEmpty(code)) return;
            _draftWallets[code] = _txtWallet.Text.Trim();
            _draftPools[code] = _txtPool.Text.Trim();
            UpdateWalletValidationLabel(code, _txtWallet.Text.Trim());
        }

        private bool ValidateWalletAddress(string coin, string wallet, out string message)
        {
            if (string.IsNullOrWhiteSpace(wallet))
            {
                message = "Wallet address is empty.";
                return false;
            }
            if (wallet.IndexOf(' ') >= 0)
            {
                message = "Wallet address cannot contain spaces.";
                return false;
            }
            if (coin == "XMR")
            {
                if ((wallet.StartsWith("4") || wallet.StartsWith("8")) && (wallet.Length == 95 || wallet.Length == 106))
                {
                    message = "Valid Monero (XMR) address.";
                    return true;
                }
                message = "Invalid XMR: must start with 4 or 8 (95 or 106 chars).";
                return false;
            }
            if (coin == "BTC_NICEHASH")
            {
                if ((wallet.StartsWith("NH") && wallet.Length >= 30) ||
                    (wallet.StartsWith("bc1") && wallet.Length >= 42 && wallet.Length <= 62) ||
                    ((wallet.StartsWith("1") || wallet.StartsWith("3")) && wallet.Length >= 26 && wallet.Length <= 35))
                {
                    message = "Valid BTC / NiceHash address.";
                    return true;
                }
                message = "Invalid BTC/NiceHash: start with NH, 1, 3, or bc1.";
                return false;
            }
            if (coin == "ERG")
            {
                if (wallet.StartsWith("9") && wallet.Length >= 45 && wallet.Length <= 55)
                {
                    message = "Valid Ergo (ERG) address.";
                    return true;
                }
                message = "Invalid ERG: mainnet address starts with 9 (~51 chars).";
                return false;
            }
            if (coin == "VRSC" || coin == "RTM" || coin == "RVN")
            {
                if (wallet.StartsWith("R") && wallet.Length >= 30 && wallet.Length <= 36)
                {
                    message = "Valid " + coin + " address.";
                    return true;
                }
                message = "Invalid " + coin + ": address must start with R (~34 chars).";
                return false;
            }
            message = "Format OK.";
            return true;
        }

        private void UpdateWalletValidationLabel(string coin, string wallet)
        {
            if (_lblWalletValid == null) return;
            if (string.IsNullOrWhiteSpace(wallet))
            {
                _lblWalletValid.Text = "Enter a valid " + coin + " wallet address.";
                _lblWalletValid.ForeColor = TextMuted;
                return;
            }
            string msg;
            bool ok = ValidateWalletAddress(coin, wallet, out msg);
            _lblWalletValid.Text = msg;
            _lblWalletValid.ForeColor = ok ? AccentGreen : Color.FromArgb(220, 38, 38);
        }

        private bool EnsureInformedConsent()
        {
            if (_consentAccepted) return true;
            using (Form dlg = new Form())
            {
                dlg.Text = "Informed Consent & Local-Only Privacy";
                dlg.Size = new Size(520, 340);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = BgCard;
                dlg.ForeColor = TextPrimary;
                dlg.Font = new Font("Segoe UI", 9.5f);

                Label hdr = new Label();
                hdr.Text = "Privacy & Informed Consent";
                hdr.Font = new Font("Segoe UI Semibold", 12f, FontStyle.Bold);
                hdr.Location = new Point(20, 16);
                hdr.AutoSize = true;

                TextBox body = new TextBox();
                body.Multiline = true;
                body.ReadOnly = true;
                body.BorderStyle = BorderStyle.FixedSingle;
                body.BackColor = BgCanvas;
                body.ForeColor = TextPrimary;
                body.Location = new Point(20, 50);
                body.Size = new Size(464, 155);
                body.Text =
                    "1. 100% LOCAL-ONLY CONFIGURATION:\r\n" +
                    "   Your wallet addresses, passphrases, and mining configuration are stored\r\n" +
                    "   strictly on this device and are NEVER sent to any Been Miner server.\r\n\r\n" +
                    "2. THIRD-PARTY POOL CONNECTION:\r\n" +
                    "   When you start mining, your local miner binary connects ONLY to the\r\n" +
                    "   mining pool URL you configured to submit work for your wallet.\r\n\r\n" +
                    "3. HARDWARE & POWER NOTICE:\r\n" +
                    "   Mining increases CPU/GPU load, electricity use, and heat.";

                CheckBox chk = new CheckBox();
                chk.Text = "I understand and consent (local-only config, no data sent to servers).";
                chk.Location = new Point(20, 218);
                chk.Size = new Size(464, 24);

                Button btnOk = new Button();
                btnOk.Text = "I Agree & Continue";
                btnOk.Enabled = false;
                btnOk.Location = new Point(334, 254);
                btnOk.Size = new Size(150, 32);
                btnOk.FlatStyle = FlatStyle.Flat;
                btnOk.FlatAppearance.BorderSize = 0;
                btnOk.BackColor = TextPrimary;
                btnOk.ForeColor = Color.White;
                btnOk.DialogResult = DialogResult.OK;

                chk.CheckedChanged += delegate { btnOk.Enabled = chk.Checked; };

                Button btnCancel = new Button();
                btnCancel.Text = "Decline";
                btnCancel.Location = new Point(232, 254);
                btnCancel.Size = new Size(92, 32);
                btnCancel.FlatStyle = FlatStyle.Flat;
                btnCancel.BackColor = BgCard;
                btnCancel.DialogResult = DialogResult.Cancel;

                dlg.Controls.Add(hdr);
                dlg.Controls.Add(body);
                dlg.Controls.Add(chk);
                dlg.Controls.Add(btnOk);
                dlg.Controls.Add(btnCancel);

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _consentAccepted = true;
                    return true;
                }
                return false;
            }
        }

        private void ShowExportEncryptedDialog()
        {
            if (!SaveSetupFromUI(false)) return;
            using (Form dlg = new Form())
            {
                dlg.Text = "Export Encrypted Configuration";
                dlg.Size = new Size(540, 370);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = BgCard;
                dlg.ForeColor = TextPrimary;
                dlg.Font = new Font("Segoe UI", 9.5f);

                Label lblP = new Label { Text = "Encryption Passphrase:", Location = new Point(20, 16), AutoSize = true };
                TextBox txtPass = new TextBox { Location = new Point(20, 38), Size = new Size(340, 24), UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle };
                Button btnGen = new Button { Text = "Encrypt", Location = new Point(370, 37), Size = new Size(134, 26), FlatStyle = FlatStyle.Flat, BackColor = AccentSky, ForeColor = Color.White };

                Label lblOut = new Label { Text = "Encrypted Text (AES-256, 100% local):", Location = new Point(20, 74), AutoSize = true };
                TextBox txtOut = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Location = new Point(20, 96), Size = new Size(484, 170), BackColor = BgCanvas, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 8.5f) };

                Button btnCopy = new Button { Text = "Copy Text", Enabled = false, Location = new Point(20, 280), Size = new Size(140, 32), FlatStyle = FlatStyle.Flat, BackColor = BgCanvas };
                Button btnSaveFile = new Button { Text = "Save .been File", Enabled = false, Location = new Point(172, 280), Size = new Size(150, 32), FlatStyle = FlatStyle.Flat, BackColor = TextPrimary, ForeColor = Color.White };
                Button btnClose = new Button { Text = "Close", Location = new Point(414, 280), Size = new Size(90, 32), FlatStyle = FlatStyle.Flat, BackColor = BgCard };

                btnGen.Click += delegate
                {
                    if (string.IsNullOrEmpty(txtPass.Text)) { MessageBox.Show("Enter a passphrase first.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    string json = new JavaScriptSerializer().Serialize(_setup);
                    txtOut.Text = CryptoConfigHelper.Encrypt(json, txtPass.Text);
                    btnCopy.Enabled = true;
                    btnSaveFile.Enabled = true;
                };
                btnCopy.Click += delegate { Clipboard.SetText(txtOut.Text); MessageBox.Show("Encrypted config copied to clipboard.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information); };
                btnSaveFile.Click += delegate
                {
                    using (SaveFileDialog sfd = new SaveFileDialog { Filter = "Been Encrypted Config (*.been)|*.been|Text File (*.txt)|*.txt", FileName = "been-miner-config.been" })
                    {
                        if (sfd.ShowDialog() == DialogResult.OK)
                        {
                            File.WriteAllText(sfd.FileName, txtOut.Text, Encoding.UTF8);
                            MessageBox.Show("Saved encrypted file to:\n" + sfd.FileName, "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                    }
                };
                btnClose.Click += delegate { dlg.Close(); };

                dlg.Controls.AddRange(new Control[] { lblP, txtPass, btnGen, lblOut, txtOut, btnCopy, btnSaveFile, btnClose });
                dlg.ShowDialog(this);
            }
        }

        private void ShowImportEncryptedDialog()
        {
            if (!EnsureInformedConsent()) return;
            using (Form dlg = new Form())
            {
                dlg.Text = "Import Encrypted Configuration";
                dlg.Size = new Size(540, 380);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = BgCard;
                dlg.ForeColor = TextPrimary;
                dlg.Font = new Font("Segoe UI", 9.5f);

                Label lblIn = new Label { Text = "Paste Encrypted Text (BEEN1:...) or Load a .been File:", Location = new Point(20, 16), AutoSize = true };
                TextBox txtIn = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Location = new Point(20, 38), Size = new Size(484, 155), BackColor = BgCanvas, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 8.5f) };
                Button btnFile = new Button { Text = "Load .been File...", Location = new Point(20, 204), Size = new Size(150, 28), FlatStyle = FlatStyle.Flat, BackColor = BgCanvas };

                Label lblP = new Label { Text = "Decryption Passphrase:", Location = new Point(20, 244), AutoSize = true };
                TextBox txtPass = new TextBox { Location = new Point(20, 266), Size = new Size(340, 24), UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle };

                Button btnApply = new Button { Text = "Decrypt & Apply", Location = new Point(360, 298), Size = new Size(144, 34), FlatStyle = FlatStyle.Flat, FlatAppearance = { BorderSize = 0 }, BackColor = TextPrimary, ForeColor = Color.White };
                Button btnCancel = new Button { Text = "Cancel", Location = new Point(256, 298), Size = new Size(94, 34), FlatStyle = FlatStyle.Flat, BackColor = BgCard };

                btnFile.Click += delegate
                {
                    using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Been Encrypted Config (*.been;*.txt)|*.been;*.txt|All Files (*.*)|*.*" })
                    {
                        if (ofd.ShowDialog() == DialogResult.OK) txtIn.Text = File.ReadAllText(ofd.FileName, Encoding.UTF8);
                    }
                };
                btnApply.Click += delegate
                {
                    try
                    {
                        string json = CryptoConfigHelper.Decrypt(txtIn.Text, txtPass.Text);
                        UserSetup imported = new JavaScriptSerializer().Deserialize<UserSetup>(json);
                        if (imported == null) throw new Exception("Invalid configuration JSON.");
                        imported.consentAccepted = true;
                        File.WriteAllText(_setupPath, new JavaScriptSerializer().Serialize(imported), Encoding.UTF8);
                        _draftWallets.Clear();
                        _draftPools.Clear();
                        for (int i = 0; i < _clbCoins.Items.Count; i++) _clbCoins.SetItemChecked(i, false);
                        LoadSetup();
                        ApplyShadowStartupRegistry(_chkShadow.Checked);
                        Log("Imported encrypted configuration locally (" + (imported.coins != null ? imported.coins.Count : 0) + " coins).");
                        MessageBox.Show("Encrypted configuration decrypted and applied locally!", "Import", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        dlg.Close();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Decryption failed: " + ex.Message, "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                };
                btnCancel.Click += delegate { dlg.Close(); };

                dlg.Controls.AddRange(new Control[] { lblIn, txtIn, btnFile, lblP, txtPass, btnApply, btnCancel });
                dlg.ShowDialog(this);
            }
        }

        private bool SaveSetupFromUI(bool showMsg)
        {
            if (!EnsureInformedConsent()) return false;
            string mode = _cmbMode.SelectedIndex == 0 ? "Hard" : (_cmbMode.SelectedIndex == 2 ? "Low" : "Auto");
            int threadsHint = mode == "Hard" ? 100 : (mode == "Low" ? 50 : 85);
            int cpuCap = mode == "Hard" ? 100 : (mode == "Low" ? 85 : 95);
            string prio = mode == "Hard" ? "Normal" : "BelowNormal";

            List<CoinConfigEntry> entries = new List<CoinConfigEntry>();
            List<string> invalidWallets = new List<string>();
            foreach (int idx in _clbCoins.CheckedIndices)
            {
                CoinSpec spec = _compatibleCoins[idx];
                string w = _draftWallets.ContainsKey(spec.Code) ? _draftWallets[spec.Code] : "";
                string p = _draftPools.ContainsKey(spec.Code) && !string.IsNullOrEmpty(_draftPools[spec.Code]) ? _draftPools[spec.Code] : spec.DefaultPool;
                string vMsg;
                if (!string.IsNullOrEmpty(w) && !ValidateWalletAddress(spec.Code, w, out vMsg))
                {
                    invalidWallets.Add(spec.Code + ": " + vMsg);
                }
                entries.Add(new CoinConfigEntry
                {
                    coin = spec.Code,
                    coinName = spec.Name,
                    target = spec.Target,
                    minerName = spec.MinerName,
                    exeRelPath = spec.ExeRelPath,
                    wallet = w,
                    worker = _txtWorker.Text.Trim(),
                    pool = p,
                    tls = spec.Tls
                });
            }

            if (invalidWallets.Count > 0 && showMsg)
            {
                DialogResult warn = MessageBox.Show(
                    "Some wallet addresses look invalid:\n\n" + string.Join("\n", invalidWallets.ToArray()) + "\n\nSave anyway?",
                    "Wallet Address Validator",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (warn == DialogResult.No) return false;
            }

            _setup = new UserSetup
            {
                mode = mode,
                threadsHint = threadsHint,
                cpuMaxPct = cpuCap,
                priority = prio,
                autoReduce = (mode == "Auto"),
                shadowMode = _chkShadow.Checked,
                consentAccepted = _consentAccepted,
                worker = _txtWorker.Text.Trim(),
                coins = entries,
                updatedAt = DateTime.Now.ToString("o")
            };

            JavaScriptSerializer js = new JavaScriptSerializer();
            File.WriteAllText(_setupPath, js.Serialize(_setup), Encoding.UTF8);
            ApplyShadowStartupRegistry(_chkShadow.Checked);
            UpdateSummaryBar();
            Log("Saved configuration (" + mode + ", " + entries.Count + " coins, Shadow=" + _chkShadow.Checked + ").");
            if (showMsg)
            {
                SetConfigExpanded(false);
                MessageBox.Show("Configuration saved!", "Been Miner", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return true;
        }

        private void ApplyShadowStartupRegistry(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue("BeenMiner", "\"" + Application.ExecutablePath + "\" --shadow");
                    else
                        key.DeleteValue("BeenMiner", false);
                }
            }
            catch (Exception ex)
            {
                Log("Startup registry note: " + ex.Message);
            }
        }

        private void BtnStartStop_Click(object sender, EventArgs e)
        {
            if (_isMining) StopMining();
            else StartMining(false);
        }

        private void StartMining(bool silent)
        {
            if (!silent) SaveSetupFromUI(false);
            if (_setup == null || _setup.coins == null || _setup.coins.Count == 0)
            {
                if (!silent) MessageBox.Show("Please select at least 1 compatible cryptocurrency.", "Been Miner", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetCpuCap(_setup.cpuMaxPct);
            int launched = 0;
            int threads = Math.Max(1, (int)Math.Floor(_threads * (_setup.threadsHint / 100.0)));
            ProcessPriorityClass prio = _setup.priority == "Normal" ? ProcessPriorityClass.Normal : ProcessPriorityClass.BelowNormal;
            List<CoinConfigEntry> missingMiners = new List<CoinConfigEntry>();

            foreach (CoinConfigEntry entry in _setup.coins)
            {
                if (string.IsNullOrEmpty(entry.wallet))
                {
                    Log("Skip " + entry.coin + ": wallet address is empty.");
                    continue;
                }
                string exePath = Path.Combine(_baseDir, entry.exeRelPath);
                if (!File.Exists(exePath))
                {
                    Log("Skip " + entry.coin + ": miner binary not found at " + entry.exeRelPath);
                    missingMiners.Add(entry);
                    continue;
                }

                string args = BuildMinerArgs(entry, threads);
                try
                {
                    Process proc = new Process();
                    proc.StartInfo.FileName = exePath;
                    proc.StartInfo.Arguments = args;
                    proc.StartInfo.WorkingDirectory = Path.GetDirectoryName(exePath);
                    if (silent || _chkShadow.Checked)
                    {
                        proc.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
                        proc.StartInfo.CreateNoWindow = true;
                        proc.StartInfo.UseShellExecute = false;
                    }
                    else
                    {
                        proc.StartInfo.WindowStyle = ProcessWindowStyle.Minimized;
                    }
                    proc.Start();
                    proc.PriorityClass = prio;
                    _activeMiners.Add(proc);
                    launched++;
                    Log("Started " + entry.coin + " (" + entry.minerName + " PID " + proc.Id + ").");
                }
                catch (Exception ex)
                {
                    Log("Failed " + entry.coin + ": " + ex.Message);
                }
            }

            if (launched > 0)
            {
                _isMining = true;
                _sessionStart = DateTime.Now;
                _btnStartStop.Text = "STOP MINING";
                _btnStartStop.BackColor = Color.FromArgb(220, 38, 38);
                _lblStatusBadge.Text = "  MINING (" + _setup.mode.ToUpper() + ")  ";
                _lblStatusBadge.BackColor = Color.FromArgb(209, 250, 229);
                _lblStatusBadge.ForeColor = Color.FromArgb(6, 95, 70);
            }

            if (!silent && missingMiners.Count > 0)
            {
                if (launched == 0) SetCpuCap(100);
                DialogResult dlAns = MessageBox.Show(
                    "Miner binaries are missing for " + missingMiners.Count + " selected coin(s).\n\nDownload official open-source miner releases from GitHub automatically now?",
                    "Been Miner - Download Miners",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (dlAns == DialogResult.Yes)
                {
                    DownloadMissingMinersAsync(missingMiners);
                }
            }
            else if (launched == 0 && !silent)
            {
                SetCpuCap(100);
                MessageBox.Show("No miners could be started. Make sure your wallet address is filled in.", "Been Miner", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private string BuildMinerArgs(CoinConfigEntry entry, int threads)
        {
            if (entry.coin == "XMR" || entry.coin == "BTC_NICEHASH")
                return string.Format("-o {0} -u {1}.{2} -p x --threads={3} {4}", entry.pool, entry.wallet, entry.worker, threads, entry.tls ? "--tls" : "");
            if (entry.coin == "VRSC")
                return string.Format("-c stratum+tcp://{0} -u {1}.{2} -p x --cpu {3}", entry.pool, entry.wallet, entry.worker, threads);
            if (entry.coin == "RTM")
                return string.Format("-a gr -o {0} -u {1}.{2} -p x -t {3}", entry.pool, entry.wallet, entry.worker, threads);
            if (entry.coin == "ERG")
                return string.Format("--algo AUTOLYKOS2 --pool {0} --user {1}.{2}", entry.pool, entry.wallet, entry.worker);
            return string.Format("-a kawpow -o stratum+tcp://{0} -u {1}.{2}", entry.pool, entry.wallet, entry.worker);
        }

        private void StopMining()
        {
            foreach (Process p in _activeMiners)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
            _activeMiners.Clear();
            _isMining = false;
            _currentTier = AdaptiveTier.Standard;
            _calmStreak = 0;
            SetCpuCap(100);
            SaveStats();

            _btnStartStop.Text = "START MINING";
            _btnStartStop.BackColor = TextPrimary;
            _lblStatusBadge.Text = "IDLE";
            _lblStatusBadge.BackColor = Color.FromArgb(241, 245, 249);
            _lblStatusBadge.ForeColor = TextMuted;
            Log("Mining stopped. CPU cap restored to 100%.");
        }

        private double GetUserIdleSeconds()
        {
            LASTINPUTINFO lii = new LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref lii)) return 0;
            uint elapsedTicks = unchecked((uint)Environment.TickCount - lii.dwTime);
            return elapsedTicks / 1000.0;
        }

        private double GetNonMinerCpuPercent()
        {
            DateTime now = DateTime.UtcNow;
            HashSet<int> minerPids = new HashSet<int>();
            foreach (Process m in _activeMiners) { try { minerPids.Add(m.Id); } catch { } }

            Dictionary<int, TimeSpan> current = new Dictionary<int, TimeSpan>();
            double deltaMs = 0;

            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == 0 || minerPids.Contains(p.Id)) continue;
                    string pname = p.ProcessName;
                    if (pname == "Idle" || pname == "System") continue;
                    TimeSpan cpu = p.TotalProcessorTime;
                    current[p.Id] = cpu;
                    TimeSpan prev;
                    if (_prevProcCpu.TryGetValue(p.Id, out prev))
                    {
                        double diff = (cpu - prev).TotalMilliseconds;
                        if (diff > 0) deltaMs += diff;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }

            double pct = 0;
            if (_prevCpuSample != DateTime.MinValue)
            {
                double wallMs = (now - _prevCpuSample).TotalMilliseconds * Environment.ProcessorCount;
                if (wallMs > 0) pct = Math.Min(100.0, (deltaMs / wallMs) * 100.0);
            }
            _prevProcCpu = current;
            _prevCpuSample = now;
            return pct;
        }

        private bool IsAcPluggedIn()
        {
            try
            {
                foreach (ManagementObject b in new ManagementObjectSearcher("SELECT BatteryStatus FROM Win32_Battery").Get())
                {
                    return Convert.ToInt32(b["BatteryStatus"]) == 2;
                }
            }
            catch { }
            return true;
        }

        private void QueryGpuTelemetry(out int tempC, out int utilPct)
        {
            tempC = 0;
            utilPct = 0;
            try
            {
                Process p = new Process();
                p.StartInfo.FileName = "nvidia-smi";
                p.StartInfo.Arguments = "--query-gpu=temperature.gpu,utilization.gpu --format=csv,noheader,nounits";
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.CreateNoWindow = true;
                p.Start();
                string outStr = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(1500);
                if (!string.IsNullOrEmpty(outStr))
                {
                    string[] parts = outStr.Split(',');
                    if (parts.Length >= 2)
                    {
                        int.TryParse(parts[0].Trim(), out tempC);
                        int.TryParse(parts[1].Trim(), out utilPct);
                    }
                }
            }
            catch { }
        }

        private void EvaluateSmartAdaptiveScaling()
        {
            double userCpu = GetNonMinerCpuPercent();
            double idleSec = GetUserIdleSeconds();
            bool acOnline = IsAcPluggedIn();
            int gpuTemp, gpuUtil;
            QueryGpuTelemetry(out gpuTemp, out gpuUtil);

            bool miningGpu = false;
            if (_setup != null && _setup.coins != null)
            {
                foreach (CoinConfigEntry c in _setup.coins)
                {
                    if (c.target == "GPU") { miningGpu = true; break; }
                }
            }
            bool foreignGpuBusy = (!miningGpu && gpuUtil >= 55);

            AdaptiveTier targetTier;
            string reason;

            if (!acOnline || gpuTemp >= 82)
            {
                targetTier = AdaptiveTier.Eco;
                reason = !acOnline ? "On Battery" : ("GPU Temp " + gpuTemp + "C");
            }
            else if (userCpu >= 30.0 || foreignGpuBusy || gpuTemp >= 77)
            {
                targetTier = AdaptiveTier.Reduced;
                reason = foreignGpuBusy ? ("GPU Busy " + gpuUtil + "%") : (gpuTemp >= 77 ? ("Temp " + gpuTemp + "C") : string.Format("UserCPU {0:F0}%", userCpu));
            }
            else if (idleSec >= 90.0 && userCpu < 12.0 && gpuTemp < 73)
            {
                targetTier = AdaptiveTier.Boost;
                reason = string.Format("Idle {0:F0}s, UserCPU {1:F0}%", idleSec, userCpu);
            }
            else
            {
                targetTier = AdaptiveTier.Standard;
                reason = string.Format("UserCPU {0:F0}%, Temp {1}C", userCpu, gpuTemp);
            }

            // Immediate scale-down for zero lag; hysteresis (2 ticks) before scaling up
            if (targetTier < _currentTier)
            {
                _calmStreak = 0;
                ApplyAdaptiveTier(targetTier, reason);
            }
            else if (targetTier > _currentTier)
            {
                _calmStreak++;
                if (_calmStreak >= 2)
                {
                    _calmStreak = 0;
                    ApplyAdaptiveTier(targetTier, reason);
                }
            }
            else
            {
                _calmStreak = 0;
            }
        }

        private void ApplyAdaptiveTier(AdaptiveTier tier, string reason)
        {
            _currentTier = tier;
            int cap = 95;
            ProcessPriorityClass prio = ProcessPriorityClass.BelowNormal;
            string badge = "AUTO: STD 95%";
            Color bg = Color.FromArgb(209, 250, 229);
            Color fg = Color.FromArgb(6, 95, 70);

            if (tier == AdaptiveTier.Eco)
            {
                cap = 50; prio = ProcessPriorityClass.Idle; badge = "AUTO: ECO 50%";
                bg = Color.FromArgb(254, 226, 226); fg = Color.FromArgb(153, 27, 27);
            }
            else if (tier == AdaptiveTier.Reduced)
            {
                cap = 65; prio = ProcessPriorityClass.Idle; badge = "AUTO: REDUCED";
                bg = Color.FromArgb(254, 243, 199); fg = Color.FromArgb(146, 64, 14);
            }
            else if (tier == AdaptiveTier.Boost)
            {
                cap = 100; prio = ProcessPriorityClass.BelowNormal; badge = "AUTO: BOOST 100%";
                bg = Color.FromArgb(167, 243, 208); fg = Color.FromArgb(4, 120, 87);
            }

            SetCpuCap(cap);
            foreach (Process p in _activeMiners) { try { if (!p.HasExited) p.PriorityClass = prio; } catch { } }
            _lblStatusBadge.Text = badge;
            _lblStatusBadge.BackColor = bg;
            _lblStatusBadge.ForeColor = fg;
            Log(string.Format("[SmartDetector] -> {0} ({1})", badge, reason));
        }

        private void MonitorTimer_Tick(object sender, EventArgs e)
        {
            UpdatePowerTempLabel();
            _rateTickCounter++;
            if (_rateTickCounter >= 12)
            {
                _rateTickCounter = 0;
                FetchLiveRatesAsync();
            }
            if (!_isMining) return;

            double dayFrac = 5.0 / 86400.0;
            double usdDelta = 0;
            if (_setup != null && _setup.coins != null)
            {
                foreach (CoinConfigEntry entry in _setup.coins)
                {
                    CoinSpec spec = _compatibleCoins.Find(delegate(CoinSpec c) { return c.Code == entry.coin; });
                    if (spec != null) usdDelta += spec.EstDailyUsdPerUnit * dayFrac;
                }
            }
            _stats.totalMinutes += (5.0 / 60.0);
            _stats.totalEstUsd += usdDelta;
            RefreshEarnedPanel();

            if (_setup != null && _setup.autoReduce)
            {
                EvaluateSmartAdaptiveScaling();
            }
        }

        private void SetCpuCap(int pct)
        {
            try
            {
                Process p = new Process();
                p.StartInfo.FileName = "powercfg";
                p.StartInfo.Arguments = "/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX " + pct;
                p.StartInfo.CreateNoWindow = true;
                p.StartInfo.UseShellExecute = false;
                p.Start();
                p.WaitForExit(2000);

                Process p2 = new Process();
                p2.StartInfo.FileName = "powercfg";
                p2.StartInfo.Arguments = "/setactive SCHEME_CURRENT";
                p2.StartInfo.CreateNoWindow = true;
                p2.StartInfo.UseShellExecute = false;
                p2.Start();
                p2.WaitForExit(2000);
            }
            catch { }
        }

        private void LoadStats()
        {
            if (File.Exists(_statsPath))
            {
                try { _stats = new JavaScriptSerializer().Deserialize<EarnedStats>(File.ReadAllText(_statsPath)); }
                catch { }
            }
            if (_stats == null)
                _stats = new EarnedStats { totalMinutes = 0, totalEstUsd = 0, coinEstAmount = new Dictionary<string, double>() };
        }

        private void SaveStats()
        {
            try
            {
                _stats.lastUpdated = DateTime.Now.ToString("o");
                File.WriteAllText(_statsPath, new JavaScriptSerializer().Serialize(_stats), Encoding.UTF8);
            }
            catch { }
        }

        private void RefreshEarnedPanel()
        {
            double sessMin = _isMining ? (DateTime.Now - _sessionStart).TotalMinutes : 0;
            double usd = _stats != null ? _stats.totalEstUsd : 0;
            double idr = usd * _rateIdr;
            double eur = usd * _rateEur;
            double sgd = usd * _rateSgd;
            double jpy = usd * _rateJpy;
            double myr = usd * _rateMyr;

            _lblEarnedTotal.Text = string.Format("Total Asset: Rp {0:N0} IDR  (${1:F5})", idr, usd);
            _lblSessionInfo.Text = string.Format("Session: {0:F1}m | Total: {1:F1}m | EUR {2:F4} | SGD {3:F4} | JPY {4:F2} | MYR {5:F4}",
                sessMin, (_stats != null ? _stats.totalMinutes : 0), eur, sgd, jpy, myr);
            if (_lblLiveRates != null)
            {
                _lblLiveRates.Text = string.Format("FX 1 USD = Rp {0:N0} | €{1:F2} | S${2:F2} | ¥{3:F0} | RM{4:F2}\r\n{5}",
                    _rateIdr, _rateEur, _rateSgd, _rateJpy, _rateMyr, _cryptoPriceLine);
            }
        }

        private void FetchLiveRatesAsync()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "BeenMiner/" + AppVersion);
                        string fxJson = wc.DownloadString("https://open.er-api.com/v6/latest/USD");
                        Dictionary<string, object> fx = js.Deserialize<Dictionary<string, object>>(fxJson);
                        if (fx != null && fx.ContainsKey("rates"))
                        {
                            Dictionary<string, object> rates = fx["rates"] as Dictionary<string, object>;
                            if (rates != null)
                            {
                                if (rates.ContainsKey("IDR")) _rateIdr = Convert.ToDouble(rates["IDR"]);
                                if (rates.ContainsKey("EUR")) _rateEur = Convert.ToDouble(rates["EUR"]);
                                if (rates.ContainsKey("SGD")) _rateSgd = Convert.ToDouble(rates["SGD"]);
                                if (rates.ContainsKey("JPY")) _rateJpy = Convert.ToDouble(rates["JPY"]);
                                if (rates.ContainsKey("MYR")) _rateMyr = Convert.ToDouble(rates["MYR"]);
                            }
                        }

                        string cgJson = wc.DownloadString("https://api.coingecko.com/api/v3/simple/price?ids=bitcoin,monero,ergo,ravencoin&vs_currencies=idr");
                        Dictionary<string, object> cg = js.Deserialize<Dictionary<string, object>>(cgJson);
                        if (cg != null)
                        {
                            string btc = ExtractIdr(cg, "bitcoin");
                            string xmr = ExtractIdr(cg, "monero");
                            string erg = ExtractIdr(cg, "ergo");
                            string rvn = ExtractIdr(cg, "ravencoin");
                            _cryptoPriceLine = string.Format("Live IDR: BTC {0} | XMR {1} | ERG {2} | RVN {3}", btc, xmr, erg, rvn);
                        }
                    }

                    this.BeginInvoke(new Action(RefreshEarnedPanel));
                }
                catch
                {
                    // Keep last known / default rates quietly if offline
                }
            });
        }

        private string ExtractIdr(Dictionary<string, object> cg, string id)
        {
            if (!cg.ContainsKey(id)) return "N/A";
            Dictionary<string, object> obj = cg[id] as Dictionary<string, object>;
            if (obj == null || !obj.ContainsKey("idr")) return "N/A";
            double val = Convert.ToDouble(obj["idr"]);
            return val >= 1000 ? string.Format("Rp{0:N0}", val) : string.Format("Rp{0:F0}", val);
        }

        private void CheckForUpdatesAsync(bool silent)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "BeenMiner/" + AppVersion);
                        string json = wc.DownloadString(LatestReleaseApi);
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> rel = js.Deserialize<Dictionary<string, object>>(json);
                        if (rel == null || !rel.ContainsKey("tag_name")) return;

                        string tag = Convert.ToString(rel["tag_name"]).Trim().TrimStart('v', 'V');
                        Version remoteVer, localVer;
                        if (!Version.TryParse(tag, out remoteVer) || !Version.TryParse(AppVersion, out localVer)) return;

                        string downloadUrl = null;
                        object assetsObj;
                        if (rel.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.ArrayList)
                        {
                            foreach (object item in (System.Collections.ArrayList)assetsObj)
                            {
                                Dictionary<string, object> asset = item as Dictionary<string, object>;
                                if (asset != null && Convert.ToString(asset["name"]).Equals("BeenMiner.exe", StringComparison.OrdinalIgnoreCase))
                                {
                                    downloadUrl = Convert.ToString(asset["browser_download_url"]);
                                    break;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(downloadUrl)) return;

                        if (remoteVer <= localVer)
                        {
                            if (!silent)
                            {
                                this.BeginInvoke(new Action(delegate
                                {
                                    DialogResult reAns = MessageBox.Show(
                                        "You are already on v" + AppVersion + " (Latest: v" + tag + ").\n\nRe-download and update the installed app anyway?",
                                        "Been Miner Updater",
                                        MessageBoxButtons.YesNo,
                                        MessageBoxIcon.Information);
                                    if (reAns == DialogResult.Yes)
                                    {
                                        PerformSelfUpdate(downloadUrl, tag);
                                    }
                                }));
                            }
                            return;
                        }

                        this.BeginInvoke(new Action(delegate
                        {
                            if (silent && _startInShadow) return;
                            DialogResult ans = MessageBox.Show(
                                "A new version of Been Miner (v" + tag + ") is available!\nCurrent version: v" + AppVersion + "\n\nDownload and install update now?",
                                "Been Miner Auto-Updater",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Information);
                            if (ans == DialogResult.Yes)
                            {
                                PerformSelfUpdate(downloadUrl, tag);
                            }
                        }));
                    }
                }
                catch (Exception ex)
                {
                    if (!silent)
                    {
                        this.BeginInvoke(new Action(delegate
                        {
                            MessageBox.Show("Update check failed: " + ex.Message, "Been Miner Updater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }));
                    }
                }
            });
        }

        private void PerformSelfUpdate(string downloadUrl, string newVersion)
        {
            try
            {
                Log("Downloading Been Miner v" + newVersion + "...");
                string currentExe = Application.ExecutablePath;
                string newExe = currentExe + ".new";
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "BeenMiner/" + AppVersion);
                    wc.DownloadFile(downloadUrl, newExe);
                }

                StopMining();
                if (_trayIcon != null) _trayIcon.Visible = false;

                string relaunchArgs = _startInShadow ? " --shadow" : "";
                string cmdArgs = string.Format("/c timeout /t 2 /nobreak >nul & move /y \"{0}\" \"{1}\" & start \"\" \"{1}\"{2}", newExe, currentExe, relaunchArgs);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = cmdArgs;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.CreateNoWindow = true;
                Process.Start(psi);

                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Auto-update failed: " + ex.Message, "Been Miner Updater", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DownloadMissingMinersAsync(List<CoinConfigEntry> missing)
        {
            _btnStartStop.Enabled = false;
            _btnStartStop.Text = "DOWNLOADING...";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                JavaScriptSerializer js = new JavaScriptSerializer();
                HashSet<string> done = new HashSet<string>();

                foreach (CoinConfigEntry entry in missing)
                {
                    if (done.Contains(entry.minerName)) continue;
                    done.Add(entry.minerName);

                    string apiUrl = null;
                    string assetMatch = "win";
                    if (entry.minerName == "xmrig") { apiUrl = "https://api.github.com/repos/xmrig/xmrig/releases/latest"; assetMatch = "windows-x64.zip"; }
                    else if (entry.minerName == "lolMiner") { apiUrl = "https://api.github.com/repos/Lolliedieb/lolMiner-releases/releases/latest"; assetMatch = "Win64.zip"; }
                    else if (entry.minerName == "rigel") { apiUrl = "https://api.github.com/repos/rigelminer/rigel/releases/latest"; assetMatch = "win.zip"; }
                    else if (entry.minerName == "cpuminer-gr") { apiUrl = "https://api.github.com/repos/WyvernTKC/cpuminer-gr-avx2/releases/latest"; assetMatch = "windows.7z"; }

                    if (apiUrl == null)
                    {
                        this.BeginInvoke(new Action(delegate { Log("Auto-download not mapped for " + entry.minerName + ". Place binary manually at " + entry.exeRelPath); }));
                        continue;
                    }

                    try
                    {
                        this.BeginInvoke(new Action(delegate { Log("Fetching official release for " + entry.minerName + "..."); }));
                        using (WebClient wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "BeenMiner/" + AppVersion);
                            string json = wc.DownloadString(apiUrl);
                            Dictionary<string, object> rel = js.Deserialize<Dictionary<string, object>>(json);
                            string archiveUrl = null;
                            string archiveExt = ".zip";
                            if (rel != null && rel.ContainsKey("assets") && rel["assets"] is System.Collections.ArrayList)
                            {
                                foreach (object item in (System.Collections.ArrayList)rel["assets"])
                                {
                                    Dictionary<string, object> asset = item as Dictionary<string, object>;
                                    if (asset == null) continue;
                                    string name = Convert.ToString(asset["name"]);
                                    if (name.IndexOf(assetMatch, StringComparison.OrdinalIgnoreCase) >= 0 &&
                                        (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        archiveUrl = Convert.ToString(asset["browser_download_url"]);
                                        archiveExt = name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ? ".7z" : ".zip";
                                        break;
                                    }
                                }
                            }
                            if (string.IsNullOrEmpty(archiveUrl))
                            {
                                this.BeginInvoke(new Action(delegate { Log("No Windows archive found for " + entry.minerName + " (may need manual download)."); }));
                                continue;
                            }

                            string tmpDir = Path.Combine(_baseDir, "miners\\_tmp_" + entry.minerName);
                            string archiveFile = tmpDir + archiveExt;
                            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
                            if (File.Exists(archiveFile)) File.Delete(archiveFile);
                            Directory.CreateDirectory(tmpDir);

                            this.BeginInvoke(new Action(delegate { Log("Downloading " + entry.minerName + "..."); }));
                            wc.DownloadFile(archiveUrl, archiveFile);
                            if (archiveExt == ".zip")
                            {
                                ZipFile.ExtractToDirectory(archiveFile, tmpDir);
                            }
                            else
                            {
                                Process tarProc = new Process();
                                tarProc.StartInfo.FileName = "tar.exe";
                                tarProc.StartInfo.Arguments = string.Format("-xf \"{0}\" -C \"{1}\"", archiveFile, tmpDir);
                                tarProc.StartInfo.CreateNoWindow = true;
                                tarProc.StartInfo.UseShellExecute = false;
                                tarProc.Start();
                                tarProc.WaitForExit(30000);
                            }
                            File.Delete(archiveFile);

                            string targetExeName = Path.GetFileName(entry.exeRelPath);
                            string[] found = Directory.GetFiles(tmpDir, targetExeName, SearchOption.AllDirectories);
                            if (found.Length > 0)
                            {
                                string srcFolder = Path.GetDirectoryName(found[0]);
                                string destFolder = Path.GetDirectoryName(Path.Combine(_baseDir, entry.exeRelPath));
                                Directory.CreateDirectory(destFolder);
                                foreach (string f in Directory.GetFiles(srcFolder))
                                {
                                    File.Copy(f, Path.Combine(destFolder, Path.GetFileName(f)), true);
                                }
                                this.BeginInvoke(new Action(delegate { Log("Installed " + entry.minerName + " to " + destFolder); }));
                            }
                            Directory.Delete(tmpDir, true);
                        }
                    }
                    catch (Exception ex)
                    {
                        this.BeginInvoke(new Action(delegate { Log("Download error (" + entry.minerName + "): " + ex.Message + " (If blocked by Windows Defender, allow the miners\\ folder)."); }));
                    }
                }

                this.BeginInvoke(new Action(delegate
                {
                    _btnStartStop.Enabled = true;
                    _btnStartStop.Text = "START MINING";
                    StartMining(true);
                }));
            });
        }

        private void Log(string msg)
        {
            if (_txtLog == null) return;
            _txtLog.AppendText(string.Format("[{0}] {1}\r\n", DateTime.Now.ToString("HH:mm:ss"), msg));
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool shadow = false;
                foreach (string a in args)
                {
                    if (a.Equals("--shadow", StringComparison.OrdinalIgnoreCase)) shadow = true;
                }
                Application.Run(new MainForm(shadow));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Been Miner startup error:\n\n" + ex.ToString(), "Been Miner Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
