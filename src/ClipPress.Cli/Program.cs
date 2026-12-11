using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ClipPress.Cli.Mcp;
using ClipPress.Cli.Services;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Ipc;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.Cli;

/// <summary>
/// Entry point for ClipPress.Cli — deterministic JSON CLI (and MCP server in Hito 8)
/// allowing any AI agent (Antigravity, Codex, OpenClaw, Claude Code, Cursor) to control ClipPress.
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions OutputJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions InputJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        try
        {
            NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch
        {
            // Ignore on older Windows builds.
        }

        if (args.Length == 0 || IsHelpFlag(args[0]))
        {
            PrintHelp();
            return 0;
        }

        var facade = new ClipPressAutomationFacade();
        string command = args[0].Trim().ToLowerInvariant();
        string[] rest = args.Skip(1).ToArray();

        try
        {
            switch (command)
            {
                case "mcp":
                {
                    var mcpServer = new ClipPressMcpServer(facade);
                    await mcpServer.RunStdioLoopAsync(Console.In, Console.Out);
                    return 0;
                }

                case "status":
                    WriteJson(await facade.GetStatusAsync());
                    return 0;

                case "windows":
                {
                    bool includeChildren = HasFlag(rest, "--children");
                    var windows = facade.ListVisibleWindows(includeChildren);
                    WriteJson(new { count = windows.Count, windows });
                    return 0;
                }

                case "capture":
                    return await HandleCaptureAsync(facade, rest);

                case "import":
                    return await HandleImportAsync(facade, rest);

                case "list":
                {
                    int limit = GetIntOption(rest, "--limit") ?? 25;
                    var items = await facade.ListCapturesAsync(limit);
                    WriteJson(new { count = items.Count, capturesDirectory = facade.CapturesDirectory, captures = items });
                    return 0;
                }

                case "get":
                {
                    string id = rest.FirstOrDefault() ?? "latest";
                    var detail = await facade.GetCaptureAsync(id);
                    string annotationsJson = AnnotationDocumentSerializer.Serialize(detail.Annotations);
                    using var docElem = JsonDocument.Parse(annotationsJson);
                    WriteJson(new
                    {
                        capture = detail.Capture,
                        annotations = docElem.RootElement.Clone()
                    });
                    return 0;
                }

                case "annotate":
                    return await HandleAnnotateAsync(facade, rest);

                case "copy":
                {
                    var ids = rest.Where(a => !a.StartsWith('-')).ToList();
                    if (ids.Count == 0)
                    {
                        ids.Add("latest");
                    }

                    var copied = await facade.CopyCapturesAsync(ids);
                    WriteJson(new
                    {
                        success = true,
                        mode = copied.Count == 1 ? "dual-single" : "group-filedrop",
                        count = copied.Count,
                        captureIds = copied.Select(c => c.Id).ToArray(),
                        files = copied.Select(c => c.RenderedImagePath).ToArray()
                    });
                    return 0;
                }

                case "open":
                {
                    string? id = rest.FirstOrDefault(a => !a.StartsWith('-'));
                    var resp = await facade.ControlUiAsync(ClipPressIpcProtocol.ActionOpenEditor, id ?? "latest");
                    WriteJson(resp);
                    return resp.Success ? 0 : 1;
                }

                case "history":
                {
                    string action = HasFlag(rest, "--hide")
                        ? ClipPressIpcProtocol.ActionHideHistory
                        : ClipPressIpcProtocol.ActionShowHistory;
                    var resp = await facade.ControlUiAsync(action);
                    WriteJson(resp);
                    return resp.Success ? 0 : 1;
                }

                case "refresh":
                {
                    var resp = await facade.ControlUiAsync(ClipPressIpcProtocol.ActionRefreshHistory);
                    WriteJson(resp);
                    return resp.Success ? 0 : 1;
                }

                case "interactive":
                {
                    var resp = await facade.ControlUiAsync(ClipPressIpcProtocol.ActionStartInteractiveCapture);
                    WriteJson(resp);
                    return resp.Success ? 0 : 1;
                }

                case "delete":
                {
                    string? id = rest.FirstOrDefault(a => !a.StartsWith('-'));
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        throw new ArgumentException("Usage: clippress delete <captureId>");
                    }

                    bool deleted = await facade.DeleteCaptureAsync(id);
                    WriteJson(new { success = deleted, captureId = id });
                    return deleted ? 0 : 1;
                }

                case "help":
                    PrintHelp();
                    return 0;

                default:
                    WriteError($"Unknown command '{command}'. Run 'ClipPress.Cli help' for usage.");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            WriteError(ex.Message);
            return 1;
        }
    }

    private static async Task<int> HandleCaptureAsync(ClipPressAutomationFacade facade, string[] args)
    {
        bool copy = HasFlag(args, "--copy");
        string? windowQuery = GetOptionValue(args, "--window");
        string? regionText = GetOptionValue(args, "--region");
        int? monitorIndex = GetIntOption(args, "--monitor");

        CaptureRequestOptions options;
        if (!string.IsNullOrWhiteSpace(windowQuery))
        {
            options = new CaptureRequestOptions("window", WindowQuery: windowQuery, CopyToClipboard: copy);
        }
        else if (!string.IsNullOrWhiteSpace(regionText))
        {
            PixelRect rect = ParsePixelRect(regionText);
            options = new CaptureRequestOptions("region", Region: rect, CopyToClipboard: copy);
        }
        else
        {
            options = new CaptureRequestOptions("screen", MonitorIndex: monitorIndex, CopyToClipboard: copy);
        }

        var capture = await facade.CaptureAsync(options);
        WriteJson(new
        {
            success = true,
            copiedToClipboard = copy,
            capture
        });
        return 0;
    }

    private static async Task<int> HandleImportAsync(ClipPressAutomationFacade facade, string[] args)
    {
        bool copy = HasFlag(args, "--copy");
        bool showTray = HasFlag(args, "--show-tray");
        bool openEditor = HasFlag(args, "--open");
        string? title = GetOptionValue(args, "--title");
        string? base64 = GetOptionValue(args, "--base64");
        string? annotationsJson = GetOptionValue(args, "--annotations");
        string? annotationsFile = GetOptionValue(args, "--annotations-file");

        AnnotationBatchRequest? annotations = null;
        if (!string.IsNullOrWhiteSpace(annotationsFile))
        {
            string rawJson = await File.ReadAllTextAsync(annotationsFile);
            annotations = JsonSerializer.Deserialize<AnnotationBatchRequest>(rawJson, InputJsonOptions);
        }
        else if (!string.IsNullOrWhiteSpace(annotationsJson))
        {
            annotations = JsonSerializer.Deserialize<AnnotationBatchRequest>(annotationsJson, InputJsonOptions);
        }

        var valueFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--title", "--base64", "--annotations", "--annotations-file"
        };

        var filePaths = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (valueFlags.Contains(token))
            {
                i++; // skip option value
                continue;
            }

            if (token.StartsWith('-'))
            {
                continue;
            }

            filePaths.Add(token);
        }

        var result = await facade.ImportImagesAsync(new ImportImageRequestOptions(
            Paths: filePaths,
            Base64Image: base64,
            Title: title,
            Annotations: annotations,
            CopyToClipboard: copy,
            ShowTray: showTray,
            OpenEditor: openEditor));

        WriteJson(new
        {
            success = true,
            count = result.Captures.Count,
            copiedToClipboard = result.CopiedToClipboard,
            guiNotified = result.GuiNotified,
            capture = result.Captures.Count == 1 ? result.Captures[0] : null,
            captures = result.Captures
        });
        return 0;
    }

    private static async Task<int> HandleAnnotateAsync(ClipPressAutomationFacade facade, string[] args)
    {
        if (args.Length < 2)
        {
            throw new ArgumentException(
                "Usage: clippress annotate <arrow|box|text|step|remove|clear|batch> <captureId|latest> [options]");
        }

        string sub = args[0].Trim().ToLowerInvariant();
        string captureId = args[1];
        string[] opts = args.Skip(2).ToArray();
        bool copy = HasFlag(opts, "--copy");

        AnnotationBatchRequest request;

        switch (sub)
        {
            case "arrow":
            {
                var (x1, y1) = ParsePoint(RequireOption(opts, "--from"));
                var (x2, y2) = ParsePoint(RequireOption(opts, "--to"));
                request = new AnnotationBatchRequest
                {
                    Add = new List<WorkflowAnnotationSpec>
                    {
                        new()
                        {
                            Type = "arrow",
                            StartX = x1,
                            StartY = y1,
                            EndX = x2,
                            EndY = y2,
                            Color = GetOptionValue(opts, "--color"),
                            Thickness = GetDoubleOption(opts, "--thickness")
                        }
                    }
                };
                break;
            }

            case "box":
            case "rect":
            case "rectangle":
            {
                var rect = ParsePixelRect(RequireOption(opts, "--rect"));
                request = new AnnotationBatchRequest
                {
                    Add = new List<WorkflowAnnotationSpec>
                    {
                        new()
                        {
                            Type = "box",
                            X = rect.X,
                            Y = rect.Y,
                            Width = rect.Width,
                            Height = rect.Height,
                            Color = GetOptionValue(opts, "--color"),
                            FillColor = GetOptionValue(opts, "--fill"),
                            Thickness = GetDoubleOption(opts, "--thickness")
                        }
                    }
                };
                break;
            }

            case "text":
            {
                var (x, y) = ParsePoint(RequireOption(opts, "--at"));
                string text = RequireOption(opts, "--text");
                request = new AnnotationBatchRequest
                {
                    Add = new List<WorkflowAnnotationSpec>
                    {
                        new()
                        {
                            Type = "text",
                            X = x,
                            Y = y,
                            Text = text,
                            Color = GetOptionValue(opts, "--color"),
                            BackgroundColor = GetOptionValue(opts, "--bg"),
                            FontSize = GetDoubleOption(opts, "--size")
                        }
                    }
                };
                break;
            }

            case "step":
            case "number":
            {
                var (x, y) = ParsePoint(RequireOption(opts, "--at"));
                request = new AnnotationBatchRequest
                {
                    Add = new List<WorkflowAnnotationSpec>
                    {
                        new()
                        {
                            Type = "step",
                            X = x,
                            Y = y,
                            Color = GetOptionValue(opts, "--color"),
                            Radius = GetDoubleOption(opts, "--radius"),
                            Number = GetIntOption(opts, "--number")
                        }
                    }
                };
                break;
            }

            case "remove":
            {
                string idStr = RequireOption(opts, "--annotation");
                if (!Guid.TryParse(idStr, out Guid annId))
                {
                    throw new ArgumentException($"Invalid annotation GUID: '{idStr}'.");
                }

                request = new AnnotationBatchRequest
                {
                    RemoveIds = new List<Guid> { annId },
                    RenumberSteps = !HasFlag(opts, "--no-renumber")
                };
                break;
            }

            case "clear":
            {
                request = new AnnotationBatchRequest { ClearExisting = true };
                break;
            }

            case "batch":
            {
                string? filePath = GetOptionValue(opts, "--file");
                string? inlineJson = GetOptionValue(opts, "--json");

                string json;
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    json = await File.ReadAllTextAsync(filePath);
                }
                else if (!string.IsNullOrWhiteSpace(inlineJson))
                {
                    json = inlineJson;
                }
                else
                {
                    throw new ArgumentException("Usage: clippress annotate batch <id|latest> --file <workflow.json> | --json <payload>");
                }

                request = JsonSerializer.Deserialize<AnnotationBatchRequest>(json, InputJsonOptions)
                    ?? throw new ArgumentException("Could not parse AnnotationBatchRequest JSON.");
                break;
            }

            default:
                throw new ArgumentException($"Unknown annotate subcommand '{sub}'.");
        }

        var result = await facade.AnnotateBatchAsync(captureId, request, copy);
        WriteJson(new
        {
            success = true,
            capture = result.Capture,
            addedIds = result.Summary.AddedIds,
            removedCount = result.Summary.RemovedCount,
            totalAnnotations = result.Summary.TotalAnnotations,
            copiedToClipboard = result.CopiedToClipboard
        });
        return 0;
    }

    private static bool IsHelpFlag(string arg) =>
        arg is "-h" or "--help" or "/?" or "help";

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string? GetOptionValue(string[] args, string optionName)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], optionName, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static string RequireOption(string[] args, string optionName)
    {
        string? value = GetOptionValue(args, optionName);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Missing required option '{optionName}'.");
        }

        return value;
    }

    private static int? GetIntOption(string[] args, string optionName)
    {
        string? raw = GetOptionValue(args, optionName);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
        {
            throw new ArgumentException($"Option '{optionName}' must be an integer (got '{raw}').");
        }

        return val;
    }

    private static double? GetDoubleOption(string[] args, string optionName)
    {
        string? raw = GetOptionValue(args, optionName);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
        {
            throw new ArgumentException($"Option '{optionName}' must be a number (got '{raw}').");
        }

        return val;
    }

    private static (double X, double Y) ParsePoint(string text)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
        {
            throw new ArgumentException($"Expected point 'x,y' (got '{text}').");
        }

        return (x, y);
    }

    private static PixelRect ParsePixelRect(string text)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h))
        {
            throw new ArgumentException($"Expected rectangle 'x,y,width,height' (got '{text}').");
        }

        return new PixelRect(x, y, w, h);
    }

    private static void WriteJson(object payload)
    {
        Console.WriteLine(JsonSerializer.Serialize(payload, OutputJsonOptions));
    }

    private static void WriteError(string message)
    {
        Console.Error.WriteLine(JsonSerializer.Serialize(new { success = false, error = message }, OutputJsonOptions));
    }

    private static void PrintHelp()
    {
        Console.WriteLine(
@"ClipPress.Cli v1.4.0 — Interfaz CLI JSON para Agentes de IA

Comandos:
  status                                  Estado del repositorio, monitores y GUI
  windows [--children]                    Lista ventanas visibles y sus coordenadas (x,y,w,h)
  capture [--screen | --window <texto> | --region x,y,w,h] [--monitor N] [--copy]
                                          Captura pantalla, ventana o región y devuelve JSON con rutas
  import <img1> [img2 ...] [--title ""...""] [--base64 ""...""] [--annotations ""{...}"" | --annotations-file f.json] [--copy] [--show-tray] [--open]
                                          Importa una o varias imágenes externas (PNG/JPG/BMP/GIF/TIFF/WEBP) a la bandeja listas para editar
  list [--limit N]                        Lista capturas guardadas (más recientes primero)
  get <id|latest>                         Devuelve metadatos y annotations.json completo
  annotate arrow <id|latest> --from x1,y1 --to x2,y2 [--color red] [--thickness 4] [--copy]
  annotate box <id|latest> --rect x,y,w,h [--color green] [--thickness 4] [--fill #00000000] [--copy]
  annotate text <id|latest> --at x,y --text ""Paso 1"" [--color white] [--size 20] [--copy]
  annotate step <id|latest> --at x,y [--color red] [--radius 18] [--number N] [--copy]
  annotate remove <id|latest> --annotation <guid> [--no-renumber] [--copy]
  annotate clear <id|latest> [--copy]
  annotate batch <id|latest> (--file workflow.json | --json ""{...}"") [--copy]
  copy <id1|latest> [id2 ...]             Copia individual dual (Word+Drive) o grupal (CF_HDROP)
  open [id|latest]                        Abre la captura en el Editor vivo de ClipPress
  history [--hide]                        Muestra u oculta la ventanita de bandeja en vivo
  refresh                                 Refresca la bandeja viva si está abierta
  interactive                             Inicia el overlay interactivo de captura en la GUI
  delete <id>                             Elimina una captura guardada
  mcp                                     Inicia el servidor MCP nativo (stdio JSON-RPC 2.0)");
    }
}
