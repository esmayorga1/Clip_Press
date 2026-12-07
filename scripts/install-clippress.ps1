<#
.SYNOPSIS
    Instala ClipPress en Windows (%LocalAppData%\Programs\ClipPress) listo para recibir
    actualizaciones automáticas desde GitHub Releases sin requerir permisos de administrador.

.EXAMPLE
    .\scripts\install-clippress.ps1
    Instala usando publish\win-x64 local (si existe) o descargando la última versión desde GitHub Releases.

.EXAMPLE
    .\scripts\install-clippress.ps1 -FromGitHub -DesktopShortcut -StartWithWindows
    Descarga el último release oficial de GitHub, crea acceso directo en el Escritorio y configura inicio con Windows.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ClipPress'),
    [string]$ZipPath = '',
    [string]$Repository = 'esmayorga1/Clip_Press',
    [switch]$FromGitHub,
    [switch]$DesktopShortcut,
    [switch]$StartWithWindows,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'

function Write-Info([string]$Message) {
    Write-Host "[ClipPress] $Message" -ForegroundColor Cyan
}

function Stop-InstalledClipPress([string]$TargetDir) {
    $normalized = [System.IO.Path]::GetFullPath($TargetDir).TrimEnd('\') + '\'
    foreach ($procName in @('ClipPress.App', 'ClipPress.Cli')) {
        Get-Process -Name $procName -ErrorAction SilentlyContinue | ForEach-Object {
            try {
                $exe = $_.MainModule.FileName
                if ($exe -and $exe.StartsWith($normalized, [System.StringComparison]::OrdinalIgnoreCase)) {
                    Write-Info "Cerrando instancia en ejecución ($procName, PID $($_.Id))..."
                    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
                }
            } catch { }
        }
    }
    Start-Sleep -Milliseconds 400
}

function Create-Shortcut([string]$ShortcutPath, [string]$TargetPath, [string]$WorkingDir, [string]$Description) {
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.TargetPath = $TargetPath
    $shortcut.WorkingDirectory = $WorkingDir
    $shortcut.IconLocation = "$TargetPath,0"
    $shortcut.Description = $Description
    $shortcut.Save()
}

function Resolve-PayloadFromZip([string]$ArchivePath, [string]$TempDir) {
    $extractDir = Join-Path $TempDir 'extracted'
    Expand-Archive -Path $ArchivePath -DestinationPath $extractDir -Force
    $exeFile = Get-ChildItem -Path $extractDir -Filter 'ClipPress.App.exe' -Recurse -File | Select-Object -First 1
    if (-not $exeFile) {
        throw "El archivo ZIP no contiene ClipPress.App.exe."
    }
    return $exeFile.Directory.FullName
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$localPublishDir = Join-Path $repoRoot 'publish\win-x64'
$tempWorkDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ClipPressInstall_" + [Guid]::NewGuid().ToString('N'))
$sourceDir = ''
$detectedVersion = '1.4.0'

try {
    New-Item -ItemType Directory -Path $tempWorkDir -Force | Out-Null

    if (-not [string]::IsNullOrWhiteSpace($ZipPath)) {
        if (-not (Test-Path $ZipPath)) {
            throw "No se encontró el archivo ZIP especificado: $ZipPath"
        }
        Write-Info "Extrayendo paquete local '$ZipPath'..."
        $sourceDir = Resolve-PayloadFromZip -ArchivePath $ZipPath -TempDir $tempWorkDir
    }
    elseif (-not $FromGitHub -and (Test-Path (Join-Path $localPublishDir 'ClipPress.App.exe'))) {
        Write-Info "Usando compilación local publicada en '$localPublishDir'..."
        $sourceDir = $localPublishDir
    }
    else {
        Write-Info "Consultando última versión en GitHub Releases ($Repository)..."
        $headers = @{
            'Accept'               = 'application/vnd.github+json'
            'User-Agent'           = 'ClipPress-Installer/1.4.0'
            'X-GitHub-Api-Version' = '2022-11-28'
        }
        $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/releases/latest" -Headers $headers
        $zipAsset = $release.assets | Where-Object { $_.name -like '*win-x64*.zip' } | Select-Object -First 1
        if (-not $zipAsset) {
            $zipAsset = $release.assets | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
        }
        if (-not $zipAsset) {
            throw "El último release ($($release.tag_name)) no contiene un paquete ZIP descargable para Windows."
        }

        $detectedVersion = ($release.tag_name -replace '^[vV]', '')
        $downloadedZip = Join-Path $tempWorkDir $zipAsset.name
        Write-Info "Descargando $($zipAsset.name)..."
        Invoke-WebRequest -Uri $zipAsset.browser_download_url -OutFile $downloadedZip -Headers @{ 'User-Agent' = 'ClipPress-Installer/1.4.0' }

        # Verificar SHA-256 si existe archivo .sha256 en el release
        $shaAsset = $release.assets | Where-Object { $_.name -eq ($zipAsset.name + '.sha256') } | Select-Object -First 1
        if ($shaAsset) {
            Write-Info "Verificando integridad SHA-256..."
            $shaText = (Invoke-WebRequest -Uri $shaAsset.browser_download_url -Headers @{ 'User-Agent' = 'ClipPress-Installer/1.4.0' }).Content
            $expectedHash = (($shaText -split '\s+')[0]).Trim().ToLowerInvariant()
            $actualHash = (Get-FileHash -Path $downloadedZip -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($expectedHash -and ($actualHash -ne $expectedHash)) {
                throw "La firma SHA-256 no coincide. Descarga cancelada por seguridad."
            }
        }

        $sourceDir = Resolve-PayloadFromZip -ArchivePath $downloadedZip -TempDir $tempWorkDir
    }

    $appExeSource = Join-Path $sourceDir 'ClipPress.App.exe'
    if (-not (Test-Path $appExeSource)) {
        throw "No se encontró ClipPress.App.exe en '$sourceDir'."
    }

    $versionInfo = (Get-Item $appExeSource).VersionInfo.ProductVersion
    if (-not [string]::IsNullOrWhiteSpace($versionInfo)) {
        $detectedVersion = ($versionInfo -split '\+')[0]
    }

    Stop-InstalledClipPress -TargetDir $InstallDir

    Write-Info "Instalando ClipPress v$detectedVersion en '$InstallDir'..."
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $InstallDir -Recurse -Force

    $installedExe = Join-Path $InstallDir 'ClipPress.App.exe'

    # Crear script de desinstalación limpio
    $uninstallScriptPath = Join-Path $InstallDir 'uninstall-clippress.ps1'
    $uninstallScript = @"
`$ErrorActionPreference = 'SilentlyContinue'
`$installDir = '$($InstallDir.Replace("'", "''"))'
Get-Process -Name 'ClipPress.App','ClipPress.Cli' | Stop-Process -Force
Start-Sleep -Milliseconds 400
Remove-Item -Path (Join-Path `$env:APPDATA 'Microsoft\Windows\Start Menu\Programs\ClipPress.lnk') -Force
Remove-Item -Path (Join-Path ([Environment]::GetFolderPath('Desktop')) 'ClipPress.lnk') -Force
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ClipPress'
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ClipPress' -Recurse -Force
Start-Process -FilePath 'cmd.exe' -ArgumentList "/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q `"`$installDir`"" -WindowStyle Hidden
"@
    Set-Content -Path $uninstallScriptPath -Value $uninstallScript -Encoding UTF8

    # Acceso directo en el Menú Inicio
    $startMenuShortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\ClipPress.lnk'
    Create-Shortcut -ShortcutPath $startMenuShortcut -TargetPath $installedExe -WorkingDir $InstallDir -Description 'ClipPress — Captura inteligente de pantallas'

    if ($DesktopShortcut) {
        $desktopShortcutPath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'ClipPress.lnk'
        Create-Shortcut -ShortcutPath $desktopShortcutPath -TargetPath $installedExe -WorkingDir $InstallDir -Description 'ClipPress — Captura inteligente de pantallas'
    }

    if ($StartWithWindows) {
        Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ClipPress' -Value "`"$installedExe`""
    }

    # Registrar en "Aplicaciones instaladas" de Windows (HKCU — sin requerir Admin)
    $uninstallRegPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ClipPress'
    New-Item -Path $uninstallRegPath -Force | Out-Null
    Set-ItemProperty -Path $uninstallRegPath -Name 'DisplayName' -Value 'ClipPress'
    Set-ItemProperty -Path $uninstallRegPath -Name 'DisplayVersion' -Value $detectedVersion
    Set-ItemProperty -Path $uninstallRegPath -Name 'Publisher' -Value 'ClipPress'
    Set-ItemProperty -Path $uninstallRegPath -Name 'InstallLocation' -Value $InstallDir
    Set-ItemProperty -Path $uninstallRegPath -Name 'DisplayIcon' -Value "$installedExe,0"
    Set-ItemProperty -Path $uninstallRegPath -Name 'NoModify' -Value 1 -Type DWord
    Set-ItemProperty -Path $uninstallRegPath -Name 'NoRepair' -Value 1 -Type DWord
    Set-ItemProperty -Path $uninstallRegPath -Name 'UninstallString' -Value "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$uninstallScriptPath`""

    Write-Host ""
    Write-Host "ClipPress v$detectedVersion instalado correctamente." -ForegroundColor Green
    Write-Host "  Carpeta      : $InstallDir"
    Write-Host "  Menú Inicio  : $startMenuShortcut"
    Write-Host "  Actualización: Usa el botón 'Actualizar' dentro de ClipPress cuando haya nuevas versiones."

    if (-not $NoLaunch) {
        Write-Info "Iniciando ClipPress..."
        Start-Process -FilePath $installedExe -WorkingDirectory $InstallDir
    }
}
finally {
    if (Test-Path $tempWorkDir) {
        Remove-Item -Path $tempWorkDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
