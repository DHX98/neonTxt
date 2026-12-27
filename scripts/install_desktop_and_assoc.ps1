param(
    [switch]$RegisterDefaultCandidate,
    [switch]$OpenDefaultAppsSettings,
    [switch]$OpenTxtChooser,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

$ToolDir = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$ExePath = Join-Path $ToolDir 'neonTxt.exe'
$DesktopDir = [Environment]::GetFolderPath('Desktop')
$ShortcutPath = Join-Path $DesktopDir 'neonTxt.lnk'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ShellAssocNotify {
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
'@

if (-not (Test-Path $ExePath) -and -not $Uninstall) {
    throw "neonTxt.exe not found at $ExePath. Run build.ps1 first."
}

if ($Uninstall) {
    if (Test-Path $ShortcutPath) {
        Remove-Item -Force $ShortcutPath
        Write-Host "Removed desktop shortcut: $ShortcutPath"
    }
    $regPaths = @(
        'HKCU:\Software\Classes\Applications\neonTxt.exe',
        'HKCU:\Software\Classes\neonTxt.txt',
        'HKCU:\Software\neonTxt'
    )
    foreach ($rp in $regPaths) {
        if (Test-Path $rp) {
            Remove-Item -Recurse -Force $rp
            Write-Host "Removed registry key: $rp"
        }
    }
    $owp = 'HKCU:\Software\Classes\.txt\OpenWithProgids'
    if (Test-Path $owp) {
        Remove-ItemProperty -Path $owp -Name 'neonTxt.txt' -ErrorAction SilentlyContinue
    }
    $regApps = 'HKCU:\Software\RegisteredApplications'
    if (Test-Path $regApps) {
        Remove-ItemProperty -Path $regApps -Name 'neonTxt' -ErrorAction SilentlyContinue
    }
    [ShellAssocNotify]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
    Write-Host "Uninstall complete."
    exit 0
}

# 1. Create Desktop shortcut
$shell = New-Object -ComObject WScript.Shell
$sc = $shell.CreateShortcut($ShortcutPath)
$sc.TargetPath = $ExePath
$sc.WorkingDirectory = $ToolDir
$sc.IconLocation = "$ExePath,0"
$sc.Description = 'neonTxt - 轻量化双索引自动归档文本编辑器'
$sc.Save()
Write-Host "Created desktop shortcut: $ShortcutPath"

# 2. Register per-user Windows 11 Default Apps candidate & OpenWith ProgId
if ($RegisterDefaultCandidate) {
    $appBase = 'HKCU:\Software\Classes\Applications\neonTxt.exe'
    New-Item -Path "$appBase\shell\open\command" -Force | Out-Null
    Set-ItemProperty -Path $appBase -Name 'FriendlyAppName' -Value 'neonTxt'
    New-Item -Path "$appBase\SupportedTypes" -Force | Out-Null
    Set-ItemProperty -Path "$appBase\SupportedTypes" -Name '.txt' -Value ''
    Set-ItemProperty -Path "$appBase\SupportedTypes" -Name '.md' -Value ''
    Set-ItemProperty -Path "$appBase\shell\open\command" -Name '(Default)' -Value "`"$ExePath`" `"%1`""

    $progId = 'HKCU:\Software\Classes\neonTxt.txt'
    New-Item -Path "$progId\DefaultIcon" -Force | Out-Null
    New-Item -Path "$progId\shell\open\command" -Force | Out-Null
    Set-ItemProperty -Path $progId -Name '(Default)' -Value 'neonTxt 文本文档'
    Set-ItemProperty -Path "$progId\DefaultIcon" -Name '(Default)' -Value "`"$ExePath`",0"
    Set-ItemProperty -Path "$progId\shell\open\command" -Name '(Default)' -Value "`"$ExePath`" `"%1`""

    $owp = 'HKCU:\Software\Classes\.txt\OpenWithProgids'
    New-Item -Path $owp -Force | Out-Null
    New-ItemProperty -Path $owp -Name 'neonTxt.txt' -PropertyType Binary -Value ([byte[]]@()) -Force | Out-Null

    # Official Windows RegisteredApplications + Capabilities for Windows 11 Default Apps
    $cap = 'HKCU:\Software\neonTxt\Capabilities'
    New-Item -Path "$cap\FileAssociations" -Force | Out-Null
    Set-ItemProperty -Path $cap -Name 'ApplicationName' -Value 'neonTxt'
    Set-ItemProperty -Path $cap -Name 'ApplicationDescription' -Value 'neonTxt 轻量化双索引自动归档文本编辑器'
    Set-ItemProperty -Path "$cap\FileAssociations" -Name '.txt' -Value 'neonTxt.txt'
    Set-ItemProperty -Path "$cap\FileAssociations" -Name '.md' -Value 'neonTxt.txt'

    $regApps = 'HKCU:\Software\RegisteredApplications'
    New-Item -Path $regApps -Force | Out-Null
    Set-ItemProperty -Path $regApps -Name 'neonTxt' -Value 'Software\neonTxt\Capabilities'

    [ShellAssocNotify]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
    Write-Host "Registered neonTxt in HKCU RegisteredApplications and .txt OpenWithProgids."
}

if ($OpenDefaultAppsSettings) {
    Start-Process 'ms-settings:defaultapps?registeredAppUser=neonTxt'
    Write-Host "Opened Windows 11 Default Apps page for neonTxt."
}

if ($OpenTxtChooser) {
    $probeDir = Join-Path $env:LOCALAPPDATA 'neonTxt'
    New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
    $probeTxt = Join-Path $probeDir '_default_assoc_probe.txt'
    if (-not (Test-Path $probeTxt)) {
        [System.IO.File]::WriteAllText($probeTxt, "neonTxt .txt 默认应用关联测试文件", (New-Object System.Text.UTF8Encoding($false)))
    }
    $ow = Join-Path $env:SystemRoot 'System32\OpenWith.exe'
    if (Test-Path $ow) {
        Start-Process -FilePath $ow -ArgumentList "`"$probeTxt`""
    } else {
        Start-Process -FilePath 'rundll32.exe' -ArgumentList "shell32.dll,OpenAs_RunDLL `"$probeTxt`""
    }
    Write-Host "Opened native Windows 11 .txt OpenWith chooser."
}
