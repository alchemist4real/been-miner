<#
.SYNOPSIS
    Background watchdog for Auto-Reduce mode.
    Monitors non-miner CPU & GPU load; when laptop is used intensively, reduces CPU cap to 65%
    and sets miner processes to Idle priority. Restores 95% / BelowNormal when idle again.
#>
param(
    [int]$NormalCpuCap = 95,
    [int]$ReducedCpuCap = 65,
    [int]$PollSeconds = 5
)

$minerNames = @("xmrig", "lolMiner", "rigel", "bzminer", "cpuminer", "cpuminer-avx2", "hellminer")
$isReduced = $false
$idleStreak = 0

while ($true) {
    $runningMiners = Get-Process -Name $minerNames -ErrorAction SilentlyContinue
    if (-not $runningMiners) {
        # Exit watchdog if all miners have stopped
        break
    }

    # Check total CPU load minus miner CPU time? Simple & reliable: check GPU utilization or non-miner high CPU processes
    $heavyUserApp = Get-Process | Where-Object {
        $_.ProcessName -notin $minerNames -and
        $_.ProcessName -ne "Idle" -and
        $_.ProcessName -ne "System" -and
        $_.CPU -gt 0
    }

    $gpuBusy = $false
    if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) {
        $gpuUtil = (nvidia-smi --query-gpu=utilization.gpu --format=csv,noheader,nounits 2>$null | Select-Object -First 1)
        if ($gpuUtil -match "^\d+$" -and [int]$gpuUtil -ge 75 -and -not ($runningMiners | Where-Object { $_.ProcessName -in @("lolMiner", "rigel", "bzminer") })) {
            $gpuBusy = $true
        }
    }

    # Sample overall CPU load over 1 second
    $cpuLoad = (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average

    # If user is actively stressing CPU/GPU (e.g., CPU >= 92% or GPU busy from gaming/video editing)
    $shouldReduce = ($gpuBusy -or $cpuLoad -ge 92)

    if ($shouldReduce -and (-not $isReduced)) {
        powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $ReducedCpuCap | Out-Null
        powercfg /setactive SCHEME_CURRENT | Out-Null
        foreach ($p in $runningMiners) {
            try { $p.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::Idle } catch {}
        }
        $isReduced = $true
        $idleStreak = 0
    } elseif (-not $shouldReduce -and $isReduced) {
        $idleStreak++
        if ($idleStreak -ge 3) {
            powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $NormalCpuCap | Out-Null
            powercfg /setactive SCHEME_CURRENT | Out-Null
            foreach ($p in $runningMiners) {
                try { $p.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal } catch {}
            }
            $isReduced = $false
            $idleStreak = 0
        }
    } else {
        $idleStreak = 0
    }

    Start-Sleep -Seconds $PollSeconds
}
