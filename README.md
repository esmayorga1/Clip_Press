# ClipPress

Aplicación nativa de escritorio para Windows (C# / .NET 6 WPF) enfocada **exclusivamente en la captura de pantallas**, edición no destructiva de anotaciones y portapapeles inteligente dual.

## Características v1.0 (Alcance Estricto)

1. **Barra superior flotante auto-ocultable**: Se muestra al acercar el cursor al borde superior central de la pantalla para capturar al instante.
2. **Detección inteligente de ventanas y regiones**: Congela la pantalla multi-monitor y detecta ventanas/sub-paneles con precisión de píxel usando Win32 + DWM.
3. **Editor de anotaciones NO destructivo**:
   - **Flechas** (color y grosor configurables).
   - **Cuadros / Rectángulos** con diferentes colores.
   - **Texto** editable.
   - **Numeración secuencial (`1, 2, 3, ...`)** con auto-incremento y renumeración.
   - **Re-editable después de guardar**: Todas las anotaciones se guardan como capas vectoriales (`annotations.json`) separadas de la imagen base (`original.png`). Puedes reabrir cualquier captura guardada y mover, editar o eliminar cualquier elemento.
4. **Bandeja inferior persistente**: Historial visual en la parte inferior para recuperar, editar o seleccionar capturas de forma individual o grupal.
5. **Portapapeles Inteligente Dual (Individual y Grupal)**:
   - **Individual (`Ctrl+C` en 1 captura)**: Coloca simultáneamente en el portapapeles la imagen (`Bitmap` + `PNG`) y la referencia de archivo (`CF_HDROP`). Pega con `Ctrl+V` en Word/Docs/WhatsApp (imagen) **o** directamente en cualquier carpeta / Google Drive (archivo `.png`), sin tener que buscar el archivo en disco.
   - **Grupal (`Ctrl+C` en varias capturas)**: Coloca la lista de archivos (`CF_HDROP`) para pegar/subir el lote completo con un solo `Ctrl+V` en carpetas o Google Drive.

## Requisitos

- Windows 10 / 11 (x64)
- [.NET 6.0 SDK](https://dotnet.microsoft.com/download/dotnet/6.0)

## Compilación y Pruebas

```powershell
# Compilar toda la solución
dotnet build ClipPress.sln

# Ejecutar pruebas unitarias
dotnet test ClipPress.sln

# Ejecutar la aplicación
dotnet run --project src/ClipPress.App/ClipPress.App.csproj
```

## Flujo de Ramas (Git)

- `main`: Rama estable con hitos verificados.
- `dev`: Rama de desarrollo activo. Cada hito se desarrolla y prueba en `dev` antes de integrarse en `main`.

## Documentación

- [Arquitectura y decisiones técnicas](docs/ARCHITECTURE.md)
- [Hoja de ruta por hitos](docs/ROADMAP.md)
- [Registro de cambios](CHANGELOG.md)
