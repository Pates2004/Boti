[CmdletBinding()]
param(
    [string] $Compiler,
    [string] $Python = 'python',
    [string] $WorkDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (!$WorkDirectory) {
    $centralDrive = if (Test-Path -LiteralPath 'D:\') { 'D:\' } else { 'C:\' }
    $WorkDirectory = Join-Path $centralDrive 'work\Workspace\Boti\build-desktop'
}
$work = [IO.Path]::GetFullPath($WorkDirectory)
$publish = Join-Path $work 'publish'
$project = Join-Path $root 'windows\desktop\Boti.csproj'
$dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
if (!$Compiler) {
    $Compiler = (Get-Command ISCC.exe -ErrorAction Stop).Source
}
New-Item -ItemType Directory -Force -Path $work | Out-Null

$publishArgs = @(
    'publish', $project, '-c', 'Release', '-r', 'win-x64', '--no-self-contained',
    '-p:PublishSingleFile=true', '-p:DebugType=None', '--artifacts-path', (Join-Path $work 'dotnet-artifacts'),
    '-o', (Join-Path $publish 'desktop'), '--nologo'
)
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw 'Boti desktop build failed.' }

$pythonCacheSetting = $env:PYINSTALLER_CONFIG_DIR
$previousErrorPreference = $ErrorActionPreference
try {
    $env:PYINSTALLER_CONFIG_DIR = Join-Path $work 'py-cache'
    $agentArgs = @(
        '-B', '-m', 'PyInstaller', '--noconfirm', '--clean', '--onedir', '--noconsole', '--name', 'BotiAgent',
        '--distpath', $publish, '--workpath', (Join-Path $work 'py-build'), '--specpath', $work,
        (Join-Path $root 'windows\service.py')
    )
    # PyInstaller reports build progress on stderr under Windows PowerShell.
    $ErrorActionPreference = 'Continue'
    & $Python @agentArgs 2>&1 | ForEach-Object { [string] $_ }
    if ($LASTEXITCODE -ne 0) { throw 'Boti Windows service build failed.' }
} finally {
    $ErrorActionPreference = $previousErrorPreference
    $env:PYINSTALLER_CONFIG_DIR = $pythonCacheSetting
}

$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
& $Python -B (Join-Path $PSScriptRoot 'Collect-Notices.py') (Join-Path $publish 'Licenses') (Split-Path -Parent $dotnet)
if ($LASTEXITCODE -ne 0) { throw 'Boti third-party notice collection failed.' }
& $Compiler "/DBuildVersion=$version" "/DPayloadDir=$publish" (Join-Path $PSScriptRoot 'Boti.iss')
if ($LASTEXITCODE -ne 0) { throw 'Boti installer build failed.' }
Get-FileHash -LiteralPath (Join-Path $root "Installfiles\Boti-$version-Setup-x64.exe")
