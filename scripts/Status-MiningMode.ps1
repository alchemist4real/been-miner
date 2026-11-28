<#
.SYNOPSIS
    Displays current laptop power, thermal, configured coins/wallets, and Mining Mode status.
#>
$Root = Split-Path -Parent $PSScriptRoot
$SetupFile = Join-Path $Root "configs\user-setup.json"
$WatchdogPidFile = Join-Path $Root "logs\watchdog.pid"

if (Test-Path $SetupFile) {
    $s = Get-Content -Path $SetupFile -Raw | ConvertFrom-Json
    Write-Host "Mode:       $($s.mode) (CPU Cap: $($s.cpuMaxPct)%, Threads: $($s.threadsHint)%, AutoReduce: $($s.autoReduce))" -ForegroundColor Cyan
    foreach ($c in $s.coins) {
        $masked = if ($c.wallet.Length -gt 10) { "$($c.wallet.Substring(0,6))...$($c.wallet.Substring($c.wallet.Length-4))" } else { $c.wallet }
        Write-Host "  Coin:     $($c.coin.PadRight(12)) [$($c.target)] | Wallet: $masked | Pool: $($c.pool)"
    }
} else {
    Write-Host "Configured: Not set up yet (run .\scripts\Setup-MiningMode.ps1)" -ForegroundColor DarkYellow
}

$battery = Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue
if ($battery) {
    $acText = if ($battery.BatteryStatus -eq 2) { "AC Plugged In (Charging/Full)" } else { "On Battery (Status=$($battery.BatteryStatus))" }
    Write-Host "Power:      $acText | Charge: $($battery.EstimatedChargeRemaining)%"
}

$scheme = (powercfg /getactivescheme) | Out-String
Write-Host "Power Plan: $($scheme.Trim())"

if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) {
    $gpuInfo = nvidia-smi --query-gpu=name,temperature.gpu,power.draw,utilization.gpu --format=csv,noheader
    Write-Host "GPU:        $gpuInfo"
}

if (Test-Path $WatchdogPidFile) {
    $wdPid = (Get-Content -Path $WatchdogPidFile -Raw).Trim()
    $wdAlive = Get-Process -Id ([int]$wdPid) -ErrorAction SilentlyContinue
    if ($wdAlive) {
        Write-Host "Watchdog:   Auto-Reduce ACTIVE (PID $wdPid)" -ForegroundColor Cyan
    }
}

$running = Get-Process -Name @("xmrig", "lolMiner", "rigel", "bzminer", "cpuminer", "cpuminer-avx2", "hellminer") -ErrorAction SilentlyContinue
if ($running) {
    $running | ForEach-Object {
        Write-Host "Miner:      RUNNING ($($_.ProcessName), PID $($_.Id), Priority $($_.PriorityClass))" -ForegroundColor Green
    }
} else {
    Write-Host "Miner:      Not running" -ForegroundColor DarkGray
}
