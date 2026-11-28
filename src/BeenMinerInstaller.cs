using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BeenMinerInstaller
{
    public class SetupForm : Form
    {
        private const string FallbackVersion = "1.0.5";
        private const string LatestReleaseApi = "https://api.github.com/repos/alchemist4real/been-miner/releases/latest";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private TextBox _txtPath;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkLaunch;
        private ProgressBar _progress;
        private Label _lblStatus;
        private Button _btnInstall;

        public SetupForm()
        {
            this.Text = "Been Miner Setup";
            this.AutoScaleMode = AutoScaleMode.Font;
            this.Size = new Size(520, 395);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.ForeColor = Color.FromArgb(15, 23, 42);
            this.Font = new Font("Segoe UI", 9.5f);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // White Minimalist Header
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 74;
            header.BackColor = Color.White;
            header.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.DrawLine(new Pen(Color.FromArgb(226, 232, 240)), 0, header.Height - 1, header.Width, header.Height - 1);
            };

            PictureBox logo = new PictureBox();
            logo.Size = new Size(40, 40);
            logo.Location = new Point(20, 17);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            try
            {
                Icon ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ico != null) logo.Image = ico.ToBitmap();
            }
            catch { }

            Label title = new Label();
            title.Text = "Been Miner Setup";
            title.Font = new Font("Segoe UI Semibold", 14f, FontStyle.Bold);
            title.Location = new Point(72, 13);
            title.AutoSize = true;

            Label sub = new Label();
            sub.Text = "Always Installs Latest Release  |  Zero Dependencies Required";
            sub.Font = new Font("Segoe UI", 8.5f);
            sub.ForeColor = Color.FromArgb(100, 116, 139);
            sub.Location = new Point(74, 41);
            sub.AutoSize = true;

            header.Controls.Add(logo);
            header.Controls.Add(title);
            header.Controls.Add(sub);

            // Body
            Label lblDir = new Label();
            lblDir.Text = "Install Location:";
            lblDir.Location = new Point(24, 94);
            lblDir.AutoSize = true;

            _txtPath = new TextBox();
            _txtPath.Location = new Point(24, 116);
            _txtPath.Size = new Size(370, 24);
            _txtPath.BackColor = Color.White;
            _txtPath.BorderStyle = BorderStyle.FixedSingle;
            _txtPath.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs\\BeenMiner");

            Button btnBrowse = new Button();
            btnBrowse.Text = "Browse...";
            btnBrowse.Location = new Point(402, 115);
            btnBrowse.Size = new Size(88, 26);
            btnBrowse.FlatStyle = FlatStyle.Flat;
            btnBrowse.BackColor = Color.White;
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _txtPath.Text;
                    if (fbd.ShowDialog() == DialogResult.OK) _txtPath.Text = Path.Combine(fbd.SelectedPath, "BeenMiner");
                }
            };

            _chkDesktop = new CheckBox();
            _chkDesktop.Text = "Create Desktop Shortcut";
            _chkDesktop.Checked = true;
            _chkDesktop.Location = new Point(24, 158);
            _chkDesktop.AutoSize = true;

            _chkStartMenu = new CheckBox();
            _chkStartMenu.Text = "Create Start Menu Shortcut";
            _chkStartMenu.Checked = true;
            _chkStartMenu.Location = new Point(24, 186);
            _chkStartMenu.AutoSize = true;

            _chkLaunch = new CheckBox();
            _chkLaunch.Text = "Launch Been Miner after installation";
            _chkLaunch.Checked = true;
            _chkLaunch.Location = new Point(24, 214);
            _chkLaunch.AutoSize = true;

            _progress = new ProgressBar();
            _progress.Location = new Point(24, 254);
            _progress.Size = new Size(466, 16);

            _lblStatus = new Label();
            _lblStatus.Text = "Ready to install latest release on this PC.";
            _lblStatus.ForeColor = Color.FromArgb(100, 116, 139);
            _lblStatus.Location = new Point(24, 276);
            _lblStatus.Size = new Size(466, 20);
            _lblStatus.AutoEllipsis = true;

            _btnInstall = new Button();
            _btnInstall.Text = "Install";
            _btnInstall.Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            _btnInstall.Location = new Point(370, 306);
            _btnInstall.Size = new Size(120, 34);
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.BackColor = Color.FromArgb(15, 23, 42);
            _btnInstall.ForeColor = Color.White;
            _btnInstall.Click += BtnInstall_Click;

            Button btnCancel = new Button();
            btnCancel.Text = "Cancel";
            btnCancel.Location = new Point(268, 306);
            btnCancel.Size = new Size(92, 34);
            btnCancel.FlatStyle = FlatStyle.Flat;
            btnCancel.BackColor = Color.White;
            btnCancel.Click += delegate { this.Close(); };

            this.Controls.Add(header);
            this.Controls.Add(lblDir);
            this.Controls.Add(_txtPath);
            this.Controls.Add(btnBrowse);
            this.Controls.Add(_chkDesktop);
            this.Controls.Add(_chkStartMenu);
            this.Controls.Add(_chkLaunch);
            this.Controls.Add(_progress);
            this.Controls.Add(_lblStatus);
            this.Controls.Add(_btnInstall);
            this.Controls.Add(btnCancel);
        }

        private void BtnInstall_Click(object sender, EventArgs e)
        {
            _btnInstall.Enabled = false;
            string targetDir = _txtPath.Text.Trim();
            try
            {
                _lblStatus.Text = "Creating directories...";
                _progress.Value = 15;
                Application.DoEvents();

                Directory.CreateDirectory(targetDir);
                Directory.CreateDirectory(Path.Combine(targetDir, "configs"));
                Directory.CreateDirectory(Path.Combine(targetDir, "miners"));
                Directory.CreateDirectory(Path.Combine(targetDir, "logs"));

                string exeDest = Path.Combine(targetDir, "BeenMiner.exe");
                string icoDest = Path.Combine(targetDir, "been-miner.ico");
                string setupCopy = Path.Combine(targetDir, "BeenMiner-Setup.exe");

                // Stop any running BeenMiner before overwriting
                foreach (Process p in Process.GetProcessesByName("BeenMiner"))
                {
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                }

                string installedVersion = FallbackVersion;
                bool downloadedLatest = false;

                _lblStatus.Text = "Checking GitHub for latest BeenMiner.exe...";
                _progress.Value = 35;
                Application.DoEvents();

                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "BeenMinerSetup/" + FallbackVersion);
                        string json = wc.DownloadString(LatestReleaseApi);
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> rel = js.Deserialize<Dictionary<string, object>>(json);
                        if (rel != null && rel.ContainsKey("assets") && rel["assets"] is System.Collections.ArrayList)
                        {
                            string tag = rel.ContainsKey("tag_name") ? Convert.ToString(rel["tag_name"]).Trim().TrimStart('v', 'V') : FallbackVersion;
                            string exeUrl = null;
                            foreach (object item in (System.Collections.ArrayList)rel["assets"])
                            {
                                Dictionary<string, object> asset = item as Dictionary<string, object>;
                                if (asset != null && Convert.ToString(asset["name"]).Equals("BeenMiner.exe", StringComparison.OrdinalIgnoreCase))
                                {
                                    exeUrl = Convert.ToString(asset["browser_download_url"]);
                                    break;
                                }
                            }
                            if (!string.IsNullOrEmpty(exeUrl))
                            {
                                _lblStatus.Text = "Downloading latest BeenMiner v" + tag + "...";
                                _progress.Value = 60;
                                Application.DoEvents();
                                wc.DownloadFile(exeUrl, exeDest);
                                installedVersion = tag;
                                downloadedLatest = true;
                            }
                        }
                    }
                }
                catch
                {
                    // Fallback to bundled BeenMiner.exe if offline
                }

                if (!downloadedLatest)
                {
                    _lblStatus.Text = "Extracting bundled BeenMiner.exe (offline fallback)...";
                    _progress.Value = 60;
                    Application.DoEvents();
                    ExtractResource("BeenMiner.exe", exeDest);
                }

                ExtractResource("been-miner.ico", icoDest);
                File.Copy(Application.ExecutablePath, setupCopy, true);

                _lblStatus.Text = "Creating shortcuts & registering version v" + installedVersion + "...";
                _progress.Value = 85;
                Application.DoEvents();

                if (_chkDesktop.Checked)
                {
                    string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Been Miner.lnk");
                    CreateShortcut(desk, exeDest, icoDest, targetDir);
                }
                if (_chkStartMenu.Checked)
                {
                    string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Been Miner");
                    Directory.CreateDirectory(smDir);
                    CreateShortcut(Path.Combine(smDir, "Been Miner.lnk"), exeDest, icoDest, targetDir);
                }

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BeenMiner"))
                {
                    key.SetValue("DisplayName", "Been Miner");
                    key.SetValue("DisplayVersion", installedVersion);
                    key.SetValue("Publisher", "Been Miner");
                    key.SetValue("DisplayIcon", icoDest);
                    key.SetValue("InstallLocation", targetDir);
                    key.SetValue("UninstallString", "\"" + setupCopy + "\" --uninstall");
                    key.SetValue("NoModify", 1);
                    key.SetValue("NoRepair", 1);
                }

                _progress.Value = 100;
                _lblStatus.Text = "Installed Been Miner v" + installedVersion + "!";
                Application.DoEvents();

                if (_chkLaunch.Checked)
                {
                    Process.Start(exeDest);
                }
                else
                {
                    MessageBox.Show("Been Miner v" + installedVersion + " was successfully installed to:\n" + targetDir, "Been Miner Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                this.Close();
            }
            catch (Exception ex)
            {
                _btnInstall.Enabled = true;
                MessageBox.Show("Install failed:\n" + ex.Message, "Been Miner Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ExtractResource(string resourceName, string outPath)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null) throw new Exception("Embedded resource missing: " + resourceName);
                using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                {
                    s.CopyTo(fs);
                }
            }
        }

        private void CreateShortcut(string lnkPath, string targetExe, string iconPath, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type lnkType = lnk.GetType();
            lnkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { targetExe });
            lnkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
            lnkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { iconPath });
            lnkType.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Been Miner - Universal Laptop Crypto Dashboard" });
            lnkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }

        public static void RunUninstall()
        {
            try
            {
                using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (runKey != null) runKey.DeleteValue("BeenMiner", false);
                }
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BeenMiner", false);

                string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Been Miner.lnk");
                if (File.Exists(desk)) File.Delete(desk);

                string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Been Miner");
                if (Directory.Exists(smDir)) Directory.Delete(smDir, true);

                MessageBox.Show("Been Miner shortcuts and startup entries have been removed.", "Been Miner Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Uninstall note: " + ex.Message, "Been Miner Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            foreach (string a in args)
            {
                if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    RunUninstall();
                    return;
                }
            }
            Application.Run(new SetupForm());
        }
    }
}
