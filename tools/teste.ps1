# TapaDelay - compila e roda o teste automatico do motor de delay
$ErrorActionPreference = 'Stop'
$r = Split-Path -Parent $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force (Join-Path $r 'build') | Out-Null
$src = 'Amf', 'Rtmp', 'Ingest', 'Engine', 'Destination' | ForEach-Object { Join-Path $r "src\$_.cs" }
& $csc /nologo /langversion:5 /nowarn:649 /out:"$r\build\Teste.exe" (Join-Path $r 'tools\Teste.cs') @src
if ($LASTEXITCODE -ne 0) { throw 'Falhou a compilacao do teste' }
& "$r\build\Teste.exe"
exit $LASTEXITCODE
