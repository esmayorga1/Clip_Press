<#
.SYNOPSIS
Installs the ClipPress AI Agent Skill globally for Antigravity, Codex, or a custom agent directory,
and prints ready-to-paste MCP configuration snippets with resolved local paths.
#>
param(
    [string]$TargetDir = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$skillSource = Join-Path $repoRoot ".agents\skills\clippress"
$cliExe = Join-Path $repoRoot "publish\win-x64\ClipPress.Cli.exe"

if (-not (Test-Path $skillSource)) {
    throw "Skill source folder not found at $skillSource"
}

$targets = @()
if (-not [string]::IsNullOrWhiteSpace($TargetDir)) {
    $targets += (Join-Path $TargetDir "clippress")
}
else {
    $targets += (Join-Path $env:USERPROFILE ".gemini\config\skills\clippress")
    $targets += (Join-Path $env:USERPROFILE ".codex\skills\clippress")
}

foreach ($dest in $targets) {
    $parent = Split-Path -Parent $dest
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    Copy-Item -Path $skillSource -Destination $parent -Recurse -Force
    Write-Host "[OK] Skill instalado en: $dest" -ForegroundColor Green
}

$escapedExe = $cliExe.Replace("\", "\\")
Write-Host ""
Write-Host "=== Configuracion MCP lista para copiar (Antigravity / OpenClaw / Cursor) ===" -ForegroundColor Cyan
Write-Host @"
{
  "mcpServers": {
    "clippress": {
      "command": "$escapedExe",
      "args": ["mcp"]
    }
  }
}
"@

Write-Host ""
Write-Host "=== Configuracion MCP para Codex (~/.codex/config.toml) ===" -ForegroundColor Cyan
Write-Host @"
[mcp_servers.clippress]
command = "$escapedExe"
args = ["mcp"]
"@

Write-Host ""
Write-Host "=== Comando MCP para Claude Code ===" -ForegroundColor Cyan
Write-Host "claude mcp add clippress -- `"$cliExe`" mcp"
