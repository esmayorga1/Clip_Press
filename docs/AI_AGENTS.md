# Integración de ClipPress con Agentes de IA

**ClipPress v1.4** expone una interfaz estándar **MCP (Model Context Protocol sobre `stdio`, 10 herramientas y 3 recursos)**, un **CLI JSON determinista** y un **Skill portable (`SKILL.md`)** para que cualquier agente de IA pueda tomar capturas, **importar imágenes externas (archivos o base64)** a la bandeja, inspeccionar ventanas, dibujar flujos de trabajo paso a paso (`1, 2, 3...`, cuadros con fondo, flechas, texto y recorte no destructivo), abrir el editor en vivo y copiar al portapapeles dual.

> **Ruta del binario publicado**: `d:\003proyectos\003_Screnpreso\publish\win-x64\ClipPress.Cli.exe`
> *(Ajústala si moviste el repositorio a otra carpeta).*

---

## 1. Antigravity

### Skill (descubrimiento automático)
- Dentro de este proyecto, Antigravity descubre automáticamente `.agents/skills/clippress/SKILL.md`.
- Para usarlo desde **cualquier proyecto en tu PC**, ejecuta:
  ```powershell
  powershell -ExecutionPolicy Bypass -File scripts/install-agent-skill.ps1
  ```

### Servidor MCP (`~/.gemini/config/mcp_config.json` o `mcp_config.json` del workspace)
```json
{
  "mcpServers": {
    "clippress": {
      "command": "d:\\003proyectos\\003_Screnpreso\\publish\\win-x64\\ClipPress.Cli.exe",
      "args": ["mcp"]
    }
  }
}
```

---

## 2. OpenAI Codex

### Skill + `AGENTS.md`
- Codex lee automáticamente `AGENTS.md` y `.agents/skills/clippress/SKILL.md`.
- El script `scripts/install-agent-skill.ps1` también puede instalar el skill en `~/.codex/skills/clippress`.

### Servidor MCP (`~/.codex/config.toml`)
```toml
[mcp_servers.clippress]
command = "d:\\003proyectos\\003_Screnpreso\\publish\\win-x64\\ClipPress.Cli.exe"
args = ["mcp"]
```

---

## 3. OpenClaw

### Skill
- Copia la carpeta `.agents/skills/clippress` al directorio de skills de tu agente OpenClaw (o ejecuta `scripts/install-agent-skill.ps1 -TargetDir "<ruta_skills_openclaw>"`).

### Servidor MCP
Agrega el servidor `stdio` en tu configuración MCP de OpenClaw:
```json
{
  "mcpServers": {
    "clippress": {
      "command": "d:\\003proyectos\\003_Screnpreso\\publish\\win-x64\\ClipPress.Cli.exe",
      "args": ["mcp"]
    }
  }
}
```

---

## 4. Claude Code

```powershell
claude mcp add clippress -- "d:\003proyectos\003_Screnpreso\publish\win-x64\ClipPress.Cli.exe" mcp
```

---

## 5. Cursor

Crea o edita `.cursor/mcp.json`:
```json
{
  "mcpServers": {
    "clippress": {
      "command": "d:\\003proyectos\\003_Screnpreso\\publish\\win-x64\\ClipPress.Cli.exe",
      "args": ["mcp"]
    }
  }
}
```

---

## 6. Ejemplos de Peticiones que Puedes Hacerle a Cualquier Agente

- *"Usa ClipPress para listar qué ventanas tengo abiertas y tómale un pantallazo a Chrome."*
- *"Importa la imagen `C:\Users\...\diagrama.png` en ClipPress, encierra en un cuadro azul el módulo API, ponle el paso 1, una flecha roja y ábrela en el editor para ajustarla."*
- *"Revisa la última captura de ClipPress, encierra en un cuadro rojo el botón Guardar, coloca el paso 1 al lado, agrega una flecha azul con el texto 'Clic aquí', ábrelo en el editor de ClipPress y cópialo al portapapeles."*
- *"Muestra la ventanita de bandeja de ClipPress y copia las últimas 3 capturas como grupo para pegarlas en mi Google Drive."*
- *"Abre la captura anterior y elimina el cuadro rojo que agregamos (sin dañar la imagen original)."*

---

## 7. Control de la Interfaz Viva (IPC)

Cuando **ClipPress** (`ClipPress.App.exe`) está corriendo en tu escritorio, abre automáticamente el canal local seguro `\\.\pipe\ClipPress_IPC_v1` (restringido a tu usuario de Windows). Eso permite que cualquier agente:
- Abra `EditorWindow` en una captura específica (`clippress_control_ui` → `open_editor` / `ClipPress.Cli.exe open latest`).
- Muestre u oculte la ventanita compacta de historial (`show_history` / `hide_history`).
- Refresque las miniaturas al instante tras capturar o anotar (`refresh_history`).
- Inicie el overlay interactivo de detección de ventanas (`start_interactive_capture`).
