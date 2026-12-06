using System.Text.Json;

namespace ClipPress.Infrastructure.Ipc;

public static class ClipPressIpcProtocol
{
    public const string DefaultPipeName = "ClipPress_IPC_v1";

    public const string ActionPing = "ping";
    public const string ActionOpenEditor = "open_editor";
    public const string ActionShowHistory = "show_history";
    public const string ActionHideHistory = "hide_history";
    public const string ActionRefreshHistory = "refresh_history";
    public const string ActionStartInteractiveCapture = "start_interactive_capture";
    public const string ActionPeekTopDock = "peek_top_dock";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };
}

public sealed record IpcRequest(string Action, string? CaptureId = null);

public sealed record IpcResponse(bool Success, string Message, string? CaptureId = null);
