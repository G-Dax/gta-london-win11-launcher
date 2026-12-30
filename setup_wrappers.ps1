<#
.SYNOPSIS
    Downloads official upstream DirectDraw and CD-audio compatibility wrappers
    (cnc-ddraw, DDrawCompat, and ogg-winmm) into .\Wrappers\ for GTA London Launcher.
#>
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$wrapRoot = Join-Path $rootDir 'Wrappers'
$dlDir = Join-Path $wrapRoot '_downloads'
New-Item -ItemType Directory -Path $dlDir -Force | Out-Null

$downloads = @(
    @{
        Name = 'cnc-ddraw'
        Url  = 'https://github.com/FunkyFr3sh/cnc-ddraw/releases/download/v7.1.0.0/cnc-ddraw.zip'
        Zip  = 'cnc-ddraw.zip'
    },
    @{
        Name = 'DDrawCompat'
        Url  = 'https://github.com/narzoul/DDrawCompat/releases/download/v0.7.2/DDrawCompat-v0.7.2.zip'
        Zip  = 'DDrawCompat-v0.7.2.zip'
    },
    @{
        Name = 'ogg-winmm'
        Url  = 'https://github.com/ayuanx/ogg-winmm/releases/download/v2025.01.16/ogg-winmm_binary.zip'
        Zip  = 'ogg-winmm_binary.zip'
    }
)

Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($d in $downloads) {
    $zipFile = Join-Path $dlDir $d.Zip
    $outDir = Join-Path $wrapRoot $d.Name
    Write-Host "Downloading $($d.Name) from $($d.Url) ..."
    Invoke-WebRequest -Uri $d.Url -OutFile $zipFile -Headers @{ 'User-Agent' = 'GTALondonWin11Launcher' } -UseBasicParsing
    if (Test-Path -LiteralPath $outDir) {
        Remove-Item -LiteralPath $outDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipFile, $outDir)
}

Remove-Item -LiteralPath $dlDir -Recurse -Force

# Prepare Music folder inside Data\gtawin if Data\gtawin exists
$gtawinDir = Join-Path $rootDir 'Data\gtawin'
if (Test-Path -LiteralPath $gtawinDir) {
    $musicDir = Join-Path $gtawinDir 'Music'
    New-Item -ItemType Directory -Path $musicDir -Force | Out-Null
}

Write-Host ''
Write-Host 'Done! Wrappers installed into .\Wrappers\.'
Write-Host 'Next: run .\LauncherSource\build_launcher.ps1 (or launch GTA London Launcher.exe).'
