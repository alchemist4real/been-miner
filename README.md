# Been Miner

<p align="left">
  <img src="assets/been-miner-logo.png" alt="Been Miner Logo" width="72" />
</p>

**Been Miner** is a clean, lightweight Windows application that turns any Windows 10/11 laptop or PC into an organized crypto-mining workstation—with **zero extra installs** (no Python, no Node.js, no complicated setup).

---

## 1. What Is a Crypto Miner? (Simple Explanation)

Think of cryptocurrency networks (like Bitcoin or Monero) as giant digital ledgers with no central bank. Instead of a bank checking transactions, thousands of computers around the world verify transactions and secure the network by solving mathematical puzzles.

- **A "Miner"** is the program on your computer that does this verification work.
- **A "Mining Pool"** is a group of miners combining their computer power so everyone earns small, steady rewards instead of waiting years to solve a block alone.
- **A "Wallet Address"** is your digital account number where your earned coins are sent.

> **Honest Note for Laptop Users:** Standard laptops are built for portability, not 24/7 heavy mining. Been Miner includes **Auto-Reduce** and **Low** modes to protect your laptop from overheating, plus **Hard** mode if you are using a spare/budget laptop.

---

## 2. Supported Coins & Who Runs Them

Been Miner automatically scans your laptop's CPU and GPU VRAM, then **only shows coins your laptop can actually run**:

| Coin | What It Is & Who Created / Maintains It | Hardware Used | Underlying Miner |
| :--- | :--- | :--- | :--- |
| **Monero (`XMR`)** | A privacy-focused digital cash launched in 2014, maintained by the **Monero Project** (open-source community). Designed to be CPU-friendly so regular computers can participate. | **CPU** (All laptops) | `XMRig` |
| **VerusCoin (`VRSC`)** | A community-driven blockchain launched in 2018 by the **Verus Project** (open-source, zero-ICO). Uses VerusHash, which runs well even on older/low-end CPUs. | **CPU** (All laptops) | `Hellminer` |
| **Raptoreum (`RTM`)** | A smart-contract & asset blockchain launched in 2021 by the **Raptoreum Team**. Uses GhostRider, which favors CPU cache. | **CPU** (2+ threads) | `cpuminer-gr` |
| **Bitcoin via NiceHash (`BTC_NICEHASH`)** | **NiceHash** (founded in 2014, Slovenia) is a computing-power marketplace. Your laptop mines CPU-friendly algorithms (like Monero's RandomX), and NiceHash pays you in **Bitcoin (`BTC`)**. | **CPU** (All laptops) | `XMRig` |
| **Ergo (`ERG`)** | A smart-contract platform launched in 2019 by the **Ergo Platform** (co-founded by former smartcontract.com / Chainlink researchers). Uses Autolykos2, which works on **3 GB+ VRAM GPUs**. | **GPU** (3 GB+ VRAM) | `lolMiner` |
| **Ravencoin (`RVN`)** | A digital asset transfer blockchain launched in 2018, supported by the **Ravencoin Foundation** & open-source community. Uses KawPow (requires **>4.5 GB VRAM**). | **GPU** (4.5 GB+ VRAM) | `Rigel` |

---

## 3. Intensity Modes & Shadow Mode Explained

1. **Hard Mode ("Full Throttle")**
   - Uses **100% CPU threads** and **100% CPU power** (`Normal` priority). Best only for dedicated or spare laptops with good cooling.
2. **Auto Mode ("Auto-Reduce") — Recommended**
   - Starts at **85% threads / 95% CPU**. If you start gaming, editing, or using heavy apps (CPU ≥ 92%), Been Miner **automatically throttles down to 65% CPU & `Idle` priority** so your laptop never lags, then restores when you are idle.
3. **Low Mode ("Quiet & Cool")**
   - Uses **50% threads / 85% CPU**. Keeps fans quiet and temperatures low.
4. **Shadow Mode (Background Startup)**
   - Registers Been Miner in Windows Startup (`HKCU\...\Run` with `--shadow`) and runs silently in the **System Tray** (near your clock) with **zero window popups** when you turn on your laptop. Double-click the tray icon anytime to open the dashboard.

---

## 4. One-Liner Terminal Install (Windows 10 / 11)

Open **PowerShell** on any fresh Windows laptop and run:

```powershell
irm https://raw.githubusercontent.com/alchemist4real/been-miner/main/install.ps1 | iex
```

Or download `BeenMiner-Setup.exe` directly from the [Latest Release](https://github.com/alchemist4real/been-miner/releases/latest) and double-click it.

---

## 5. Quick Start (For Beginners)

1. **Install & Open** **Been Miner** from your Desktop or Start Menu.
2. **Step 1:** Choose your **Intensity Mode** (`Hard`, `Auto`, or `Low`) and optionally check **Shadow Mode**.
3. **Step 2:** Check one or more **Compatible Cryptos** (incompatible ones are hidden automatically).
4. **Step 3:** Paste your **Wallet Address** for each selected coin and click **Save Config**.
5. **Download the miner binary** (e.g., `xmrig.exe`) into `miners\xmrig\xmrig.exe` inside your install folder, then click **START MINING**.

---

## 6. Privacy, Informed Consent & Encrypted Configs

- **100% Local-Only:** Your wallet addresses, passphrases, and configurations are stored **only on your device** and are **never sent to any Been Miner server** (Been Miner has no backend or telemetry).
- **Informed Consent:** Before saving, importing, or mining, Been Miner displays a clear consent prompt explaining local storage, third-party pool connections, and hardware load.
- **Encrypted Backup & Transfer (`AES-256`):** Use **Export Encrypted** to save your entire config (including wallets) as an encrypted `BEEN1:...` text string or `.been` file protected by your passphrase, and **Import Encrypted** to restore it on any laptop.
- **Built-in Auto-Updater:** Checks GitHub Releases automatically on startup (or manually via **Check Update**) and replaces `BeenMiner.exe` in-place.

---

## 7. Manual Miner Installation & Official Download Links

Been Miner can auto-download most miners when you click **START MINING**, or you can download the official open-source releases manually and place them in your `miners\` folder (`%LOCALAPPDATA%\Programs\BeenMiner\miners\` if installed via Setup):

| Coin | Miner | Official Download Link (GitHub Releases) | Target Path Inside Install Folder |
| :--- | :--- | :--- | :--- |
| `XMR` / `BTC_NICEHASH` | **XMRig** | https://github.com/xmrig/xmrig/releases *(pick `windows-x64.zip`)* | `miners\xmrig\xmrig.exe` |
| `VRSC` | **Hellminer** | https://github.com/hellcatz/hminer/releases | `miners\hellminer\hellminer.exe` |
| `RTM` | **cpuminer-gr** | https://github.com/WyvernTKC/cpuminer-gr-avx2/releases *(pick `windows.7z`)* | `miners\cpuminer-gr\cpuminer-avx2.exe` |
| `ERG` | **lolMiner** | https://github.com/Lolliedieb/lolMiner-releases/releases *(pick `Win64.zip`)* | `miners\lolMiner\lolMiner.exe` |
| `RVN` | **Rigel** | https://github.com/rigelminer/rigel/releases *(pick `win.zip`)* | `miners\rigel\rigel.exe` |

> **Windows Defender Note:** Windows Security often flags third-party crypto miners as PUA (*Potentially Unwanted Application*). If a file disappears after extracting, allow the `miners\` folder in **Windows Security → Virus & threat protection**.

---

## 8. Build From Source (Developers)

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Build-BeenMiner.ps1
```

Compiles `BeenMiner.exe` and `BeenMiner-Setup.exe` using the built-in Windows `.NET Framework 4.x` C# compiler (`csc.exe`).
