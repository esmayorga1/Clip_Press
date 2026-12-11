---
name: clippress
description: >-
  Control ClipPress on Windows to list open windows with exact coordinates, take DPI-aware screenshots
  (screen, window, or region), import external images (PNG, JPG, BMP, GIF, TIFF, WEBP or base64) into
  the tray, add non-destructive vector annotations (arrows, colored boxes, editable text, sequential
  step badges 1..N, crop), copy single or grouped captures via Dual Clipboard (Word image +
  Folder/Google Drive PNG files), and control the live ClipPress Editor and History Tray UI.
---

# ClipPress — AI Agent Skill

Use this skill whenever the user asks you to take a screenshot, find open windows, locate saved captures, annotate a visual step-by-step workflow (boxes, arrows, text, numbers `1, 2, 3...`), open a capture in the ClipPress editor, show the capture tray, or copy screenshots for pasting into Word, folders, or Google Drive.

## 1. Where Things Live

- **CLI & MCP binary (Release)**: `<repo>\publish\win-x64\ClipPress.Cli.exe` (or `src\ClipPress.Cli\bin\Debug\net6.0-windows\ClipPress.Cli.exe` during development).
- **Desktop GUI binary (Release)**: `<repo>\publish\win-x64\ClipPress.App.exe` (quick launcher: `<repo>\Abrir_ClipPress.bat`).
- **Non-destructive captures folder**: `%LocalAppData%\ClipPress\Captures\<captureId>\`
  - `original.png` — untouched base screenshot (never overwritten).
  - `annotations.json` — editable vector layers (`arrow`, `rectangle`, `text`, `stepNumber`).
  - `ClipPress_<yyyyMMdd_HHmmss>_<token>.png` — flattened export image used for `Ctrl+V` into Word, folders, and Google Drive.
  - `thumb.png` — thumbnail shown in the compact bottom-right tray.
  - `metadata.json` — capture ID, timestamps, resolution, window title, annotation count.

## 2. Choose Your Interface (MCP Preferred, CLI Fallback)

### Option A — MCP Tools (when the `clippress` MCP server is connected)
| MCP Tool | Purpose |
| :--- | :--- |
| `clippress_status` | Repo path, capture count, monitor bounds, whether live GUI is running. |
| `clippress_list_windows` | Visible windows (and optional `includeChildren: true` sub-panels) with `title`, `processName`, `bounds (x,y,width,height)`, `zOrder`. |
| `clippress_capture` | Capture `screen`, `window` (`windowQuery`), or `region` (`x,y,width,height`), with optional `copyToClipboard: true`. |
| `clippress_import_image` | Import one or more external image files (`path` / `paths`) or `base64` into ClipPress's non-destructive tray, with optional inline `annotations`, `copyToClipboard`, `showTray`, or `openEditor` in one call. |
| `clippress_list_captures` | List saved captures newest-first with exact file paths. |
| `clippress_get_capture` | Full metadata + complete editable `annotations.json` (`captureId: "latest"` supported). |
| `clippress_annotate_workflow` | Atomic non-destructive batch: `add` arrows/boxes/texts/steps `1..N`, `removeIds`, or `clearExisting: true`; re-renders PNG & thumbnail. |
| `clippress_copy_to_clipboard` | Copy 1 capture (Dual: Word image + Folder/Drive `.png`) or multiple captures (Group `CF_HDROP` batch). |
| `clippress_control_ui` | Control live GUI via local Named Pipe IPC (`open_editor`, `show_history`, `hide_history`, `refresh_history`, `peek_top_dock`, `start_interactive_capture`). |
| `clippress_delete_capture` | Delete a capture directory cleanly. |

### Option B — Deterministic JSON CLI (works in any agent with shell access)
```powershell
$cli = "d:\003proyectos\003_Screnpreso\publish\win-x64\ClipPress.Cli.exe"

# Inspect status and visible windows
& $cli status
& $cli windows

# Capture a specific window and copy immediately
& $cli capture --window "Chrome" --copy

# Capture a custom region
& $cli capture --region 100,100,1280,720

# Import external images (PNG/JPG/BMP/GIF/TIFF/WEBP) directly into the tray and open Editor
& $cli import "C:\ruta\mi_diagrama.png" --title "Diagrama" --show-tray
& $cli import "C:\ruta\foto.jpg" --annotations '{"add":[{"type":"box","x":40,"y":80,"width":220,"height":44,"color":"red"},{"type":"step","x":24,"y":102,"color":"red"}]}' --copy --open

# Inspect saved captures and annotations
& $cli list --limit 10
& $cli get latest

# Annotate step-by-step workflow in one atomic batch
& $cli annotate batch latest --json '{"add":[{"type":"box","x":40,"y":80,"width":220,"height":44,"color":"red"},{"type":"step","x":24,"y":102,"color":"red"},{"type":"arrow","startX":320,"startY":102,"endX":265,"endY":102,"color":"blue"},{"type":"text","x":330,"y":86,"text":"Haz clic aquí","color":"white","fontSize":20}]}' --copy

# Open live Editor or compact History Tray in the running desktop GUI
& $cli open latest
& $cli history

# Group copy multiple captures for batch Ctrl+V into Google Drive or any folder
& $cli copy <id1> <id2> <id3>
```

## 3. Standard Visual Workflow Recipe (End-to-End)

When the user asks *"tómale un pantallazo a X y muéstrame el flujo paso a paso"*:

1. **Locate targets**: Call `clippress_list_windows` (or `clippress windows`) to find the exact window title/process and screen bounds.
2. **Capture**: Call `clippress_capture` with `mode: "window"` and `windowQuery` (or `mode: "screen"` / `"region"`).
3. **Inspect coordinates**: Open/read the returned `originalImagePath` (or `renderedImagePath`) so your annotation coordinates (`0..width`, `0..height`) land accurately on the real UI buttons/fields!
4. **Annotate cleanly (non-destructively)**: Call `clippress_annotate_workflow` with `add`:
   - Use **`box`** (`color`: `"red"`, `"green"`, `"blue"`, `"yellow"`, `"orange"`, `"purple"`) around target controls.
   - Use **`step`** (`1, 2, 3...` auto-incremented) right beside each box to show order.
   - Use **`arrow`** to guide the eye between steps or point from a label to a button.
   - Use **`text`** for short, crisp explanations.
   - Never modify `original.png` directly — ClipPress preserves it so the user can still delete or adjust any annotation later!
5. **Deliver to the user**:
   - Set `copyToClipboard: true` (or call `clippress_copy_to_clipboard`) so the user can immediately press `Ctrl+V` in Word, a folder, or Google Drive.
   - If the ClipPress GUI is running (`guiRunning: true`), call `clippress_control_ui` with `action: "open_editor"` (and `captureId`) or `action: "show_history"` so the user sees the annotated capture live on screen!

## 4. Supported Colors (Names or Hex)

`red`/`rojo`, `blue`/`azul`, `green`/`verde`, `yellow`/`amarillo`, `orange`/`naranja`, `purple`/`morado`, `white`/`blanco`, `black`/`negro`, `transparent`, or any `#RRGGBB` / `#AARRGGBB` hex string.
