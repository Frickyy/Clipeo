# Arma Clipeo-Instalador.exe, Vistazo-Instalador.exe y Cortazo-Instalador.exe. Necesita Inno Setup 6.
# -Programas: una carpeta con Clipeo\, Vistazo\ y Cortazo\, cada una con lo que trae su .zip publicado.
# -Prueba: sale uno que no toca los programas ya instalados.
param([Parameter(Mandatory)][string]$Programas, [string]$Salida = "$PSScriptRoot\salida", [switch]$Prueba)
$ErrorActionPreference = 'Stop'
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Falta Inno Setup 6: winget install JRSoftware.InnoSetup' }
$mas = @(); if ($Prueba) { $mas = @('/DPRUEBA') }
$apps = 'Clipeo', 'Vistazo', 'Cortazo'
foreach ($a in $apps) {
    & $iscc /Qp "/DApp=$a" "/DBin=$Programas\$a" @mas "/O$Salida\partes" "$PSScriptRoot\programa.iss"
    if ($LASTEXITCODE) { throw "No se pudo armar $a" }
}
foreach ($a in $apps) {
    & $iscc /Qp "/DPrincipal=$a" "/DSetups=$Salida\partes" @mas "/O$Salida" "$PSScriptRoot\instalador.iss"
    if ($LASTEXITCODE) { throw "No se pudo armar el instalador de $a" }
}
Get-ChildItem "$Salida\*.exe" | ForEach-Object { "$($_.Name) $([math]::Round($_.Length / 1MB, 1)) MB" }
