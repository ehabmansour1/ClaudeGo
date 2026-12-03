# Builds ClaudeGo.exe (single file) with the C# compiler that ships with Windows (.NET Framework 4.x, C# 5).
# The first run downloads the pinned Microsoft WebView2 SDK from NuGet into .deps\.
#   powershell -ExecutionPolicy Bypass -File build.ps1 [-Clean]
param([switch]$Clean)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$WebView2Version = '1.0.4370.26'   # pinned; must match WebView2SdkVersion in ClaudeGo.cs
$root = $PSScriptRoot
$deps = Join-Path $root '.deps'
$pkg  = Join-Path $deps "microsoft.web.webview2.$WebView2Version"
$exe  = Join-Path $root 'ClaudeGo.exe'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if ($Clean) {
    if (Test-Path $deps) { Remove-Item -Recurse -Force $deps }
    if (Test-Path $exe)  { Remove-Item -Force $exe }
}
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc (.NET Framework 4.x is required)." }

# Keep the C# constant and the pinned SDK version in step.
$src = Get-Content -Raw (Join-Path $root 'ClaudeGo.cs')
if ($src -notmatch ('WebView2SdkVersion\s*=\s*"' + [regex]::Escape($WebView2Version) + '"')) {
    throw "WebView2SdkVersion in ClaudeGo.cs does not match $WebView2Version."
}

# ---- WebView2 SDK -----------------------------------------------------------
$core     = Join-Path $pkg 'lib\net462\Microsoft.Web.WebView2.Core.dll'
$winforms = Join-Path $pkg 'lib\net462\Microsoft.Web.WebView2.WinForms.dll'
$loader   = Join-Path $pkg 'runtimes\win-x64\native\WebView2Loader.dll'
if (-not ((Test-Path $core) -and (Test-Path $winforms) -and (Test-Path $loader))) {
    New-Item -ItemType Directory -Force $deps | Out-Null
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$WebView2Version/microsoft.web.webview2.$WebView2Version.nupkg"
    $zip = Join-Path $deps "microsoft.web.webview2.$WebView2Version.zip"
    Write-Host "Downloading WebView2 SDK $WebView2Version ..."
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zip
    if (Test-Path $pkg) { Remove-Item -Recurse -Force $pkg }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $pkg)
    Remove-Item -Force $zip
    foreach ($f in $core, $winforms, $loader) { if (-not (Test-Path $f)) { throw "WebView2 SDK file missing: $f" } }
}

# ---- icon -------------------------------------------------------------------
$icon = Join-Path $root 'icon.ico'
if (-not (Test-Path $icon)) { & (Join-Path $root 'make-icon.ps1') -Out $icon | Out-Null }

# ---- compile ----------------------------------------------------------------
$fw = Split-Path $csc
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/utf8output',
    '/nowarn:618',
    "/win32icon:$icon",
    "/out:$exe",
    "/r:$fw\System.dll", "/r:$fw\System.Core.dll", "/r:$fw\System.Drawing.dll",
    "/r:$fw\System.Windows.Forms.dll", "/r:$fw\System.Web.Extensions.dll", "/r:$fw\System.Net.Http.dll",
    "/r:$core", "/r:$winforms",
    "/resource:$core,Microsoft.Web.WebView2.Core.dll",
    "/resource:$winforms,Microsoft.Web.WebView2.WinForms.dll",
    "/resource:$loader,WebView2Loader.dll",
    ("/resource:" + (Join-Path $root 'web\index.html') + ",index.html"),
    ("/resource:" + (Join-Path $root 'web\demo-models.json') + ",demo-models.json"),
    (Join-Path $root 'ClaudeGo.cs'), (Join-Path $root 'Backend.cs'),
    (Join-Path $root 'Installer.cs'), (Join-Path $root 'Demo.cs')
)
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
$v = (Get-Item $exe).VersionInfo
Write-Host ("Built {0} ({1:N0} bytes, version {2})" -f $exe, (Get-Item $exe).Length, $v.ProductVersion)
