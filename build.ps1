param(
    [switch]$SkipIconRender
)

$ErrorActionPreference = 'Stop'

$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$SrcDir = Join-Path $RootDir 'src'
$ScriptsDir = Join-Path $RootDir 'scripts'
$OutExe = Join-Path $RootDir 'neonTxt.exe'
$SvgPath = Join-Path $SrcDir 'app.svg'
$IcoPath = Join-Path $SrcDir 'app.ico'

# 1. Rasterize SVG icon into multi-res .ico when Edge is available (offline-safe: reuses checked-in app.ico if skipped/unavailable)
$edgeAvailable = (Test-Path 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe') -or (Test-Path 'C:\Program Files\Microsoft\Edge\Application\msedge.exe')
if (-not $SkipIconRender -and $edgeAvailable -and (Test-Path $SvgPath)) {
    & (Join-Path $ScriptsDir 'svg_to_ico.ps1') -SvgPath $SvgPath -IcoPath $IcoPath
} elseif (-not (Test-Path $IcoPath)) {
    throw "app.ico not found and Microsoft Edge is unavailable to render app.svg."
}

# 2. Compile AnyCPU neonTxt.exe via Windows built-in .NET Framework 4.x csc.exe (works on x64 and ARM64)
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
$fxDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path $csc)) {
    $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
    $wpfDir = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF'
    $fxDir = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319'
}
if (-not (Test-Path $csc)) {
    throw ".NET Framework 4.x csc.exe not found on this machine."
}

$csFiles = @(
    (Join-Path $SrcDir 'App.cs'),
    (Join-Path $SrcDir 'Settings.cs'),
    (Join-Path $SrcDir 'PinyinHelper.cs'),
    (Join-Path $SrcDir 'NoteStore.cs'),
    (Join-Path $SrcDir 'FuzzyMatcher.cs'),
    (Join-Path $SrcDir 'SingleInstanceIpc.cs'),
    (Join-Path $SrcDir 'ArchiveRunner.cs'),
    (Join-Path $SrcDir 'Theme.cs'),
    (Join-Path $SrcDir 'Controls.cs'),
    (Join-Path $SrcDir 'Dialogs.cs'),
    (Join-Path $SrcDir 'MainWindow.cs')
)

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    "/out:$OutExe",
    "/win32icon:$IcoPath",
    "/win32manifest:$(Join-Path $SrcDir 'app.manifest')",
    "/r:$wpfDir\PresentationFramework.dll",
    "/r:$wpfDir\PresentationCore.dll",
    "/r:$wpfDir\WindowsBase.dll",
    "/r:$fxDir\System.Xaml.dll",
    "/r:$fxDir\System.Core.dll",
    "/r:$fxDir\System.Web.Extensions.dll",
    "/r:$fxDir\Microsoft.VisualBasic.dll"
) + $csFiles

Write-Host "Compiling neonTxt.exe..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $OutExe
Write-Host ("Built successfully: {0} ({1:N0} bytes)" -f $fi.FullName, $fi.Length)
