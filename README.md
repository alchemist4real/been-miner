# Been Miner

<p align="left">
  <img src="assets/been-miner-logo.png" alt="Been Miner Logo" width="72" />
</p>

**Been Miner** is a lightweight, white minimalistic, hardware-aware Windows desktop crypto mining dashboard & CLI toolkit. It requires **zero external runtimes** (no Python, no Node.js) and runs on any fresh Windows 10/11 laptop.

---

## One-Liner Terminal Install (Windows 10 / 11)

Open **PowerShell** on any fresh Windows laptop and run:

```powershell
irm https://raw.githubusercontent.com/alchemist4real/been-miner/main/install.ps1 | iex
```

Or download `BeenMiner-Setup.exe` directly from the [Latest Release](https://github.com/alchemist4real/been-miner/releases/latest).

---

## Key Features

- **White Minimalistic HD UI:** High-DPI aware (`SetProcessDPIAware`) WinForms dashboard with custom multi-resolution `.ico` branding.
- **Universal Laptop Diagnostics:** Automatically detects CPU cores/threads, RAM, GPU model, VRAM, battery/AC status, and GPU temperature, then filters to **only compatible cryptocurrencies**.
- **3 Intensity Modes:**
  - **Hard:** Full throttle (`100%` threads, `100%` AC CPU cap, `Normal` priority).
  - **Auto (Auto-Reduce):** Starts at `85%` threads / `95%` CPU cap and automatically throttles down to `65%` / `Idle` priority when the laptop is under heavy user load, then restores when idle.
  - **Low:** Quiet & cool (`50%` threads, `85%` CPU cap, `BelowNormal` priority).
- **Shadow Mode:** Transparent background System Tray mode + optional Windows Startup (`HKCU\...\Run` with `--shadow`) that launches silently with zero window flash.
- **Multi-Coin & Wallet Configuration:** Select multiple compatible coins at once (`XMR`, `VRSC`, `RTM`, `BTC_NICEHASH`, `ERG`, `RVN`) and configure wallet addresses, worker name, and pool URLs.
- **Crypto Earned Dashboard:** Tracks active session duration, cumulative runtime, and estimated earnings.

---

## Repository Structure

```text
been-miner/
├── assets/
│   ├── been-miner.ico           # Multi-resolution HD icon (16-256px)
│   └── been-miner-logo.png      # 256x256 HD logo
├── scripts/
│   ├── Build-BeenMiner.ps1      # Compiles BeenMiner.exe & BeenMiner-Setup.exe
│   ├── Generate-BrandingIcon.ps1# Generates HD icon & logo
│   ├── Diagnose-Laptop.ps1      # CLI hardware & compatibility diagnostics
│   ├── Setup-MiningMode.ps1     # CLI setup wizard
│   ├── Enter-MiningMode.ps1     # CLI start script
│   ├── Exit-MiningMode.ps1      # CLI stop & restore script
│   ├── Status-MiningMode.ps1    # CLI status check
│   └── Watch-AutoReduce.ps1     # CLI Auto-Reduce background watchdog
├── src/
│   ├── BeenMiner.cs             # Standalone GUI application source (C#)
│   └── BeenMinerInstaller.cs    # Standalone Windows installer source (C#)
├── install.ps1                  # One-liner terminal installer
└── README.md
```

---

## Build From Source (Windows)

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Build-BeenMiner.ps1
```

This generates `assets/been-miner.ico`, compiles `BeenMiner.exe`, and packages `BeenMiner-Setup.exe` using the built-in Windows `.NET Framework 4.x` C# compiler (`csc.exe`).
