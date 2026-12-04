# Changelog

Todos los cambios relevantes de **ClipPress** se documentan en este archivo siguiendo [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **Hito 4 (Editor de Anotaciones Vectoriales No Destructivo)**:
  - `EditorWindow`: editor vectorial interactivo con exactamente las 4 herramientas solicitadas (Flechas, Cuadros con 8 colores, Texto editable en sitio y Numeración secuencial `1, 2, 3...`), además de selección, arrastre, handles de redimensionamiento/extremos, recoloración, eliminación (`Supr`) con auto-renumeración, zoom (`Ajustar` / `100%` / `Ctrl+Rueda`) y Undo/Redo (`Ctrl+Z` / `Ctrl+Y`).
  - `GdiAnnotationRenderer` y `AnnotationGeometryHelper`: renderizado PNG de alta fidelidad sobre copias de `original.png` manteniendo la imagen original intacta y todas las capas re-editables en `annotations.json`.
  - Apertura automática del editor al capturar y opción *Editar última captura* en el icono de bandeja del sistema.
  - Pruebas unitarias de renderizado no destructivo (dibuja cuadro, elimina cuadro y verifica restauración exacta de píxeles originales) y hit-testing por Z-order.
- **Hito 3 (Captura Multi-Monitor con Detección Inteligente de Ventanas)**:
  - `Win32WindowDetector` y `WindowTargetResolver`: enumeración en orden Z real con `DWMWA_EXTENDED_FRAME_BOUNDS`, filtrado de ventanas ocultas/cloaked UWP, soporte de sub-paneles sin traspasar ventanas detrás y fallback por monitor.
  - `ScreenCaptureService` y `FrozenScreenSnapshot`: congelación instantánea multi-monitor DPI-aware, recorte preciso a PNG sin pérdida y generación de miniaturas.
  - `CaptureOverlayWindow`: overlay interactivo estilo Screenpresso con fondo atenuado y ventana resaltada a brillo total, badge con título/dimensiones, captura por 1 clic, selección libre por arrastre, tecla `Alt` para ventana completa y guardado automático en `FileCaptureRepository`.
  - Pruebas unitarias adicionales para resolución Z-order y recorte multi-monitor con coordenadas negativas.
- **Hito 2 (Barra Superior Auto-Ocultable, Bandeja del Sistema y Atajos Globales)**:
  - `TopDockWindow`: barra flotante oscura centrada en el borde superior de la pantalla que descansa como pestaña discreta y se despliega suavemente al acercar el cursor sin robar foco (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`).
  - `TrayIconService`: icono nativo en la bandeja del sistema con menú contextual y opción de mostrar/ocultar la barra superior.
  - `GlobalHotkeyService`: registro global de atajos (`Impr Pant` / `Ctrl+Shift+S` para captura y `Ctrl+Shift+H` para bandeja inferior) y guardia de instancia única en `App`.
  - Pruebas unitarias adicionales para la geometría y zona de activación de `TopDockBoundsCalculator`.
- **Hito 1 (Base, Arquitectura y Dominio No Destructivo)**:
  - Repositorio Git con flujo de ramas `main` y `dev`, `.gitignore` y documentación (`README.md`, `docs/ARCHITECTURE.md`, `docs/ROADMAP.md`).
  - Solución `.NET 6` en Clean Architecture (`ClipPress.Core`, `ClipPress.Infrastructure`, `ClipPress.App`, `ClipPress.Core.Tests`) con configuración PerMonitorV2 DPI.
  - Modelos de dominio (`CaptureItem`, `PixelRect`, `DetectedWindowInfo`) y motor de anotaciones vectoriales no destructivas (`ArrowAnnotation`, `RectangleAnnotation`, `TextAnnotation`, `StepNumberAnnotation`, `AnnotationDocumentSerializer`, `StepNumberManager`, `UndoRedoStack`).
  - Repositorio local no destructivo (`FileCaptureRepository`) con escrituras atómicas preservando `original.png` intacto.
  - Suite inicial de 13 pruebas unitarias xUnit.
