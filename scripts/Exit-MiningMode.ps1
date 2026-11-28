<#
.SYNOPSIS
    Exits Mining Mode, stops all running miners and the Auto-Reduce watchdog, and restores 100% CPU.
#>
$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
$StateFile = Join-Path $Root "logs\previous-powerplan.txt"
$WatchdogPidFile = Join-Path $Root "logs\watchdog.pid"

if (Test-Path $WatchdogPidFile) {
    $wdPid = (Get-Content -Path $WatchdogPidFile -Raw).Trim()
    if ($wdPid -match "^\d+$") {
        Stop-Process -Id ([int]$wdPid) -Force -ErrorAction SilentlyContinue
        Write-Host "[MiningMode] Stopped Auto-Reduce watchdog (PID $wdPid)." -ForegroundColor Yellow
    }
    Remove-Item -Path $WatchdogPidFile -ErrorAction SilentlyContinue
}

$miners = @("xmrig", "lolMiner", "rigel", "bzminer", "cpuminer", "cpuminer-avx2", "hellminer", "NiceHashMiner")
foreach ($name in $miners) {
    $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
    if ($procs) {
        $procs | Stop-Process -Force
        Write-Host "[MiningMode] Stopped $name." -ForegroundColor Yellow
    }
}

powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX 100 | Out-Null
powercfg /setactive SCHEME_CURRENT | Out-Null

if (Test-Path $StateFile) {
    $prevGuid = (Get-Content -Path $StateFile -Raw).Trim()
    if ($prevGuid -match "^[0-9a-fA-F\-]{36}$") {
        powercfg /setactive $prevGuid | Out-Null
    }
    Remove-Item -Path $StateFile -ErrorAction SilentlyContinue
}

Write-Host "[MiningMode] Normal mode restored (AC Max Processor State: 100%)." -ForegroundColor Green
