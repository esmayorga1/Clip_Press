# Arquitectura de ClipPress

## 1. Visión General

ClipPress sigue los principios de **Clean Architecture** y **MVVM** sobre **.NET 6 WPF**, separando completamente la lógica de dominio y persistencia de la infraestructura específica de Windows (Win32/DWM/Portapapeles) y de la interfaz gráfica.

```text
ClipPress.App (WPF UI + MVVM)
  ├── depende de → ClipPress.Core (Dominio, Modelos, Contratos, Servicios puros)
  └── depende de → ClipPress.Infrastructure (Win32, Captura, Renderizado, Disco, Portapapeles)
                       └── depende de → ClipPress.Core

ClipPress.Core.Tests (xUnit)
  ├── prueba → ClipPress.Core
  └── prueba → ClipPress.Infrastructure
```

## 2. Capas del Sistema

### `ClipPress.Core` (Sin dependencias de UI ni Win32)
- **Modelos de dominio**:
  - `CaptureItem`: Metadatos de una captura persistida (ID, fecha, dimensiones, nombre de ventana, rutas a `original.png`, `annotations.json`, `rendered.png`, `thumb.png`).
  - `AnnotationDocument`: Documento vectorial versionado (`SchemaVersion = 1`) con las anotaciones de una captura.
  - Polimorfismo JSON (`AnnotationItem`) exclusivamente para los 4 tipos de la v1.0:
    - `ArrowAnnotation`
    - `RectangleAnnotation`
    - `TextAnnotation`
    - `StepNumberAnnotation`
- **Servicios de dominio**:
  - `AnnotationDocumentSerializer`: Serialización/deserialización determinista en JSON con soporte polimórfico seguro y clonado profundo.
  - `StepNumberManager`: Cálculo del siguiente número consecutivo (`1, 2, 3, ...`) y renumeración compacta al eliminar pasos.
  - `UndoRedoStack<T>`: Historial de deshacer/rehacer (`Ctrl+Z` / `Ctrl+Y`) inmutable basado en snapshots del documento.
- **Contratos (Interfaces)**:
  - `ICaptureRepository`: Almacenamiento no destructivo en disco.
  - `IScreenCapturer`: Captura de pantalla multi-monitor.
  - `IWindowDetector`: Detección de rectángulos de ventanas y sub-paneles.
  - `IClipboardService`: Portapapeles inteligente dual (individual y grupal).
  - `IAnnotationRenderer`: Aplanado de `original.png` + `AnnotationDocument` → `rendered.png`.

### `ClipPress.Infrastructure` (Integración nativa Windows)
- **`Storage/FileCaptureRepository`**: Gestiona `%LocalAppData%\ClipPress\Captures\<captureId>\` manteniendo separados los 4 archivos de cada captura:
  - `original.png` (inmutable, nunca se sobrescribe al editar).
  - `annotations.json` (capas vectoriales editables).
  - `ClipPress_<yyyyMMdd_HHmmss>.png` (imagen aplanada lista para exportar/pegar como archivo).
  - `thumb.png` (miniatura para la bandeja inferior).
  - `metadata.json` (título, fecha de creación/actualización, dimensiones, ventana origen).
- **`Win32/`** *(Hitos 2 y 3)*: Detección de ventanas (`EnumWindows`, `DwmGetWindowAttribute` con `DWMWA_EXTENDED_FRAME_BOUNDS`, `EnumChildWindows`), atajos globales (`RegisterHotKey`) y manejo de DPI Per-Monitor V2.
- **`Clipboard/`** *(Hito 5)*: `SmartClipboardService` basado en `System.Windows.DataObject` combinando `Bitmap`, `PNG`, `FileDrop` (`CF_HDROP`) y `Preferred DropEffect` (`Copy`).
- **`Rendering/`** *(Hito 4)*: Renderizador de alta fidelidad que genera `rendered.png` y `thumb.png` a partir de `original.png` + `AnnotationDocument`.

### `ClipPress.App` (Presentación WPF / MVVM)
- `TopDockWindow`: Barra flotante superior auto-ocultable *(Hito 2)*.
- `CaptureOverlayWindow`: Overlay multi-monitor congelado con resaltado de ventanas y arrastre libre *(Hito 3)*.
- `EditorWindow`: Editor vectorial no destructivo con Flechas, Cuadros, Texto y Numeración *(Hito 4)*.
- `HistoryDockWindow`: Bandeja inferior persistente con selección individual/grupal y `Ctrl+C` dual *(Hito 5)*.

## 3. Decisiones de Arquitectura (ADRs)

### ADR-001: Elección de .NET 6 WPF sobre Electron
- **Contexto**: ClipPress reside en memoria permanentemente para mostrar la barra superior y capturar ventanas en milisegundos.
- **Decisión**: Usar C# / .NET 6 WPF nativo.
- **Consecuencias**: Acceso directo a Win32/DWM y `DataObject` del portapapeles de Windows sin puentes IPC, consumo reducido de RAM (~50 MB) y máxima fidelidad en pantallas multi-DPI.

### ADR-002: Persistencia No Destructiva mediante Sidecar JSON
- **Contexto**: El usuario necesita reabrir capturas ya guardadas y poder mover o eliminar anotaciones (cuadros, flechas, texto, números) sin degradar la imagen base.
- **Decisión**: Nunca modificar `original.png`. Persistir las capas vectoriales en `annotations.json` y regenerar la imagen aplanada `ClipPress_<timestamp>.png` en cada guardado.
- **Consecuencias**: Edición 100% reversible e ilimitada, cero pérdida por recompresión, y archivo `.png` final siempre listo en disco para `CF_HDROP`.

### ADR-003: Portapapeles Inteligente Dual (`Bitmap` + `PNG` + `CF_HDROP`)
- **Contexto**: El usuario desea presionar `Ctrl+C` una sola vez y poder pegar la captura como imagen en Word/Docs o como archivo en carpetas/Google Drive (individual o grupal).
- **Decisión**: En modo individual, poblar simultáneamente `DataFormats.Bitmap`, `"PNG"`, `DataFormats.FileDrop` y `"Preferred DropEffect"` (`Copy`). En modo grupal, poblar `DataFormats.FileDrop` con todas las rutas seleccionadas y `"Preferred DropEffect"` (`Copy`).
- **Consecuencias**: Cada aplicación destino elige automáticamente el formato nativo que espera, eliminando el flujo manual de abrir carpetas para copiar archivos.
