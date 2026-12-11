using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClipPress.Cli.Services;
using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Cli.Mcp;

/// <summary>
/// Lightweight, zero-dependency Model Context Protocol (MCP) server over stdio (JSON-RPC 2.0).
/// Compatible with Antigravity, OpenAI Codex, OpenClaw, Claude Code, Cursor, and any MCP client.
/// </summary>
public sealed class ClipPressMcpServer
{
    public const string DefaultProtocolVersion = "2024-11-05";

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions InputJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ClipPressAutomationFacade _facade;

    public ClipPressMcpServer(ClipPressAutomationFacade facade)
    {
        _facade = facade ?? throw new ArgumentNullException(nameof(facade));
    }

    public async Task RunStdioLoopAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line = await input.ReadLineAsync().ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            string? response = await HandleMessageAsync(line, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(response))
            {
                await output.WriteLineAsync(response).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task<string?> HandleMessageAsync(string rawJson, CancellationToken ct = default)
    {
        string sanitized = (rawJson ?? string.Empty).TrimStart('\uFEFF').Trim();
        if (string.IsNullOrEmpty(sanitized))
        {
            return null;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(sanitized);
        }
        catch (JsonException ex)
        {
            return SerializeError(null, -32700, $"Parse error: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            bool hasId = root.TryGetProperty("id", out var idElem) && idElem.ValueKind != JsonValueKind.Null;
            object? idValue = hasId ? ExtractJsonId(idElem) : null;

            if (!root.TryGetProperty("method", out var methodProp) || methodProp.ValueKind != JsonValueKind.String)
            {
                return hasId ? SerializeError(idValue, -32600, "Invalid Request: missing 'method'.") : null;
            }

            string method = methodProp.GetString() ?? string.Empty;
            JsonElement paramsElem = root.TryGetProperty("params", out var p) ? p : default;

            // JSON-RPC notifications (no id) must not receive a response.
            if (!hasId)
            {
                return null;
            }

            try
            {
                object result = method switch
                {
                    "initialize" => HandleInitialize(paramsElem),
                    "ping" => new { },
                    "tools/list" => HandleToolsList(),
                    "tools/call" => await HandleToolsCallAsync(paramsElem, ct).ConfigureAwait(false),
                    "resources/list" => HandleResourcesList(),
                    "resources/read" => await HandleResourcesReadAsync(paramsElem, ct).ConfigureAwait(false),
                    _ => throw new McpMethodNotFoundException($"Method not found: '{method}'.")
                };

                return SerializeResult(idValue, result);
            }
            catch (McpMethodNotFoundException ex)
            {
                return SerializeError(idValue, -32601, ex.Message);
            }
            catch (Exception ex)
            {
                return SerializeError(idValue, -32603, ex.Message);
            }
        }
    }

    private static object HandleInitialize(JsonElement paramsElem)
    {
        string negotiatedVersion = DefaultProtocolVersion;
        if (paramsElem.ValueKind == JsonValueKind.Object
            && paramsElem.TryGetProperty("protocolVersion", out var pv)
            && pv.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(pv.GetString()))
        {
            negotiatedVersion = pv.GetString()!;
        }

        return new
        {
            protocolVersion = negotiatedVersion,
            capabilities = new
            {
                tools = new { listChanged = false },
                resources = new { subscribe = false, listChanged = false }
            },
            serverInfo = new
            {
                name = "clippress",
                version = ClipPressAutomationFacade.AppVersion
            },
            instructions =
                "ClipPress controls Windows screenshots, external image import (PNG/JPG/BMP/GIF/TIFF/WEBP or base64), non-destructive vector annotations (arrows, colored boxes with 6 backgrounds, editable text, sequential step numbers 1..N, non-destructive crop), dual-format clipboard (Word image + Folder/Drive PNG files), and the live ClipPress desktop UI. Typical workflows: A) Screen capture: clippress_list_windows -> clippress_capture -> inspect renderedImagePath -> clippress_annotate_workflow -> clippress_copy_to_clipboard / clippress_control_ui(open_editor). B) External image editing: clippress_import_image (path/paths/base64, optional inline annotations, showTray/openEditor/copyToClipboard) -> inspect renderedImagePath -> clippress_annotate_workflow -> clippress_copy_to_clipboard / clippress_control_ui(open_editor)."
        };
    }

    private static object HandleToolsList()
    {
        var tools = new object[]
        {
            BuildTool(
                "clippress_status",
                "Returns ClipPress version, local captures directory (%LocalAppData%\\ClipPress\\Captures), total capture count, monitor geometry, and whether the live desktop GUI is running.",
                new { type = "object", properties = new { } }),

            BuildTool(
                "clippress_list_windows",
                "Lists visible Windows application windows (and optionally child panels) in Z-order with exact physical pixel bounds (x, y, width, height) so you know where windows are located before capturing.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        includeChildren = new { type = "boolean", description = "Include child UI sub-panels inside windows (default false)." }
                    }
                }),

            BuildTool(
                "clippress_capture",
                "Captures a crisp DPI-aware screenshot (full monitor, specific window by title/process substring, or exact x/y/width/height pixel region), saves it non-destructively, and returns exact file paths.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        mode = new { type = "string", @enum = new[] { "screen", "window", "region" }, description = "Capture target mode (default 'screen')." },
                        windowQuery = new { type = "string", description = "Required when mode='window'. Case-insensitive substring of window title or process name." },
                        x = new { type = "integer", description = "Region X in physical pixels (when mode='region')." },
                        y = new { type = "integer", description = "Region Y in physical pixels (when mode='region')." },
                        width = new { type = "integer", description = "Region width in physical pixels (when mode='region')." },
                        height = new { type = "integer", description = "Region height in physical pixels (when mode='region')." },
                        monitorIndex = new { type = "integer", description = "Zero-based monitor index (when mode='screen')." },
                        copyToClipboard = new { type = "boolean", description = "If true, immediately copies via Dual Clipboard (Bitmap + PNG + CF_HDROP)." }
                    }
                }),

            BuildTool(
                "clippress_import_image",
                "Imports one or more external image files (PNG, JPG, JPEG, BMP, GIF, TIFF, WEBP) or a base64 image directly into ClipPress's non-destructive tray so it can be edited with all ClipPress tools (arrows, boxes, text, steps 1..N, crop). Optionally annotates, copies via Dual Clipboard, shows the tray, or opens the live Editor in a single call.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        path = new { type = "string", description = "Local file path of a single image to import." },
                        paths = new
                        {
                            type = "array",
                            items = new { type = "string" },
                            description = "Optional list of local image file paths to import as a batch."
                        },
                        base64 = new { type = "string", description = "Optional raw base64 or data:image/...;base64,... image payload." },
                        title = new { type = "string", description = "Optional custom display title shown in the ClipPress tray." },
                        copyToClipboard = new { type = "boolean", description = "If true, copies imported image(s) via Dual Clipboard (single) or group CF_HDROP (multiple)." },
                        showTray = new { type = "boolean", description = "If true, shows and refreshes the live ClipPress 3x3 tray highlighting the imported image." },
                        openEditor = new { type = "boolean", description = "If true, immediately opens the imported image in the live ClipPress Editor Studio." },
                        annotations = new
                        {
                            type = "object",
                            description = "Optional non-destructive annotation batch ({ add: [...], crop: {...} }) applied immediately after import."
                        }
                    }
                }),

            BuildTool(
                "clippress_list_captures",
                "Lists saved non-destructive captures ordered newest-first with IDs, dimensions, annotation counts, and file paths.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        limit = new { type = "integer", description = "Maximum number of captures to return (default 20)." }
                    }
                }),

            BuildTool(
                "clippress_get_capture",
                "Returns complete metadata, file paths, and all editable vector annotations (annotations.json) for a capture ID or 'latest'.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        captureId = new { type = "string", description = "Capture ID or 'latest' (default 'latest')." }
                    }
                }),

            BuildTool(
                "clippress_annotate_workflow",
                "Non-destructively adds arrows, colored boxes, editable text callouts, and sequential step numbers (1, 2, 3...) to a capture—or removes specific annotation IDs—preserving original.png untouched and regenerating rendered PNG and thumbnail.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        captureId = new { type = "string", description = "Capture ID or 'latest'." },
                        clearExisting = new { type = "boolean", description = "If true, removes all existing annotations before adding new ones." },
                        removeIds = new
                        {
                            type = "array",
                            items = new { type = "string" },
                            description = "Annotation GUIDs to delete non-destructively."
                        },
                        renumberSteps = new { type = "boolean", description = "Auto-compact step numbers 1..N after deleting a step (default true)." },
                        copyToClipboard = new { type = "boolean", description = "If true, copies the newly rendered image via Dual Clipboard after saving." },
                        resetCrop = new { type = "boolean", description = "If true, removes any active non-destructive crop to restore full original dimensions." },
                        crop = new
                        {
                            type = "object",
                            description = "Optional non-destructive crop region in original image pixels.",
                            properties = new
                            {
                                x = new { type = "integer" },
                                y = new { type = "integer" },
                                width = new { type = "integer" },
                                height = new { type = "integer" }
                            },
                            required = new[] { "x", "y", "width", "height" }
                        },
                        add = new
                        {
                            type = "array",
                            description = "Ordered list of annotations to add (type: 'arrow' | 'box' | 'text' | 'step').",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    type = new { type = "string", @enum = new[] { "arrow", "box", "text", "step" } },
                                    color = new { type = "string", description = "Color name (red, blue, green, yellow, orange, purple, white, black) or #RRGGBB/#AARRGGBB." },
                                    thickness = new { type = "number" },
                                    startX = new { type = "number" },
                                    startY = new { type = "number" },
                                    endX = new { type = "number" },
                                    endY = new { type = "number" },
                                    x = new { type = "number" },
                                    y = new { type = "number" },
                                    width = new { type = "number" },
                                    height = new { type = "number" },
                                    fillColor = new { type = "string" },
                                    text = new { type = "string" },
                                    fontSize = new { type = "number" },
                                    backgroundColor = new { type = "string" },
                                    number = new { type = "integer", description = "Optional explicit step number; omit to auto-increment 1, 2, 3..." },
                                    radius = new { type = "number" }
                                },
                                required = new[] { "type" }
                            }
                        }
                    }
                }),

            BuildTool(
                "clippress_copy_to_clipboard",
                "Copies one capture (Dual Format: Bitmap + PNG for Word/Docs AND CF_HDROP file for Folders/Google Drive) or multiple captures (Group CF_HDROP batch) onto the Windows clipboard.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        captureIds = new
                        {
                            type = "array",
                            items = new { type = "string" },
                            description = "One or more capture IDs (or ['latest'])."
                        }
                    },
                    required = new[] { "captureIds" }
                }),

            BuildTool(
                "clippress_control_ui",
                "Sends a live UI command over local Named Pipe IPC to the running ClipPress desktop app (open_editor, show_history, hide_history, refresh_history, peek_top_dock, start_interactive_capture).",
                new
                {
                    type = "object",
                    properties = new
                    {
                        action = new
                        {
                            type = "string",
                            @enum = new[]
                            {
                                "open_editor",
                                "show_history",
                                "hide_history",
                                "refresh_history",
                                "peek_top_dock",
                                "start_interactive_capture"
                            }
                        },
                        captureId = new { type = "string", description = "Optional capture ID or 'latest' (used by open_editor / show_history)." }
                    },
                    required = new[] { "action" }
                }),

            BuildTool(
                "clippress_delete_capture",
                "Permanently deletes a saved capture directory from local storage.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        captureId = new { type = "string", description = "Capture ID to delete." }
                    },
                    required = new[] { "captureId" }
                })
        };

        return new { tools };
    }

    private async Task<object> HandleToolsCallAsync(JsonElement paramsElem, CancellationToken ct)
    {
        if (paramsElem.ValueKind != JsonValueKind.Object
            || !paramsElem.TryGetProperty("name", out var nameProp)
            || nameProp.ValueKind != JsonValueKind.String)
        {
            return BuildToolError("Missing required 'name' parameter in tools/call.");
        }

        string toolName = nameProp.GetString() ?? string.Empty;
        JsonElement args = paramsElem.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object
            ? a
            : default;

        try
        {
            object payload = toolName switch
            {
                "clippress_status" => await _facade.GetStatusAsync(ct).ConfigureAwait(false),

                "clippress_list_windows" => new
                {
                    windows = _facade.ListVisibleWindows(GetBool(args, "includeChildren") ?? false)
                },

                "clippress_capture" => await ExecuteCaptureToolAsync(args, ct).ConfigureAwait(false),

                "clippress_import_image" => await ExecuteImportImageToolAsync(args, ct).ConfigureAwait(false),

                "clippress_list_captures" => new
                {
                    capturesDirectory = _facade.CapturesDirectory,
                    captures = await _facade.ListCapturesAsync(GetInt(args, "limit") ?? 20, ct).ConfigureAwait(false)
                },

                "clippress_get_capture" => await ExecuteGetCaptureToolAsync(args, ct).ConfigureAwait(false),

                "clippress_annotate_workflow" => await ExecuteAnnotateWorkflowToolAsync(args, ct).ConfigureAwait(false),

                "clippress_copy_to_clipboard" => await ExecuteCopyToolAsync(args, ct).ConfigureAwait(false),

                "clippress_control_ui" => await _facade.ControlUiAsync(
                    GetString(args, "action") ?? throw new ArgumentException("Missing required 'action'."),
                    GetString(args, "captureId"),
                    ct).ConfigureAwait(false),

                "clippress_delete_capture" => new
                {
                    deleted = await _facade.DeleteCaptureAsync(
                        GetString(args, "captureId") ?? throw new ArgumentException("Missing required 'captureId'."),
                        ct).ConfigureAwait(false)
                },

                _ => throw new ArgumentException($"Unknown tool '{toolName}'.")
            };

            string jsonText = JsonSerializer.Serialize(payload, PrettyJsonOptions);
            return new
            {
                content = new object[]
                {
                    new { type = "text", text = jsonText }
                },
                isError = false
            };
        }
        catch (Exception ex)
        {
            return BuildToolError(ex.Message);
        }
    }

    private async Task<object> ExecuteCaptureToolAsync(JsonElement args, CancellationToken ct)
    {
        string mode = GetString(args, "mode") ?? "screen";
        string? windowQuery = GetString(args, "windowQuery");
        int? monitorIndex = GetInt(args, "monitorIndex");
        bool copy = GetBool(args, "copyToClipboard") ?? false;

        PixelRect? region = null;
        if (string.Equals(mode, "region", StringComparison.OrdinalIgnoreCase))
        {
            int x = GetInt(args, "x") ?? throw new ArgumentException("Region capture requires 'x'.");
            int y = GetInt(args, "y") ?? throw new ArgumentException("Region capture requires 'y'.");
            int w = GetInt(args, "width") ?? throw new ArgumentException("Region capture requires 'width'.");
            int h = GetInt(args, "height") ?? throw new ArgumentException("Region capture requires 'height'.");
            region = new PixelRect(x, y, w, h);
        }

        var item = await _facade.CaptureAsync(
            new CaptureRequestOptions(mode, windowQuery, region, monitorIndex, copy),
            ct).ConfigureAwait(false);

        return new
        {
            success = true,
            copiedToClipboard = copy,
            capture = item
        };
    }

    private async Task<object> ExecuteImportImageToolAsync(JsonElement args, CancellationToken ct)
    {
        var paths = new List<string>();
        string? singlePath = GetString(args, "path");
        if (!string.IsNullOrWhiteSpace(singlePath))
        {
            paths.Add(singlePath);
        }

        if (args.ValueKind == JsonValueKind.Object
            && args.TryGetProperty("paths", out var pathsElem)
            && pathsElem.ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in pathsElem.EnumerateArray())
            {
                if (elem.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(elem.GetString()))
                {
                    paths.Add(elem.GetString()!);
                }
            }
        }

        string? base64 = GetString(args, "base64");
        string? title = GetString(args, "title");
        bool copy = GetBool(args, "copyToClipboard") ?? false;
        bool showTray = GetBool(args, "showTray") ?? false;
        bool openEditor = GetBool(args, "openEditor") ?? false;

        AnnotationBatchRequest? annotations = null;
        if (args.ValueKind == JsonValueKind.Object
            && args.TryGetProperty("annotations", out var annElem)
            && annElem.ValueKind == JsonValueKind.Object)
        {
            annotations = JsonSerializer.Deserialize<AnnotationBatchRequest>(annElem.GetRawText(), InputJsonOptions);
        }

        var result = await _facade.ImportImagesAsync(
            new ImportImageRequestOptions(
                Paths: paths,
                Base64Image: base64,
                Title: title,
                Annotations: annotations,
                CopyToClipboard: copy,
                ShowTray: showTray,
                OpenEditor: openEditor),
            ct).ConfigureAwait(false);

        return new
        {
            success = true,
            count = result.Captures.Count,
            copiedToClipboard = result.CopiedToClipboard,
            guiNotified = result.GuiNotified,
            capture = result.Captures.Count == 1 ? result.Captures[0] : null,
            captures = result.Captures
        };
    }

    private async Task<object> ExecuteGetCaptureToolAsync(JsonElement args, CancellationToken ct)
    {
        string id = GetString(args, "captureId") ?? "latest";
        var detail = await _facade.GetCaptureAsync(id, ct).ConfigureAwait(false);
        string annJson = AnnotationDocumentSerializer.Serialize(detail.Annotations);
        using var annDoc = JsonDocument.Parse(annJson);
        return new
        {
            capture = detail.Capture,
            annotations = annDoc.RootElement.Clone()
        };
    }

    private async Task<object> ExecuteAnnotateWorkflowToolAsync(JsonElement args, CancellationToken ct)
    {
        string id = GetString(args, "captureId") ?? "latest";
        bool copy = GetBool(args, "copyToClipboard") ?? false;

        var request = args.ValueKind == JsonValueKind.Object
            ? (JsonSerializer.Deserialize<AnnotationBatchRequest>(args.GetRawText(), InputJsonOptions) ?? new AnnotationBatchRequest())
            : new AnnotationBatchRequest();

        var result = await _facade.AnnotateBatchAsync(id, request, copy, ct).ConfigureAwait(false);
        return new
        {
            success = true,
            capture = result.Capture,
            addedIds = result.Summary.AddedIds,
            removedCount = result.Summary.RemovedCount,
            totalAnnotations = result.Summary.TotalAnnotations,
            copiedToClipboard = result.CopiedToClipboard
        };
    }

    private async Task<object> ExecuteCopyToolAsync(JsonElement args, CancellationToken ct)
    {
        var ids = new List<string>();
        if (args.ValueKind == JsonValueKind.Object
            && args.TryGetProperty("captureIds", out var arr)
            && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in arr.EnumerateArray())
            {
                if (elem.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(elem.GetString()))
                {
                    ids.Add(elem.GetString()!);
                }
            }
        }

        if (ids.Count == 0)
        {
            ids.Add("latest");
        }

        var copied = await _facade.CopyCapturesAsync(ids, ct).ConfigureAwait(false);
        return new
        {
            success = true,
            mode = copied.Count == 1 ? "dual-single" : "group-filedrop",
            count = copied.Count,
            captureIds = copied.Select(c => c.Id).ToArray(),
            files = copied.Select(c => c.RenderedImagePath).ToArray()
        };
    }

    private static object HandleResourcesList()
    {
        return new
        {
            resources = new object[]
            {
                new
                {
                    uri = "clippress://status",
                    name = "ClipPress Status",
                    description = "Current repository location, capture count, monitor layout, and GUI connection state.",
                    mimeType = "application/json"
                },
                new
                {
                    uri = "clippress://captures",
                    name = "ClipPress Captures Catalog",
                    description = "Recent non-destructive captures with exact file paths (original.png, rendered PNG, annotations.json).",
                    mimeType = "application/json"
                },
                new
                {
                    uri = "clippress://guide/workflow",
                    name = "ClipPress AI Agent Workflow Guide",
                    description = "Best-practice workflow for capturing windows, annotating step-by-step guides (1..N, arrows, boxes, text), opening the editor live, and dual clipboard export.",
                    mimeType = "text/markdown"
                }
            }
        };
    }

    private async Task<object> HandleResourcesReadAsync(JsonElement paramsElem, CancellationToken ct)
    {
        string uri = GetString(paramsElem, "uri") ?? string.Empty;
        string mimeType;
        string text;

        switch (uri)
        {
            case "clippress://status":
                mimeType = "application/json";
                text = JsonSerializer.Serialize(await _facade.GetStatusAsync(ct).ConfigureAwait(false), PrettyJsonOptions);
                break;

            case "clippress://captures":
                mimeType = "application/json";
                text = JsonSerializer.Serialize(await _facade.ListCapturesAsync(30, ct).ConfigureAwait(false), PrettyJsonOptions);
                break;

            case "clippress://guide/workflow":
                mimeType = "text/markdown";
                text = BuildWorkflowGuideMarkdown();
                break;

            default:
                throw new ArgumentException($"Unknown resource URI: '{uri}'.");
        }

        return new
        {
            contents = new object[]
            {
                new { uri, mimeType, text }
            }
        };
    }

    private string BuildWorkflowGuideMarkdown() =>
$@"# ClipPress AI Workflow Guide

- **Captures directory**: `{_facade.CapturesDirectory}`
- **Non-destructive files per capture**: `original.png` (never modified), `annotations.json` (editable vector layers), `ClipPress_<timestamp>.png` (rendered export for Word/Folders/Drive), `thumb.png`.

## Recommended Step-by-Step Workflows

### A. Capture Live Screen / Window
1. Call `clippress_list_windows` to find exact window titles, process names, and bounds.
2. Call `clippress_capture` (`mode: ""window""`, `windowQuery: ""Chrome""`, or `mode: ""screen""` / `""region""`).
3. Inspect the returned `renderedImagePath` (or `originalImagePath`) to locate exact pixel coordinates (`0..width`, `0..height`) of UI elements.
4. Call `clippress_annotate_workflow` with `add: [...]` combining `box`, `arrow`, `text`, `step` (`1, 2, 3...`), and optional `crop` in one atomic call.
5. Call `clippress_copy_to_clipboard` (`captureIds: [""<id>""]` for Word+Drive dual paste, or multiple IDs for Drive/Folder group paste).
6. Optionally call `clippress_control_ui` with `action: ""open_editor""` or `""show_history""` so the user sees the annotated result live and can tweak or delete any element later.

### B. Import & Edit Any External Image (Local File or Base64)
1. Call `clippress_import_image` with `path` (or `paths` / `base64`), optional `title`, and optional `showTray: true` or `openEditor: true`.
   - You can also pass `annotations: {{ add: [...], crop: {{...}} }}` directly inside `clippress_import_image` to import and annotate in ONE atomic call!
2. Or inspect the returned `renderedImagePath` (`width`, `height`), then call `clippress_annotate_workflow` and `clippress_copy_to_clipboard` / `clippress_control_ui(open_editor)`.
3. The user's original source file is never modified; ClipPress stores an untouched `original.png` copy with full non-destructive vector layers.";

    private static object BuildTool(string name, string description, object inputSchema) => new
    {
        name,
        description,
        inputSchema
    };

    private static object BuildToolError(string message) => new
    {
        content = new object[]
        {
            new { type = "text", text = JsonSerializer.Serialize(new { success = false, error = message }, PrettyJsonOptions) }
        },
        isError = true
    };

    private static string SerializeResult(object? id, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }, WireJsonOptions);

    private static string SerializeError(object? id, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } }, WireJsonOptions);

    private static object? ExtractJsonId(JsonElement idElem) => idElem.ValueKind switch
    {
        JsonValueKind.Number when idElem.TryGetInt64(out long l) => l,
        JsonValueKind.Number => idElem.GetDouble(),
        JsonValueKind.String => idElem.GetString(),
        _ => idElem.GetRawText()
    };

    private static string? GetString(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static bool? GetBool(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var prop)
            && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
        {
            return prop.GetBoolean();
        }

        return null;
    }

    private static int? GetInt(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int val))
        {
            return val;
        }

        return null;
    }

    private sealed class McpMethodNotFoundException : Exception
    {
        public McpMethodNotFoundException(string message) : base(message) { }
    }
}
