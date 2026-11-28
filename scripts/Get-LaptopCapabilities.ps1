<#
.SYNOPSIS
    Shared hardware detection and compatible crypto coin catalog for any Windows laptop/PC.
#>
function Get-MiningCoinCatalog {
    return @(
        [pscustomobject]@{ Code = "XMR";          Name = "Monero (RandomX)";               Target = "CPU"; MinThreads = 1; MinVramGB = 0; MinerName = "xmrig";       ExeRelPath = "miners\xmrig\xmrig.exe";           DefaultPool = "pool.supportxmr.com:443";               Tls = $true  },
        [pscustomobject]@{ Code = "VRSC";         Name = "VerusCoin (VerusHash)";          Target = "CPU"; MinThreads = 1; MinVramGB = 0; MinerName = "hellminer";   ExeRelPath = "miners\hellminer\hellminer.exe";   DefaultPool = "na.luckpool.net:3956";                  Tls = $false },
        [pscustomobject]@{ Code = "RTM";          Name = "Raptoreum (GhostRider)";         Target = "CPU"; MinThreads = 2; MinVramGB = 0; MinerName = "cpuminer-gr"; ExeRelPath = "miners\cpuminer-gr\cpuminer-avx2.exe"; DefaultPool = "stratum+tcps://us.flockpool.com:5555"; Tls = $true  },
        [pscustomobject]@{ Code = "BTC_NICEHASH"; Name = "Bitcoin Payout (NiceHash XMR)";  Target = "CPU"; MinThreads = 1; MinVramGB = 0; MinerName = "xmrig";       ExeRelPath = "miners\xmrig\xmrig.exe";           DefaultPool = "randomxmonero.auto.nicehash.com:9200"; Tls = $false },
        [pscustomobject]@{ Code = "ERG";          Name = "Ergo (Autolykos2)";              Target = "GPU"; MinThreads = 1; MinVramGB = 3; MinerName = "lolMiner";    ExeRelPath = "miners\lolMiner\lolMiner.exe";     DefaultPool = "erg.2miners.com:8888";                  Tls = $false },
        [pscustomobject]@{ Code = "RVN";          Name = "Ravencoin (KawPow)";             Target = "GPU"; MinThreads = 1; MinVramGB = 4.5; MinerName = "rigel";     ExeRelPath = "miners\rigel\rigel.exe";           DefaultPool = "rvn.2miners.com:6060";                  Tls = $false }
    )
}

function Get-LaptopCapabilities {
    $cs  = Get-CimInstance Win32_ComputerSystem
    $os  = Get-CimInstance Win32_OperatingSystem
    $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
    $ramGB = [math]::Round($cs.TotalPhysicalMemory / 1GB, 2)

    $gpus = @()
    if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) {
        $nvLines = nvidia-smi --query-gpu=name,memory.total,temperature.gpu,utilization.gpu --format=csv,noheader,nounits 2>$null
        foreach ($line in $nvLines) {
            $parts = $line -split ","
            if ($parts.Count -ge 2) {
                $vramGB = [math]::Round(([double]$parts[1].Trim()) / 1024, 2)
                $temp = if ($parts.Count -ge 3) { "$($parts[2].Trim()) C" } else { "N/A" }
                $util = if ($parts.Count -ge 4) { "$($parts[3].Trim()) %" } else { "N/A" }
                $gpus += [pscustomobject]@{ Name = $parts[0].Trim(); VramGB = $vramGB; Temp = $temp; Util = $util }
            }
        }
    }
    if ($gpus.Count -eq 0) {
        $wmiGpus = Get-CimInstance Win32_VideoController
        foreach ($g in $wmiGpus) {
            $vramGB = if ($g.AdapterRAM) { [math]::Round($g.AdapterRAM / 1GB, 2) } else { 0 }
            $gpus += [pscustomobject]@{ Name = $g.Name; VramGB = $vramGB; Temp = "N/A"; Util = "N/A" }
        }
    }

    $maxDedicatedVramGB = 0
    foreach ($g in $gpus) {
        if ($g.VramGB -gt $maxDedicatedVramGB -and $g.Name -notlike "*Intel*UHD*" -and $g.Name -notlike "*Intel*Iris*") {
            $maxDedicatedVramGB = $g.VramGB
        }
    }

    $battery = Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue
    $catalog = Get-MiningCoinCatalog
    $compatible = @()
    $incompatible = @()

    foreach ($c in $catalog) {
        if ($c.Target -eq "CPU" -and $cpu.NumberOfLogicalProcessors -ge $c.MinThreads) {
            $compatible += $c
        } elseif ($c.Target -eq "GPU" -and $maxDedicatedVramGB -ge $c.MinVramGB) {
            $compatible += $c
        } else {
            $incompatible += $c
        }
    }

    return [pscustomobject]@{
        Manufacturer       = $cs.Manufacturer
        Model              = $cs.Model
        OS                 = "$($os.Caption) ($($os.OSArchitecture))"
        RamGB              = $ramGB
        CpuName            = $cpu.Name.Trim()
        Cores              = $cpu.NumberOfCores
        Threads            = $cpu.NumberOfLogicalProcessors
        MaxClockMHz        = $cpu.MaxClockSpeed
        Gpus               = $gpus
        MaxDedicatedVramGB = $maxDedicatedVramGB
        Battery            = $battery
        CompatibleCoins    = $compatible
        IncompatibleCoins  = $incompatible
    }
}
