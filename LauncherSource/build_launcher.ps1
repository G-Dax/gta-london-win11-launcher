$ErrorActionPreference = 'Stop'

$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $srcDir
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $csc)) {
    $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'Could not find .NET Framework v4.0.30319 csc.exe'
}

$outExe = Join-Path $rootDir 'GTA London Launcher.exe'
$srcFile = Join-Path $srcDir 'Program.cs'
$manifest = Join-Path $srcDir 'app.manifest'
$icon = Join-Path $srcDir 'gta_london.ico'

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    "/out:$outExe",
    "/win32manifest:$manifest",
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.IO.Compression.dll',
    '/reference:System.IO.Compression.FileSystem.dll'
)

if (Test-Path -LiteralPath $icon) {
    $argsList += "/win32icon:$icon"
}

$argsList += $srcFile

Write-Host "Building $outExe ..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Get-Item -LiteralPath $outExe | Select-Object FullName, Length, LastWriteTime
