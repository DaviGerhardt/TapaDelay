# TapaDelay - by revmpt
# Compila o TapaDelay.exe com o compilador C# que ja vem no Windows (.NET Framework 4.8).
# Uso:  powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$build = Join-Path $root 'build'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $build, $dist | Out-Null

& (Join-Path $root 'tools\make-icon.ps1') -outDir $build

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }

$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$web = Join-Path $root 'web'
$wv = Join-Path $root 'lib\webview2'  # WebView2 oficial da Microsoft (vai dentro do exe)
$exe = Join-Path $dist 'TapaDelay.exe'

$cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/langversion:5',
  "/out:$exe", "/win32icon:$(Join-Path $build 'TapaDelay.ico')",
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
  '/r:System.Web.Extensions.dll', '/r:System.Security.dll',
  "/r:$(Join-Path $wv 'Microsoft.Web.WebView2.Core.dll')", "/r:$(Join-Path $wv 'Microsoft.Web.WebView2.WinForms.dll')",
  "/resource:$(Join-Path $wv 'Microsoft.Web.WebView2.Core.dll'),TapaDelay.lib.Microsoft.Web.WebView2.Core.dll",
  "/resource:$(Join-Path $wv 'Microsoft.Web.WebView2.WinForms.dll'),TapaDelay.lib.Microsoft.Web.WebView2.WinForms.dll",
  "/resource:$(Join-Path $wv 'x64\WebView2Loader.dll'),TapaDelay.lib.WebView2Loader.x64.dll",
  "/resource:$(Join-Path $wv 'x86\WebView2Loader.dll'),TapaDelay.lib.WebView2Loader.x86.dll",
  "/resource:$(Join-Path $wv 'arm64\WebView2Loader.dll'),TapaDelay.lib.WebView2Loader.arm64.dll",
  "/resource:$(Join-Path $web 'index.html'),TapaDelay.web.index.html",
  "/resource:$(Join-Path $web 'app.css'),TapaDelay.web.app.css",
  "/resource:$(Join-Path $web 'app.js'),TapaDelay.web.app.js",
  "/resource:$(Join-Path $build 'icon.png'),TapaDelay.web.icon.png") + $src

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Falhou a compilacao (codigo $LASTEXITCODE)" }
Write-Host "OK: $exe"
