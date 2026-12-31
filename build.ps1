param(
    [switch]$FrameworkDependent
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$frontendDir = Join-Path $root 'frontend'
$hostDir = Join-Path $root 'host'
$distDir = Join-Path $frontendDir 'dist'
$zipPath = Join-Path $hostDir 'Assets\wwwroot.zip'
$releaseDir = Join-Path $root 'release'
$portableDotnet = Join-Path (Split-Path -Parent $root) '.tools\dotnet\dotnet.exe'

$dotnetExe = if (Test-Path $portableDotnet) { $portableDotnet } else { 'dotnet' }
$npmFound = Get-Command npm.cmd -ErrorAction SilentlyContinue
$npmCmd = if ($npmFound) { $npmFound.Source } elseif (Test-Path 'C:\Program Files\nodejs\npm.cmd') { 'C:\Program Files\nodejs\npm.cmd' } else { 'npm' }

Write-Host '=== 1. Building tvOS Liquid Glass React Frontend ===' -ForegroundColor Cyan
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
Push-Location $frontendDir
try {
    & $npmCmd run build
    if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }
}
finally {
    Pop-Location
}

Write-Host '=== 2. Packing Frontend into Embedded wwwroot.zip ===' -ForegroundColor Cyan
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($distDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$zipSizeKb = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
Write-Host "Packed $zipPath ($zipSizeKb KB)"

Write-Host '=== 3. Publishing Single-File Windows x64 AuraTV.exe ===' -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
$selfContainedFlag = if ($FrameworkDependent) { 'false' } else { 'true' }

& $dotnetExe publish (Join-Path $hostDir 'AuraTV.csproj') `
    -c Release `
    -r win-x64 `
    --self-contained $selfContainedFlag `
    /p:PublishSingleFile=true `
    /p:IncludeNativeLibrariesForSelfExtract=true `
    /p:EnableCompressionInSingleFile=true `
    -o $releaseDir

if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

Get-ChildItem $releaseDir -Exclude 'AuraTV.exe' | Remove-Item -Force -Recurse -ErrorAction SilentlyContinue

$exe = Get-Item (Join-Path $releaseDir 'AuraTV.exe')
$sizeMb = [math]::Round($exe.Length / 1MB, 2)
Write-Host "`nSUCCESS! Built single-file executable: $($exe.FullName) ($sizeMb MB)" -ForegroundColor Green
