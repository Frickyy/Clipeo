# Compara el consumo de Medal y Clipeo durante el mismo intervalo. Solo lee contadores de Windows.
param([int]$Segundos = 60)

$nucleos = [Environment]::ProcessorCount

function Get-Grupos {
    $todos = Get-CimInstance Win32_Process
    $clipeo = @($todos | Where-Object { $_.Name -eq 'Clipeo.exe' })
    $hijos = @($todos | Where-Object { $_.Name -eq 'ffmpeg.exe' -and $clipeo.ProcessId -contains $_.ParentProcessId })
    @{
        Clipeo = @($clipeo + $hijos | ForEach-Object { [int]$_.ProcessId })
        Medal  = @($todos | Where-Object { $_.Name -like 'Medal*' } | ForEach-Object { [int]$_.ProcessId })
    }
}

function Get-Muestra($ids) {
    $r = @{ Cpu = 0.0; Motores = @{} }
    if (-not $ids) { return $r }
    foreach ($p in Get-Process -Id $ids -ErrorAction SilentlyContinue) { $r.Cpu += $p.TotalProcessorTime.TotalSeconds }
    foreach ($e in $script:gpu) {
        if ($e.Name -match '^pid_(\d+)_.*engtype_(.+)$' -and $ids -contains [int]$matches[1]) { $r.Motores[$matches[2]] += [double]$e.RunningTime }
    }
    $r
}

$g = Get-Grupos
$script:gpu = Get-CimInstance Win32_PerfRawData_GPUPerformanceCounters_GPUEngine
$reloj = [Diagnostics.Stopwatch]::StartNew()
$a = @{}; foreach ($n in $g.Keys) { $a[$n] = Get-Muestra $g[$n] }
Start-Sleep $Segundos
$script:gpu = Get-CimInstance Win32_PerfRawData_GPUPerformanceCounters_GPUEngine
$s = $reloj.Elapsed.TotalSeconds
$b = @{}; foreach ($n in $g.Keys) { $b[$n] = Get-Muestra $g[$n] }

$ram = Get-CimInstance Win32_PerfRawData_PerfProc_Process
$vram = Get-CimInstance Win32_PerfRawData_GPUPerformanceCounters_GPUProcessMemory

foreach ($n in 'Clipeo', 'Medal') {
    $ids = $g[$n]
    if ($ids.Count -eq 0) { "$n no está abierto"; continue }
    $priv = ($ram | Where-Object { $ids -contains [int]$_.IDProcess } | Measure-Object WorkingSetPrivate -Sum).Sum / 1MB
    $vm = ($vram | Where-Object { $_.Name -match '^pid_(\d+)_' -and $ids -contains [int]$matches[1] } | Measure-Object DedicatedUsage -Sum).Sum / 1MB
    $mot = { param($t) $d = [double]$b[$n].Motores[$t] - [double]$a[$n].Motores[$t]; 100 * $d / 1e7 / $s }
    [pscustomobject]@{
        Programa          = $n
        Procesos          = $ids.Count
        'CPU total %'     = [math]::Round(100 * ($b[$n].Cpu - $a[$n].Cpu) / $s / $nucleos, 3)
        'RAM privada MB'  = [math]::Round($priv)
        'VRAM MB'         = [math]::Round($vm)
        'GPU 3D %'        = [math]::Round((& $mot '3D'), 2)
        'Codificador %'   = [math]::Round((& $mot 'VideoEncode'), 2)
    }
}
