# AGENTS.md — ClipPress

Este repositorio contiene **ClipPress**, una aplicación nativa de Windows (`.NET 6 WPF`) para captura inteligente de pantallas, anotaciones vectoriales no destructivas y portapapeles dual inteligente (Word + carpetas/Google Drive), **totalmente controlable por agentes de IA**.

## Acceso Rápido para Agentes de IA

- **Skill completo del agente**: lee [`.agents/skills/clippress/SKILL.md`](.agents/skills/clippress/SKILL.md) para ver todas las recetas, herramientas y flujos de trabajo.
- **Guía de configuración (Antigravity, Codex, OpenClaw, Claude Code, Cursor)**: lee [`docs/AI_AGENTS.md`](docs/AI_AGENTS.md).
- **Servidor MCP nativo (`stdio` JSON-RPC 2.0)**:
  ```text
  publish\win-x64\ClipPress.Cli.exe mcp
  ```
- **CLI JSON determinista**:
  ```text
  publish\win-x64\ClipPress.Cli.exe <status|windows|capture|import|list|get|annotate|copy|open|history|refresh|interactive|delete>
  ```
- **Almacenamiento local de capturas no destructivas**:
  `%LocalAppData%\ClipPress\Captures\<captureId>\` (`original.png`, `annotations.json`, `ClipPress_*.png`, `thumb.png`, `metadata.json`).

## Reglas del Proyecto (para agentes que modifiquen código)

1. Mantener la separación en Clean Architecture (`ClipPress.Core` sin dependencias de UI/Win32, `ClipPress.Infrastructure` para Windows/Disco/IPC/Portapapeles, `ClipPress.App` para WPF, `ClipPress.Cli` para CLI + MCP).
2. Nunca sobrescribir `original.png` al guardar anotaciones: la edición siempre debe ser 100% no destructiva.
3. Mantener el alcance estricto de anotaciones en v1.x: **Flechas**, **Cuadros**, **Texto** y **Numeración secuencial (`1..N`)**.
4. Antes de confirmar cambios, ejecutar `dotnet build ClipPress.sln -c Release` y `dotnet test ClipPress.sln -c Release` con `0` errores y `0` advertencias.
5. Trabajar en la rama `dev` e integrar a `main` tras verificar cada hito.
