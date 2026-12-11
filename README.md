<div align="center">

# ClipPress

**Captura inteligente de pantallas para Windows, bandeja 3×3 con arrastre múltiple, edición vectorial no destructiva y control nativo por agentes de IA.**

[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0078D6?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/esmayorga1/Clip_Press)
[![Runtime](https://img.shields.io/badge/.NET-6.0%20WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/6.0)
[![Architecture](https://img.shields.io/badge/Architecture-Clean%20Architecture-1F2937?style=for-the-badge)](docs/ARCHITECTURE.md)
[![AI Ready](https://img.shields.io/badge/AI%20Agents-MCP%20%2B%20CLI%20JSON-E53935?style=for-the-badge)](docs/AI_AGENTS.md)
[![Tests](https://img.shields.io/badge/Tests-81%20xUnit%20Passing-2E7D32?style=for-the-badge)](#compilación-pruebas-y-publicación)

<p>
  <a href="#características-principales">Características</a> •
  <a href="#flujo-de-trabajo">Flujo de trabajo</a> •
  <a href="#atajos-de-teclado">Atajos</a> •
  <a href="#almacenamiento-y-destino">Almacenamiento</a> •
  <a href="#control-por-agentes-de-ia">Agentes de IA</a> •
  <a href="#inicio-rápido">Inicio rápido</a> •
  <a href="#arquitectura">Arquitectura</a>
</p>

</div>

---

## Descripción

**ClipPress** es una aplicación nativa de escritorio para Windows (C# / `.NET 6 WPF`) diseñada para ofrecer un flujo de captura de pantalla **rápido, nítido y sin fricción**:

- Capturas en un clic (ventana, panel interno o región libre) con atajo global personalizable (`Impr Pant` por defecto).
- Copia automática al portapapeles dual + apertura directa de la **bandeja moderna 3×3**, abriendo el editor únicamente cuando necesitas anotar.
- Arrastre múltiple directo hacia **OneDrive**, **Google Drive** o carpetas de Windows.
- Organización automática en carpetas por día (`yyyy-MM-dd`) en la **carpeta de destino que tú elijas**, preservando siempre `original.png` para re-edición 100% no destructiva.

---

## Características Principales

| Módulo | Qué ofrece |
| :--- | :--- |
| **Atajo Global Personalizable** | Usa **`Impr Pant`** por defecto o configura cualquier tecla/combinación (`F9`, `Ctrl+Shift+S`, etc.) desde la app. Incluye respaldo automático `WH_KEYBOARD_LL` cuando Windows u otra app reservan la tecla. |
| **Detección Inteligente Win32 + DWM** | Escritorio congelado multi-monitor con `PerMonitorV2` + `BitBlt` y detección de ventanas/sub-paneles por orden Z exacto (`DWMWA_EXTENDED_FRAME_BOUNDS`). Un clic captura el objetivo; arrastrar selecciona región libre; `Alt` fuerza ventana completa. |
| **Bandeja Moderna 3×3** | Ventana flotante compacta de esquina (`3×3` = 9 miniaturas visibles) con decodificación directa en alta nitidez, **importación por arrastre (Drag & Drop)**, botón **`+ Imagen`** y pegado directo **`Ctrl+V`** (PNG, JPG, BMP, GIF, TIFF, WEBP), botones rápidos **Copiar** y **Editar** en hover, selección grupal (`Checkbox`, `Ctrl+Clic`, `Shift+Clic`, `Ctrl+A`) y **arrastre múltiple** hacia OneDrive, Google Drive o carpetas. |
| **Portapapeles Inteligente Dual** | **1 captura (`Ctrl+C`)**: coloca `Bitmap` + `PNG` + `CF_HDROP` + `Copy` a la vez (pega imagen en Word/Docs/Teams **o** archivo `.png` en carpetas/Drive). **Varias capturas**: copia el lote completo `.png` en `CF_HDROP`. |
| **Editor Studio No Destructivo** | Interfaz moderna de 3 zonas (rail vertical de herramientas, lienzo con zoom `20%–500%` y nitidez real `1:1`, inspector contextual derecho). Herramientas: **Flechas (`A`)**, **Cuadros con 6 fondos (`R`)**, **Texto editable en sitio (`T`)**, **Pasos secuenciales `1..N` (`N`)** y **Recorte no destructivo (`C`)**, con tamaños personalizados y `Undo/Redo`. |
| **Carpeta de Destino y Clasificación Diaria** | Define libremente dónde guardar todas tus capturas desde **`Destino...`** en la bandeja o desde el ícono del sistema. Organiza automáticamente cada imagen por fecha (`yyyy-MM-dd\ClipPress_*.png`) sin perder las capas editables. |
| **Actualización Automática Integrada** | Botón **`Actualizar`** en la Bandeja 3×3 y menú del sistema con aviso visual cuando hay una nueva versión en **GitHub Releases**, verificación SHA-256, instalación atómica con respaldo automático y reinicio sin perder tus capturas ni ajustes. |
| **Barra Superior Flotante** | Cápsula minimalista estilo Fluent 2 en el borde superior central que se despliega suavemente al acercar el cursor sin robar foco. |
| **Control por Agentes de IA** | Servidor **MCP nativo (`stdio` JSON-RPC 2.0)**, **CLI JSON determinista** e **IPC local** para que agentes como Antigravity, Codex, OpenClaw, Claude Code o Cursor capturen, anoten y copien pantallas automáticamente. |

---

## Flujo de Trabajo

```mermaid
flowchart LR
    A["Impr Pant / Barra superior"] --> B["Overlay DPI-aware<br/>(1 clic o región)"]
    B --> C["Guardado diario<br/>yyyy-MM-dd + .project"]
    C --> D["Copia Dual automática<br/>(Word + Archivo .png)"]
    D --> E["Bandeja moderna 3×3<br/>Lista para pegar o arrastrar"]
    E -->|"Ctrl+V / Arrastrar 1 o N"| F["Word, OneDrive,<br/>Drive o Carpetas"]
    E -->|"Clic en Editar / Doble clic"| G["Editor Studio<br/>(Flechas, Cuadros, Texto, 1..N, Recorte)"]
    G -->|"Ctrl+S / Guardar"| E
```

---

## Atajos de Teclado

### Globales y Captura

| Contexto | Atajo | Acción |
| :--- | :--- | :--- |
| **Global** | `Impr Pant` *(personalizable)* | Iniciar captura de ventana o región |
| **Global** | `Ctrl + Shift + H` | Mostrar / ocultar la bandeja 3×3 |
| **Overlay de captura** | `Clic` | Capturar ventana o sub-panel resaltado |
| **Overlay de captura** | `Arrastrar` | Capturar región libre con lupa de precisión |
| **Overlay de captura** | `Alt` *(mantener)* | Forzar captura de la ventana completa |
| **Overlay de captura** | `Esc` | Cancelar captura |

### Bandeja 3×3

| Atajo / Gesto | Acción |
| :--- | :--- |
| `Ctrl + C` | Copiar captura seleccionada (dual) o lote de archivos `.png` |
| `Arrastrar` *(1 o varias seleccionadas)* | Subir / copiar archivos `.png` directamente a OneDrive, Google Drive o carpetas |
| `Doble clic` o `Enter` | Abrir captura en el Editor Studio |
| `Checkbox` / `Ctrl + Clic` / `Shift + Clic` / `Ctrl + A` | Selección múltiple o total |
| `Supr` | Eliminar capturas seleccionadas |
| `Esc` | Limpiar selección o cerrar bandeja |

### Editor Studio

| Atajo | Acción |
| :--- | :--- |
| `V` · `A` · `R` · `T` · `N` · `C` | Seleccionar · Flecha · Cuadro · Texto · Pasos `1..N` · Recorte |
| `Ctrl + Z` / `Ctrl + Y` / `Supr` | Deshacer / Rehacer / Eliminar anotación seleccionada |
| `Rueda` · `Ctrl + +` · `Ctrl + -` | Zoom interactivo hacia el cursor (`20%` – `500%`) |
| `Ctrl + 1` / `Ctrl + 0` | Zoom `100%` nitidez real / Ajustar a ventana |
| `Espacio + Arrastrar` / `Botón central` | Desplazar (paneo) con zoom activo |
| `Ctrl + S` / `Ctrl + Shift + C` | Guardar / Guardar y copiar al portapapeles |

---

## Almacenamiento y Destino

Por defecto las capturas se guardan en `%LocalAppData%\ClipPress\Captures\`, pero puedes cambiar la carpeta raíz en cualquier momento desde:

- Botón **`Destino...`** en la barra de acciones de la bandeja 3×3.
- Ícono de ClipPress en la bandeja del sistema → **`Cambiar carpeta de guardado...`**
- Clic derecho en la barra superior → **`Cambiar carpeta de guardado...`**

La estructura generada es limpia, buscable por fecha y **100% no destructiva**:

```text
<CarpetaDestino>\
├── 2026-12-06\
│   ├── ClipPress_20261206_143022_a1b2.png   ← Imagen final lista para ver, compartir o subir
│   └── .project\                            ← Carpeta oculta para edición no destructiva
│       └── <captureId>\
│           ├── original.png                 ← Captura original intacta (nunca se sobrescribe)
│           ├── annotations.json             ← Capas vectoriales y recorte editables
│           ├── thumb.png                    ← Miniatura HD (640×400)
│           └── metadata.json                ← Metadatos de ventana, fecha y dimensiones
└── 2026-12-07\
    └── ...
```

Las preferencias del usuario (atajo de captura y carpeta de destino personalizada) se guardan en `%LocalAppData%\ClipPress\settings.json`.

---

## Control por Agentes de IA

ClipPress incluye soporte de primera clase para automatización desde agentes de IA (**Antigravity**, **Codex**, **OpenClaw**, **Claude Code**, **Cursor**):

- **Servidor MCP nativo (`stdio` JSON-RPC 2.0)** con 10 herramientas (`clippress_import_image`, `clippress_capture`, `clippress_annotate_workflow`, etc.) y 3 recursos:
  ```powershell
  publish\win-x64\ClipPress.Cli.exe mcp
  ```
- **CLI JSON determinista** para ventanas, capturas, anotaciones vectoriales por lote, copia dual y control IPC de la GUI viva:
  ```powershell
  publish\win-x64\ClipPress.Cli.exe status
  publish\win-x64\ClipPress.Cli.exe windows
  publish\win-x64\ClipPress.Cli.exe capture --mode screen --copy
  ```

> Consulta la guía paso a paso por plataforma en [`docs/AI_AGENTS.md`](docs/AI_AGENTS.md) y el skill portable en [`.agents/skills/clippress/SKILL.md`](.agents/skills/clippress/SKILL.md).

---

## Inicio Rápido

### Requisitos

- **Windows 10 / 11** (`x64`)
- [**.NET 6.0 Desktop Runtime / SDK**](https://dotnet.microsoft.com/download/dotnet/6.0)

### Instalación en Windows y Actualización Automática

Para instalar ClipPress en `%LocalAppData%\Programs\ClipPress` (sin requerir permisos de administrador, con acceso en el Menú Inicio y listo para actualizarse con un clic desde el botón **`Actualizar`**):

```powershell
# Instalar usando la compilación local (publish/win-x64) o el último release de GitHub
.\scripts\install-clippress.ps1

# O instalar directamente desde GitHub Releases con acceso directo en Escritorio e inicio con Windows
.\scripts\install-clippress.ps1 -FromGitHub -DesktopShortcut -StartWithWindows
```

Para generar un nuevo release listo para GitHub Releases (o dejar que `.github/workflows/release.yml` lo publique automáticamente al hacer `git push origin v1.4.0`):

```powershell
.\scripts\build-release.ps1
```

### Ejecución inmediata

Haz doble clic en [`Abrir_ClipPress.bat`](Abrir_ClipPress.bat) en la raíz del proyecto (o ejecuta directamente `publish\win-x64\ClipPress.App.exe` tras publicar).

### Compilación, Pruebas y Publicación

```powershell
# 1. Compilar toda la solución en modo Release (0 errores, 0 advertencias)
dotnet build ClipPress.sln -c Release

# 2. Ejecutar suite completa de pruebas unitarias (81 pruebas xUnit)
dotnet test ClipPress.sln -c Release --no-build

# 3. Publicar aplicación WPF + CLI/MCP en publish/win-x64/
dotnet publish src/ClipPress.App/ClipPress.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o publish/win-x64
dotnet publish src/ClipPress.Cli/ClipPress.Cli.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o publish/win-x64
```

---

## Arquitectura

ClipPress sigue estrictamente **Clean Architecture** separando dominio puro, infraestructura Windows, interfaz WPF y automatización CLI/MCP:

| Proyecto | Responsabilidad |
| :--- | :--- |
| [`src/ClipPress.Core`](src/ClipPress.Core) | Modelos de dominio (`CaptureItem`, `AnnotationDocument`, `HotkeyBinding`, `AppSettings`), contratos e inteligencia de resolución de objetivos sin dependencias de UI/Win32. |
| [`src/ClipPress.Infrastructure`](src/ClipPress.Infrastructure) | Captura Win32/DWM (`BitBlt`, `PerMonitorV2`), ganchos globales de teclado (`RegisterHotKey` + `WH_KEYBOARD_LL`), almacenamiento por día no destructivo, renderizado GDI+, portapapeles dual y Named Pipe IPC. |
| [`src/ClipPress.App`](src/ClipPress.App) | Aplicación nativa WPF: barra superior Fluent, overlay congelado, bandeja moderna 3×3, Editor Studio y diálogos de configuración de atajo y destino. |
| [`src/ClipPress.Cli`](src/ClipPress.Cli) | CLI JSON determinista + servidor MCP nativo (`stdio` JSON-RPC 2.0) sin dependencias externas. |
| [`tests/ClipPress.Core.Tests`](tests/ClipPress.Core.Tests) | Suite xUnit (`81` pruebas) que valida almacenamiento diario, importación de imágenes, anotaciones, recorte, captura, atajos, destino personalizable, auto-actualización y protocolo MCP. |

---

## Documentación

- [Guía de Agentes de IA (`Antigravity`, `Codex`, `OpenClaw`, `Claude Code`, `Cursor`)](docs/AI_AGENTS.md)
- [Skill portable de ClipPress](.agents/skills/clippress/SKILL.md)
- [Instrucciones para agentes colaboradores (`AGENTS.md`)](AGENTS.md)
- [Arquitectura y decisiones técnicas](docs/ARCHITECTURE.md)
- [Hoja de ruta por hitos](docs/ROADMAP.md)
- [Registro de cambios (`CHANGELOG.md`)](CHANGELOG.md)
