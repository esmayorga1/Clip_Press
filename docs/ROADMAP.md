# Hoja de Ruta — ClipPress v1.0

Cada hito se desarrolla en la rama `dev`, se verifica con compilación, pruebas automatizadas y validación funcional, y luego se integra en `main`.

## Hito 1 — Base, Git, Arquitectura y Documentación
- [x] Inicializar repositorio Git (`main` y `dev`) y `.gitignore`.
- [x] Documentación inicial (`README.md`, `docs/ARCHITECTURE.md`, `docs/ROADMAP.md`, `CHANGELOG.md`).
- [x] Estructura de solución `.NET 6` (`ClipPress.Core`, `ClipPress.Infrastructure`, `ClipPress.App`, `ClipPress.Core.Tests`).
- [x] Modelos de dominio y motor de anotaciones no destructivas (Flecha, Cuadro, Texto, Numeración `1..N`, Undo/Redo).
- [x] Repositorio local no destructivo (`FileCaptureRepository`).
- [x] Pruebas unitarias xUnit pasando al 100% (13/13).

## Hito 2 — Barra Superior Auto-Ocultable y Bandeja del Sistema
- [x] Ventana `TopDockWindow` anclada en el borde superior central con animación de despliegue al acercar el cursor.
- [x] Icono en la bandeja del sistema (System Tray) con menú contextual limpio.
- [x] Registro de atajo global (`Impr Pant` / `Ctrl+Shift+S` y `Ctrl+Shift+H`).

## Hito 3 — Captura con Detección Inteligente de Ventanas
- [x] Captura multi-monitor DPI-aware con congelación instantánea de pantalla.
- [x] Detector de ventanas y sub-paneles Win32 + DWM (`DWMWA_EXTENDED_FRAME_BOUNDS`).
- [x] `CaptureOverlayWindow` con resaltado de ventana bajo el cursor, indicador de dimensiones (`W × H`), captura con 1 clic y selección libre por arrastre.
- [x] Guardado automático en `FileCaptureRepository` al capturar.

## Hito 4 — Editor de Anotaciones No Destructivo
- [x] `EditorWindow` con barra exclusiva para las 4 herramientas: Flechas, Cuadros (múltiples colores), Texto y Numeración secuencial (`1..N`).
- [x] Selección, arrastre, redimensionamiento, cambio de color y eliminación (`Supr`/`Delete`) de anotaciones.
- [x] Undo/Redo (`Ctrl+Z` / `Ctrl+Y`).
- [x] Guardado no destructivo (`annotations.json` + renderizado actualizado de `.png` y miniatura) y reapertura completamente editable.

## Hito 5 — Bandeja Inferior Persistente y Portapapeles Inteligente Dual
- [x] `HistoryDockWindow` anclada en la parte inferior con miniaturas persistentes y recuperación instantánea.
- [x] Selección individual y grupal (`Ctrl+Clic`, `Shift+Clic`, checkboxes, `Ctrl+A`).
- [x] `SmartClipboardService` (`Bitmap` + `PNG` + `CF_HDROP` individual; `CF_HDROP` múltiple grupal + `Preferred DropEffect = Copy`).
- [x] Verificación automatizada del `DataObject` dual y soporte de pegado `Ctrl+V` / arrastre hacia Word, carpetas locales y Google Drive.

## Hito 6 — Pulido Final y Release v1.0
- [x] Revisión integral de rendimiento, nitidez 1:1 DPI `PerMonitorV2`, zoom/paneo, editor de texto en sitio, modernización visual y manejo de errores.
- [x] Generación de ejecutable `Release` listo para uso diario (`publish/win-x64/ClipPress.App.exe`) y lanzador `Abrir_ClipPress.bat`.
- [x] Actualización final de `README.md`, `CHANGELOG.md` y merge definitivo a `main` con etiqueta `v1.0.0`.

## Hito 7 (v1.1-A) — CLI JSON para Agentes + Anotación por Lotes + IPC Vivo
- [x] `AnnotationWorkflowService` para construir/editar flujos visuales completos de forma atómica y no destructiva.
- [x] Puente IPC local por Named Pipe (`ClipPress_IPC_v1`, `CurrentUserOnly`) entre `ClipPress.Cli` y `ClipPress.App`.
- [x] Proyecto `ClipPress.Cli` con comandos JSON completos (`status`, `windows`, `capture`, `list`, `get`, `annotate`, `copy`, `open`, `history`, `refresh`, `interactive`, `delete`).

## Hito 8 (v1.1-B) — Servidor MCP Nativo + Skill Universal + Release v1.1.0
- [x] Servidor MCP nativo (`ClipPress.Cli.exe mcp`) sobre `stdio` JSON-RPC 2.0 (9 herramientas + 3 recursos + pruebas unitarias).
- [x] Skill portable (`.agents/skills/clippress/SKILL.md`), `AGENTS.md`, guía multi-agente (`docs/AI_AGENTS.md`) e instalador (`scripts/install-agent-skill.ps1`).
- [x] Publicación `Release` de `ClipPress.App.exe` y `ClipPress.Cli.exe` y cierre `v1.1.0` en `main`.
