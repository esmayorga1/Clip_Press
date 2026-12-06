using ClipPress.Infrastructure.Ipc;

namespace ClipPress.Core.Tests;

public sealed class NamedPipeIpcTests
{
    [Fact]
    public async Task IpcServerAndClient_RoundTripPingAndOpenEditorCommands()
    {
        string pipeName = "ClipPress_IPC_Test_" + Guid.NewGuid().ToString("N");
        string? receivedAction = null;
        string? receivedCaptureId = null;

        using var server = new ClipPressIpcServer(req =>
        {
            receivedAction = req.Action;
            receivedCaptureId = req.CaptureId;
            return Task.FromResult(new IpcResponse(true, $"Handled {req.Action}", req.CaptureId));
        }, pipeName);

        server.Start();
        await Task.Delay(80);

        var client = new ClipPressIpcClient(pipeName);

        bool alive = await client.IsGuiRunningAsync(1500);
        Assert.True(alive);

        var openResp = await client.SendAsync(new IpcRequest(ClipPressIpcProtocol.ActionOpenEditor, "cap_123"), 1500);
        Assert.True(openResp.Success);
        Assert.Equal("cap_123", openResp.CaptureId);
        Assert.Equal(ClipPressIpcProtocol.ActionOpenEditor, receivedAction);
        Assert.Equal("cap_123", receivedCaptureId);
    }
}
