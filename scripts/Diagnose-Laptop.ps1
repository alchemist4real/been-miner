<#
.SYNOPSIS
    Diagnoses any Windows laptop/PC and lists all compatible crypto miners.
#>
. (Join-Path $PSScriptRoot "Get-LaptopCapabilities.ps1")
$cap = Get-LaptopCapabilities

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "       UNIVERSAL LAPTOP MINING DIAGNOSTICS        " -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "Model:    $($cap.Manufacturer) $($cap.Model)"
Write-Host "OS:       $($cap.OS)"
Write-Host "RAM:      $($cap.RamGB) GB"
Write-Host "CPU:      $($cap.CpuName) ($($cap.Cores)C / $($cap.Threads)T @ $($cap.MaxClockMHz) MHz)"

foreach ($g in $cap.Gpus) {
    Write-Host "GPU:      $($g.Name) | VRAM: $($g.VramGB) GB | Temp: $($g.Temp)"
}

if ($cap.Battery) {
    $acState = if ($cap.Battery.BatteryStatus -eq 2) { "AC Plugged In" } else { "On Battery" }
    Write-Host "Power:    $acState (Battery $($cap.Battery.EstimatedChargeRemaining)%)"
} else {
    Write-Host "Power:    Desktop / No Battery Detected"
}

Write-Host "`n--- Compatible Cryptos for This Laptop ---" -ForegroundColor Green
foreach ($c in $cap.CompatibleCoins) {
    Write-Host "  [OK] $($c.Code.PadRight(12)) - $($c.Name) [$($c.Target)]" -ForegroundColor Green
}

if ($cap.IncompatibleCoins.Count -gt 0) {
    Write-Host "`n--- Incompatible (Skipped Automatically) ---" -ForegroundColor DarkGray
    foreach ($c in $cap.IncompatibleCoins) {
        Write-Host "  [X]  $($c.Code.PadRight(12)) - $($c.Name) (Needs $($c.MinVramGB) GB VRAM)" -ForegroundColor DarkGray
    }
}

Write-Host "`nRun .\scripts\Setup-MiningMode.ps1 to choose your mode & wallets." -ForegroundColor Cyan
