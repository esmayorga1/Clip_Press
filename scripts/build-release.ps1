<#
.SYNOPSIS
    Compila, ejecuta pruebas xUnit, publica ejecutables single-file (App + CLI/MCP) y empaqueta
    el ZIP + firma SHA-256 listos para subir a GitHub Releases y consumir por el auto-actualizador.
#>
[CmdletBinding()]
param(
    [string]$Version = '',
    [string]$OutputDir = '',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$appCsproj = Join-Path $repoRoot 'src\ClipPress.App\ClipPress.App.csproj'
$cliCsproj = Join-Path $repoRoot 'src\ClipPress.Cli\ClipPress.Cli.csproj'
$slnPath = Join-Path $repoRoot 'ClipPress.sln'

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csprojXml = Get-Content -Path $appCsproj -Raw
    $Version = ($csprojXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "No se pudo determinar la versión desde $appCsproj."
}

$Version = $Version.TrimStart('v', 'V')

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'artifacts'
}

$publishDir = Join-Path $repoRoot 'publish\win-x64'

Write-Host "[ClipPress Release] Compilando solución v$Version (Release)..." -ForegroundColor Cyan
dotnet build $slnPath -c Release
if ($LASTEXITCODE -ne 0) { throw "Falló dotnet build." }

if (-not $SkipTests) {
    Write-Host "[ClipPress Release] Ejecutando suite de pruebas xUnit..." -ForegroundColor Cyan
    dotnet test $slnPath -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Fallaron las pruebas unitarias." }
}

if (Test-Path $publishDir) {
    Remove-Item -Path $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "[ClipPress Release] Publicando ClipPress.App.exe (win-x64)..." -ForegroundColor Cyan
dotnet publish $appCsproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:Version=$Version -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "Falló dotnet publish de ClipPress.App." }

Write-Host "[ClipPress Release] Publicando ClipPress.Cli.exe (win-x64)..." -ForegroundColor Cyan
dotnet publish $cliCsproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:Version=$Version -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "Falló dotnet publish de ClipPress.Cli." }

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

$zipName = "ClipPress-v$Version-win-x64.zip"
$zipPath = Join-Path $OutputDir $zipName
$shaPath = "$zipPath.sha256"

if (Test-Path $zipPath) { Remove-Item -Path $zipPath -Force }
if (Test-Path $shaPath) { Remove-Item -Path $shaPath -Force }

Write-Host "[ClipPress Release] Empaquetando $zipName..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

$hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path $shaPath -Value "$hash  $zipName" -Encoding Ascii -NoNewline

Write-Host ""
Write-Host "Paquete de release generado correctamente:" -ForegroundColor Green
Write-Host "  ZIP    : $zipPath"
Write-Host "  SHA256 : $shaPath ($hash)"
