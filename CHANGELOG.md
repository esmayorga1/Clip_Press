# Changelog

Todos los cambios relevantes de **ClipPress** se documentan en este archivo siguiendo [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y [Semantic Versioning](https://semver.org/).

## [1.4.0] - 2026-12-07

### Added
- **Importación de Imágenes Externas y Potenciación para Agentes de IA**:
  - `ImageImportRules` (`ClipPress.Core`) e `ImageImportService` (`ClipPress.Infrastructure`): importación no destructiva de imágenes externas (`PNG`, `JPG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `WEBP`) o payloads `base64` (con normalización EXIF y sin modificar el archivo original).
  - **Arrastre directo (Drag & Drop)** de una o varias imágenes sobre la Bandeja 3×3 con overlay visual de zona de soltado, botón **`+ Imagen`**, pegado directo **`Ctrl+V`** desde el portapapeles y accesos **`Importar imágenes para editar...`** en la bandeja del sistema y barra superior.
  - Nuevo comando CLI `ClipPress.Cli.exe import <archivos...> [--title] [--base64] [--annotations] [--copy] [--show-tray] [--open]` y nueva herramienta MCP **`clippress_import_image`** (10 herramientas MCP totales) para que cualquier agente de IA importe, anote y abra imágenes externas en una sola llamada atómica.
  - Pruebas unitarias en `ImageImportTests` y `McpServerTests`.
- **Actualización Automática desde la App (GitHub Releases)**:
  - Modelos de dominio y comparador SemVer puro en `ClipPress.Core` (`AppUpdateInfo`, `UpdateCheckResult`, `UpdateApplyResult`, `UpdateVersionComparer` con selección inteligente de paquete Windows x64, validación de hosts HTTPS de GitHub y parser SHA-256).
  - `GitHubAppUpdateService` en `ClipPress.Infrastructure`: consulta `/repos/esmayorga1/Clip_Press/releases/latest`, descarga el paquete ZIP con progreso en tiempo real, valida firma SHA-256, protege contra Zip Slip y lanza un actualizador atómico con respaldo/rollback automático y reinicio (`--updated-from`).
  - `UpdateWindow`: diálogo Fluent oscuro para ver versión instalada vs disponible, notas del release, barra de progreso y botón **Actualizar ahora**.
  - Botón **Actualizar** visible en el encabezado de la Bandeja 3×3 (`HistoryDockWindow`) + accesos en el menú del ícono del sistema (`TrayIconService`) y menú contextual de la barra superior (`TopDockWindow`), con indicador visual verde y comprobación silenciosa al iniciar.
  - Instalador en Windows (`scripts/install-clippress.ps1`), empaquetador de releases (`scripts/build-release.ps1`) y workflow automático `.github/workflows/release.yml` para publicar `ClipPress-vX.Y.Z-win-x64.zip` + `.sha256` al crear cada tag `v*`.
  - Suite de pruebas unitarias en `AppUpdateTests`.

## [1.3.0] - 2026-12-06

### Added
- **Atajo de Captura Personalizable (`Impr Pant` por defecto)**:
  - `HotkeyBinding`, `AppSettings` y `FileSettingsRepository` (`%LocalAppData%\ClipPress\settings.json`) usando **`Impr Pant` (`PrintScreen`)** como tecla por defecto.
  - `GlobalHotkeyService` con respaldo automático `WH_KEYBOARD_LL` para interceptar `Impr Pant` de forma prioritaria incluso si Windows Snipping Tool o Screenpresso la tenían reservada, y soporte de recarga en vivo sin reiniciar.
  - `ShortcutSettingsWindow`: grabador interactivo de teclas y combinaciones (`Impr Pant`, `Ctrl+Shift+S`, `F9`, etc.) accesible desde la bandeja del sistema y el menú contextual de la barra superior.
  - Pruebas unitarias en `HotkeySettingsTests` (41 pruebas totales superadas).

## [1.2.0] - 2026-12-06

### Added
- **Editor Studio Moderno y Herramientas Personalizables**:
  - Layout Studio de 3 zonas en `EditorWindow`: encabezado minimalista con indicador de estado, riel vertical izquierdo de herramientas (`V`, `A`, `R`, `T`, `N`, `C`), lienzo con patrón de puntos y cápsula flotante de zoom Fluent 2, e Inspector derecho contextual por tarjetas.
  - Selector numérico editable (`− / valor px / +`) con 4 chips rápidos por herramienta para personalizar el **grosor de flechas y cuadros (`1–24 px`)**, el **tamaño de letra (`8–96 px`)** y el **radio de pasos (`10–48 px`)** en vivo.
  - Selector de **Fondo del cuadro** (6 modos: `Sin fondo`, `Blanco`, `Negro`, `Gris`, `Suave`, `Sólido`) para resaltar o tapar información sensible de forma reversible.
  - **Recorte no destructivo (`C`)** persistido en `annotations.json` (`cropRect`) con confirmación (`✓ Aplicar recorte` / `Enter`) y botón `Restaurar imagen original`, sin modificar nunca `original.png`.
  - Botones explícitos **Cerrar** en `EditorWindow`, `HistoryDockWindow` y `TopDockWindow`.
- **Clasificación Automática por Día (`yyyy-MM-dd`)**:
  - `FileCaptureRepository` guarda cada captura en `%LocalAppData%\ClipPress\Captures\yyyy-MM-dd\ClipPress_*.png` con carpeta oculta `.project\<captureId>\` para archivos no destructivos, migración automática de capturas previas y limpieza de carpetas vacías al eliminar.
  - Accesos directos *Abrir carpeta por días* en la bandeja del sistema y *Mostrar en carpeta del día* en el menú contextual de cada tarjeta.

### Changed
- `TopDockWindow` rediseñada como cápsula flotante concéntrica delgada (`42 px`, `CornerRadius 21`) con muesca minimalista en reposo.

## [1.1.0] - 2026-12-05

### Added
- **Hito 8 (Servidor MCP Nativo, Skill Universal y Guías Multi-Agente)**:
  - `ClipPressMcpServer` (`ClipPress.Cli.exe mcp`): servidor Model Context Protocol (`2024-11-05`) sobre `stdio` JSON-RPC 2.0 sin dependencias externas, exponiendo 9 herramientas (`clippress_status`, `clippress_list_windows`, `clippress_capture`, `clippress_list_captures`, `clippress_get_capture`, `clippress_annotate_workflow`, `clippress_copy_to_clipboard`, `clippress_control_ui`, `clippress_delete_capture`) y 3 recursos (`clippress://status`, `clippress://captures`, `clippress://guide/workflow`).
  - Skill universal `.agents/skills/clippress/SKILL.md`, manifiesto `AGENTS.md`, guía multi-agente `docs/AI_AGENTS.md` (Antigravity, Codex, OpenClaw, Claude Code, Cursor) y script instalador `scripts/install-agent-skill.ps1`.
  - Suite de pruebas unitarias del protocolo MCP (`McpServerTests`) y publicación `Release` single-file de `ClipPress.App.exe` + `ClipPress.Cli.exe`.
- **Hito 7 (CLI JSON para Agentes, Flujos por Lotes e IPC con GUI Viva)**:
  - `AnnotationWorkflowService` en `ClipPress.Core` para crear/eliminar flujos visuales paso a paso (`1..N`, flechas, cuadros, texto) en una sola operación atómica.
  - Puente IPC local seguro (`ClipPress_IPC_v1`, `CurrentUserOnly`) entre agentes y `ClipPress.App`.
  - Proyecto `ClipPress.Cli` con interfaz JSON determinista para automatización.

## [1.0.0] - 2026-12-05

### Added
- **Hito 6 (Pulido Final y Release v1.0.0)**:
  - Versión `1.0.0` con manejo seguro de excepciones globales en `App.xaml.cs`.
  - Ejecutable publicado en modo `Release` (`publish/win-x64/ClipPress.App.exe`) y lanzador rápido `Abrir_ClipPress.bat`.
  - Documentación completa de usuario y tabla de atajos en `README.md`.
- **Hito 5 (Bandeja Inferior Persistente y Portapapeles Inteligente Dual)**:
  - `SmartClipboardService`: en copia individual coloca simultáneamente `Bitmap`, `PNG`, `FileDrop` (`CF_HDROP`) y `Preferred DropEffect = Copy` para pegar con `Ctrl+V` como imagen en Word/Docs y como archivo `.png` en carpetas o Google Drive. En copia grupal coloca la lista completa de archivos `.png` seleccionados en `CF_HDROP`.
  - `HistoryDockWindow`: ventanita compacta (`368 × 456 px`) y arrastrable en la esquina inferior derecha con cuadrícula vertical de miniaturas persistentes, selección individual y grupal (checkboxes, `Ctrl+Clic`, `Shift+Clic`, `Ctrl+A`), `Ctrl+C` dual, Drag & Drop y reapertura en el editor.
  - Suite de pruebas unitarias STA verificando todos los formatos del `DataObject` individual y grupal.
- **Hito 4 (Editor de Anotaciones Vectoriales No Destructivo)**:
  - `EditorWindow`: editor vectorial interactivo con las 4 herramientas exclusivas (Flechas, Cuadros con 8 colores, Texto editable en sitio con botones `✓`/`✕` y Numeración secuencial `1, 2, 3...`), selección, arrastre, redimensionamiento, recoloración en vivo, eliminación (`Supr`) con auto-renumeración, nitidez 1:1 DPI-exacta, zoom fluido (`20%`–`500%` con rueda directa, Slider y botones), paneo (`Espacio + arrastrar` / botón central) y Undo/Redo (`Ctrl+Z` / `Ctrl+Y`).
  - `GdiAnnotationRenderer` y `AnnotationGeometryHelper`: renderizado PNG de alta fidelidad sobre copias de `original.png` manteniendo intacta la imagen base y re-editables las capas en `annotations.json`.
- **Hito 3 (Captura Multi-Monitor con Detección Inteligente de Ventanas)**:
  - `Win32WindowDetector` y `WindowTargetResolver`: enumeración en orden Z real con `DWMWA_EXTENDED_FRAME_BOUNDS`, filtrado de ventanas cloaked UWP y detección de sub-paneles sin traspasar ventanas detrás.
  - `ScreenCaptureService`: congelación instantánea multi-monitor DPI-aware usando Win32 `BitBlt` (`SRCCOPY | CAPTUREBLT`).
  - `CaptureOverlayWindow`: overlay interactivo estilo Screenpresso con fondo atenuado, captura con 1 clic, selección libre por arrastre y tecla `Alt` para ventana completa.
- **Hito 2 (Barra Superior Auto-Ocultable, Bandeja del Sistema y Atajos Globales)**:
  - `TopDockWindow`: barra flotante estilo Dynamic Island / Fluent Glass centrada en el borde superior que descansa como pestaña luminosa y se despliega suavemente sin robar foco.
  - `TrayIconService` y `GlobalHotkeyService`: icono en la bandeja del sistema, atajos globales (`Impr Pant` / `Ctrl+Shift+S` y `Ctrl+Shift+H`) y guardia de instancia única.
- **Hito 1 (Base, Arquitectura y Dominio No Destructivo)**:
  - Solución `.NET 6` en Clean Architecture (`ClipPress.Core`, `ClipPress.Infrastructure`, `ClipPress.App`, `ClipPress.Core.Tests`) y repositorio atómico no destructivo `FileCaptureRepository`.

### Fixed
- Captura de pantalla con Win32 `BitBlt` directo para evitar la restricción de enum `CopyPixelOperation` de `.NET`.
- Activación explícita `PerMonitorV2` y escalado 1:1 nítido en el editor.
- Retención de foco del editor de texto en sitio y soporte directo de `Ctrl+S` durante la escritura.
