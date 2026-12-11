using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using ClipPress.Cli.Mcp;
using ClipPress.Cli.Services;
using ClipPress.Infrastructure.Ipc;
using ClipPress.Infrastructure.Rendering;
using ClipPress.Infrastructure.Storage;

namespace ClipPress.Core.Tests;

public sealed class McpServerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FileCaptureRepository _repo;
    private readonly ClipPressMcpServer _server;

    public McpServerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClipPress_McpTests_" + Guid.NewGuid().ToString("N"));
        _repo = new FileCaptureRepository(_tempRoot);
        var facade = new ClipPressAutomationFacade(
            repository: _repo,
            renderer: new GdiAnnotationRenderer(),
            ipcClient: new ClipPressIpcClient("ClipPress_McpTest_Unused_" + Guid.NewGuid().ToString("N")));
        _server = new ClipPressMcpServer(facade);
    }

    [Fact]
    public async Task InitializeAndNotification_FollowMcpJsonRpcSpec()
    {
        // Include a leading UTF-8 BOM to guarantee Windows PowerShell / MCP host compatibility
        string? initResp = await _server.HandleMessageAsync(
            "\uFEFF{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\"}}");

        Assert.NotNull(initResp);
        using var doc = JsonDocument.Parse(initResp!);
        var root = doc.RootElement;
        Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, root.GetProperty("id").GetInt32());
        Assert.Equal("clippress", root.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal("1.4.0", root.GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());

        // Notifications (no id) must produce null (no output written)
        string? notifResp = await _server.HandleMessageAsync(
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        Assert.Null(notifResp);
    }

    [Fact]
    public async Task ToolsList_ExposesAllTenClipPressTools()
    {
        string? raw = await _server.HandleMessageAsync(
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{}}");

        Assert.NotNull(raw);
        using var doc = JsonDocument.Parse(raw!);
        var tools = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray()
            .Select(t => t.GetProperty("name").GetString())
            .ToHashSet();

        Assert.Contains("clippress_status", tools);
        Assert.Contains("clippress_list_windows", tools);
        Assert.Contains("clippress_capture", tools);
        Assert.Contains("clippress_import_image", tools);
        Assert.Contains("clippress_list_captures", tools);
        Assert.Contains("clippress_get_capture", tools);
        Assert.Contains("clippress_annotate_workflow", tools);
        Assert.Contains("clippress_copy_to_clipboard", tools);
        Assert.Contains("clippress_control_ui", tools);
        Assert.Contains("clippress_delete_capture", tools);
        Assert.Equal(10, tools.Count);
    }

    [Fact]
    public async Task ToolsCall_ImportImageWithBase64AndInlineAnnotations_CreatesEditableCapture()
    {
        byte[] samplePng = CreateWhitePng(360, 220);
        string dataUri = "data:image/png;base64," + Convert.ToBase64String(samplePng);

        string callJson = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = "req-import",
            method = "tools/call",
            @params = new
            {
                name = "clippress_import_image",
                arguments = new
                {
                    base64 = dataUri,
                    title = "Diagrama desde MCP",
                    annotations = new
                    {
                        add = new object[]
                        {
                            new { type = "box", x = 20, y = 25, width = 140, height = 55, color = "blue" },
                            new { type = "step", x = 10, y = 40, color = "red" }
                        }
                    }
                }
            }
        });

        string? raw = await _server.HandleMessageAsync(callJson);
        Assert.NotNull(raw);

        using var respDoc = JsonDocument.Parse(raw!);
        var result = respDoc.RootElement.GetProperty("result");
        Assert.False(result.GetProperty("isError").GetBoolean());

        string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using var payload = JsonDocument.Parse(payloadText);
        Assert.True(payload.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(1, payload.RootElement.GetProperty("count").GetInt32());

        var cap = payload.RootElement.GetProperty("capture");
        Assert.Equal("Diagrama desde MCP", cap.GetProperty("sourceWindowTitle").GetString());
        Assert.Equal(2, cap.GetProperty("annotationCount").GetInt32());
        Assert.Equal(360, cap.GetProperty("width").GetInt32());
        Assert.Equal(220, cap.GetProperty("height").GetInt32());
    }

    [Fact]
    public async Task ToolsCall_AnnotateWorkflowAndGetCapture_PersistsNonDestructively()
    {
        byte[] samplePng = CreateWhitePng(320, 200);
        var capture = await _repo.CreateCaptureAsync(samplePng, 320, 200, "MCP Demo Window");

        string callJson = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = "req-annotate",
            method = "tools/call",
            @params = new
            {
                name = "clippress_annotate_workflow",
                arguments = new
                {
                    captureId = capture.Id,
                    add = new object[]
                    {
                        new { type = "box", x = 15, y = 20, width = 120, height = 50, color = "red" },
                        new { type = "step", x = 150, y = 45, color = "green" },
                        new { type = "text", x = 15, y = 90, text = "Paso 1 desde MCP", color = "white" }
                    }
                }
            }
        });

        string? rawResp = await _server.HandleMessageAsync(callJson);
        Assert.NotNull(rawResp);

        using var doc = JsonDocument.Parse(rawResp!);
        var result = doc.RootElement.GetProperty("result");
        Assert.False(result.GetProperty("isError").GetBoolean());
        Assert.Equal("req-annotate", doc.RootElement.GetProperty("id").GetString());

        string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using var payloadDoc = JsonDocument.Parse(payloadText);
        Assert.Equal(3, payloadDoc.RootElement.GetProperty("totalAnnotations").GetInt32());

        // Verify original.png was untouched and annotations.json contains 3 items
        Assert.Equal(samplePng, await File.ReadAllBytesAsync(capture.OriginalImagePath));
        var loadedDoc = await _repo.LoadAnnotationsAsync(capture.Id);
        Assert.Equal(3, loadedDoc.Items.Count);
    }

    [Fact]
    public async Task ResourcesListAndRead_ReturnsWorkflowGuideAndStatus()
    {
        string? listResp = await _server.HandleMessageAsync(
            "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"resources/list\"}");
        Assert.NotNull(listResp);
        Assert.Contains("clippress://guide/workflow", listResp);

        string? guideResp = await _server.HandleMessageAsync(
            "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"resources/read\",\"params\":{\"uri\":\"clippress://guide/workflow\"}}");
        Assert.NotNull(guideResp);
        Assert.Contains("clippress_annotate_workflow", guideResp);
    }

    [Fact]
    public async Task ToolsCall_UnknownTool_ReturnsMcpToolError()
    {
        string? resp = await _server.HandleMessageAsync(
            "{\"jsonrpc\":\"2.0\",\"id\":99,\"method\":\"tools/call\",\"params\":{\"name\":\"nonexistent_tool\",\"arguments\":{}}}");

        Assert.NotNull(resp);
        using var doc = JsonDocument.Parse(resp!);
        Assert.True(doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
    }

    private static byte[] CreateWhitePng(int width, int height)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.White);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
