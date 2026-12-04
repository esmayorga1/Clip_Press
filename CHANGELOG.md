# Changelog

Todos los cambios relevantes de **ClipPress** se documentan en este archivo siguiendo [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **Hito 1 (Base, Arquitectura y Dominio No Destructivo)**:
  - Repositorio Git con flujo de ramas `main` y `dev`, `.gitignore` y documentación (`README.md`, `docs/ARCHITECTURE.md`, `docs/ROADMAP.md`).
  - Solución `.NET 6` en Clean Architecture (`ClipPress.Core`, `ClipPress.Infrastructure`, `ClipPress.App`, `ClipPress.Core.Tests`) con configuración PerMonitorV2 DPI.
  - Modelos de dominio (`CaptureItem`, `PixelRect`, `DetectedWindowInfo`) y motor de anotaciones vectoriales no destructivas (`ArrowAnnotation`, `RectangleAnnotation`, `TextAnnotation`, `StepNumberAnnotation`, `AnnotationDocumentSerializer`, `StepNumberManager`, `UndoRedoStack`).
  - Repositorio local no destructivo (`FileCaptureRepository`) con escrituras atómicas preservando `original.png` intacto.
  - Suite inicial de 13 pruebas unitarias xUnit.
