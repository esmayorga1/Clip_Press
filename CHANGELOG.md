# Changelog

Todos los cambios relevantes de **ClipPress** se documentan en este archivo siguiendo [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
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
