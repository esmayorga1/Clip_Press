# Changelog

Todos los cambios relevantes de **ClipPress** se documentan en este archivo siguiendo [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y [Semantic Versioning](https://semver.org/).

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
