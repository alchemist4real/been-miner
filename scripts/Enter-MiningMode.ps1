<#
.SYNOPSIS
    Enters Mining Mode using configs\user-setup.json (supports multiple coins + Hard/Auto/Low modes).
#>
param(
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$LogsDir = Join-Path $Root "logs"
$SetupFile = Join-Path $Root "configs\user-setup.json"
$StateFile = Join-Path $LogsDir "previous-powerplan.txt"
$WatchdogPidFile = Join-Path $LogsDir "watchdog.pid"

New-Item -ItemType Directory -Force -Path $LogsDir | Out-Null

if (-not (Test-Path $SetupFile)) {
    Write-Warning "No configuration found. Run .\scripts\Setup-MiningMode.ps1 first."
    exit 1
}

$setup = Get-Content -Path $SetupFile -Raw | ConvertFrom-Json

# 1. Check AC power
$battery = Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue
if ($battery -and ($battery.BatteryStatus -ne 2) -and (-not $Force)) {
    Write-Warning "Laptop is running on battery (BatteryStatus=$($battery.BatteryStatus)). Plug in AC power or pass -Force."
    exit 1
}

# 2. Save active power scheme
$activeLine = (powercfg /getactivescheme) | Out-String
if ($activeLine -match "([0-9a-fA-F\-]{36})") {
    Set-Content -Path $StateFile -Value $Matches[1] -Encoding ASCII
}

# 3. Apply CPU cap based on selected mode
$cpuCap = if ($setup.cpuMaxPct) { [int]$setup.cpuMaxPct } else { 90 }
powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $cpuCap | Out-Null
powercfg /setactive SCHEME_CURRENT | Out-Null

$modeColor = switch ($setup.mode) {
    "Hard" { "Red" }
    "Auto" { "Cyan" }
    default { "Green" }
}
Write-Host "[MiningMode] Mode: $($setup.mode) | AC CPU Cap: $cpuCap% | AutoReduce: $($setup.autoReduce)" -ForegroundColor $modeColor

if ($setup.mode -eq "Hard") {
    Write-Host "[WARNING] HARD MODE active: 100% CPU/threads enabled. Monitor laptop temperatures closely!" -ForegroundColor Red
}

if ($DryRun) {
    Write-Host "[MiningMode] DryRun complete. No miner launched." -ForegroundColor Yellow
    exit 0
}

# 4. Launch all configured compatible miners
$logicalProcs = (Get-CimInstance Win32_Processor | Select-Object -First 1).NumberOfLogicalProcessors
$threads = [math]::Max(1, [math]::Floor($logicalProcs * ($setup.threadsHint / 100.0)))
$prio = switch ($setup.priority) {
    "Normal" { [System.Diagnostics.ProcessPriorityClass]::Normal }
    default  { [System.Diagnostics.ProcessPriorityClass]::BelowNormal }
}

$launchedCount = 0
foreach ($entry in $setup.coins) {
    $minerExe = Join-Path $Root $entry.exeRelPath
    if (-not (Test-Path $minerExe)) {
        Write-Warning "Miner binary $($entry.minerName) for $($entry.coin) not found at: $minerExe (skipped)."
        continue
    }

    $minerArgs = switch ($entry.coin) {
        { $_ -in @("XMR", "BTC_NICEHASH") } {
            $cfg = Join-Path $Root "configs\xmrig-cpu-safe.json"
            "--config=`"$cfg`""
        }
        "VRSC" { "-c stratum+tcp://$($entry.pool) -u $($entry.wallet).$($entry.worker) -p x --cpu $threads" }
        "RTM"  { "-a gr -o $($entry.pool) -u $($entry.wallet).$($entry.worker) -p x -t $threads" }
        "ERG"  { "--algo AUTOLYKOS2 --pool $($entry.pool) --user $($entry.wallet).$($entry.worker)" }
        "RVN"  { "-a kawpow -o stratum+tcp://$($entry.pool) -u $($entry.wallet).$($entry.worker)" }
    }

    $proc = Start-Process -FilePath $minerExe `
        -ArgumentList $minerArgs `
        -WorkingDirectory (Split-Path -Parent $minerExe) `
        -WindowStyle Minimized `
        -PassThru

    $proc.PriorityClass = $prio
    $launchedCount++
    Write-Host "[MiningMode] Started $($entry.coin) ($($entry.minerName), PID: $($proc.Id), Priority: $($setup.priority))." -ForegroundColor Green
}

# 5. Start Auto-Reduce Watchdog if mode is Auto and at least one miner launched
if ($setup.autoReduce -and $launchedCount -gt 0) {
    $wdScript = Join-Path $PSScriptRoot "Watch-AutoReduce.ps1"
    $wdProc = Start-Process -FilePath "powershell.exe" `
        -ArgumentList "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$wdScript`" -NormalCpuCap $cpuCap" `
        -WindowStyle Hidden `
        -PassThru
    Set-Content -Path $WatchdogPidFile -Value $wdProc.Id -Encoding ASCII
    Write-Host "[MiningMode] Auto-Reduce watchdog active (PID: $($wdProc.Id))." -ForegroundColor Cyan
}
