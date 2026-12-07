# ClipPress v1.3.0

Aplicación nativa de escritorio para Windows (C# / .NET 6 WPF) enfocada **exclusivamente en la captura de pantallas**, edición vectorial no destructiva, atajo de captura personalizable (`Impr Pant` por defecto), clasificación automática por día, portapapeles inteligente dual y **control universal por agentes de IA (MCP + CLI JSON + Skill)**.

## Características v1.0.0

1. **Barra superior flotante estilo Fluent Glass**: Cápsula discreta en el borde superior central que se despliega suavemente al acercar el cursor para disparar capturas o abrir la bandeja sin robar foco.
2. **Detección inteligente de ventanas y regiones (Win32 + DWM)**: Congela el escritorio multi-monitor DPI-aware (`PerMonitorV2` + `BitBlt`), detecta ventanas y sub-paneles respetando el orden Z exacto (`DWMWA_EXTENDED_FRAME_BOUNDS`), captura con **1 clic** o **arrastre de región libre**, y permite forzar ventana completa con **`Alt`**.
3. **Editor de anotaciones NO destructivo**:
   - **Flechas (`A`)**, **Cuadros con 8 colores (`R`)**, **Texto editable en sitio (`T`)** y **Numeración secuencial `1, 2, 3...` (`N`)**.
   - **Re-editable después de guardar**: guarda `original.png` intacto + `annotations.json` + PNG renderizado. Puedes reabrir cualquier captura días después y mover, redimensionar, cambiar color o eliminar cualquier anotación (`Supr`) con **Undo/Redo (`Ctrl+Z` / `Ctrl+Y`)**.
   - **Nitidez real 1:1 y Zoom/Paneo**: rueda del ratón directa hacia el cursor (`20%`–`500%`), barra con `−`, Slider, `+`, `100%`, `Ajustar`, y paneo con `Espacio + arrastrar` o botón central.
4. **Bandeja inferior compacta y persistente**: Ventanita compacta y arrastrable (`368 × 456 px`, esquina inferior derecha) con cuadrícula vertical, selección individual y grupal (checkboxes, `Ctrl+Clic`, `Shift+Clic`, `Ctrl+A`), arrastre directo (Drag & Drop) y reapertura con doble clic.
5. **Portapapeles Inteligente Dual (Individual y Grupal)**:
   - **Individual (`Ctrl+C` en 1 captura)**: coloca simultáneamente `Bitmap` + `PNG` + `FileDrop` (`CF_HDROP`) + `Preferred DropEffect = Copy`. Pega con `Ctrl+V` en Word/Docs/WhatsApp (imagen) **o** directamente en cualquier carpeta / Google Drive (archivo `.png`) sin buscar el archivo en disco.
   - **Grupal (`Ctrl+C` en varias capturas)**: coloca todos los `.png` seleccionados en `CF_HDROP` para pegar/subir el lote completo con un solo `Ctrl+V`.
6. **Control por Agentes de IA (`Antigravity`, `Codex`, `OpenClaw`, `Claude Code`, `Cursor`)**:
   - **Servidor MCP nativo (`ClipPress.Cli.exe mcp`)** sobre `stdio` JSON-RPC 2.0 (9 herramientas + 3 recursos).
   - **CLI JSON determinista (`ClipPress.Cli.exe`)** para listar ventanas, capturar, anotar flujos paso a paso por lotes (`1, 2, 3...`, cuadros, flechas, texto), copiar y controlar la GUI viva vía Named Pipe IPC (`ClipPress_IPC_v1`).
   - **Skill universal**: [`.agents/skills/clippress/SKILL.md`](.agents/skills/clippress/SKILL.md), [`AGENTS.md`](AGENTS.md) y guía multi-agente [`docs/AI_AGENTS.md`](docs/AI_AGENTS.md).

## Atajos de Teclado

| Contexto | Atajo | Acción |
| :--- | :--- | :--- |
| Global | `Impr Pant` o `Ctrl+Shift+S` | Iniciar captura de ventana o región |
| Global | `Ctrl+Shift+H` | Mostrar / ocultar bandeja de capturas |
| Overlay de captura | `Clic` / `Arrastrar` / `Alt` / `Esc` | Capturar ventana / región libre / ventana completa / cancelar |
| Editor | `V`, `A`, `R`, `T`, `N` | Seleccionar, Flecha, Cuadro, Texto, Pasos `1..N` |
| Editor | `Ctrl+Z` / `Ctrl+Y` / `Supr` | Deshacer / Rehacer / Eliminar selección |
| Editor | `Rueda` / `Ctrl++` / `Ctrl+-` / `Ctrl+0` / `Ctrl+1` | Zoom interactivo / 100% nítido / Ajustar |
| Editor | `Espacio + Arrastrar` / `Botón central` | Desplazar (paneo) con zoom activo |
| Editor | `Ctrl+S` / `Ctrl+Shift+C` | Guardar / Guardar y Copiar |
| Bandeja | `Ctrl+C` / `Enter` / `Ctrl+A` / `Supr` | Copiar (dual) / Editar / Seleccionar todo / Eliminar |

## Requisitos y Uso

- Windows 10 / 11 (x64)
- [.NET 6.0 Desktop Runtime / SDK](https://dotnet.microsoft.com/download/dotnet/6.0)

### Ejecución rápida
Haz doble clic en `Abrir_ClipPress.bat` (o ejecuta directamente `publish\win-x64\ClipPress.App.exe` tras publicar).

### Compilación, Pruebas y Publicación

```powershell
# Compilar en modo Release
dotnet build ClipPress.sln -c Release

# Ejecutar pruebas unitarias (27 pruebas xUnit)
dotnet test ClipPress.sln -c Release

# Publicar ejecutable listo para uso diario
dotnet publish src/ClipPress.App/ClipPress.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/win-x64
```

## Ubicación de Capturas Locales

Las capturas no destructivas se clasifican automáticamente por día en `%LocalAppData%\ClipPress\Captures\yyyy-MM-dd\` (imagen `.png` visible directamente en el día y capas editables en `.project\<captureId>\`).

## Documentación

- [Integración con Agentes de IA (Antigravity, Codex, OpenClaw, Claude Code, Cursor)](docs/AI_AGENTS.md)
- [Skill portable del agente](.agents/skills/clippress/SKILL.md)
- [Arquitectura y decisiones técnicas](docs/ARCHITECTURE.md)
- [Hoja de ruta por hitos](docs/ROADMAP.md)
- [Registro de cambios](CHANGELOG.md)
