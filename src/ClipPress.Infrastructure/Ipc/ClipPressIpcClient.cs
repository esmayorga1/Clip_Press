using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClipPress.Infrastructure.Ipc;

/// <summary>
/// Client used by ClipPress.Cli and the MCP server to send UI control commands
/// to a running ClipPress.App desktop instance.
/// </summary>
public sealed class ClipPressIpcClient
{
    private readonly string _pipeName;

    public ClipPressIpcClient(string pipeName = ClipPressIpcProtocol.DefaultPipeName)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? ClipPressIpcProtocol.DefaultPipeName : pipeName;
    }

    public async Task<bool> IsGuiRunningAsync(int timeoutMs = 400, CancellationToken ct = default)
    {
        var resp = await SendAsync(new IpcRequest(ClipPressIpcProtocol.ActionPing), timeoutMs, ct)
            .ConfigureAwait(false);
        return resp.Success;
    }

    public async Task<IpcResponse> SendAsync(
        IpcRequest request,
        int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            await client.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);

            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, new UTF8Encoding(false), leaveOpen: true);

            string payload = JsonSerializer.Serialize(request, ClipPressIpcProtocol.JsonOptions);
            await writer.WriteLineAsync(payload).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);

            string? line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(line))
            {
                return new IpcResponse(false, "Empty response from ClipPress GUI.");
            }

            return JsonSerializer.Deserialize<IpcResponse>(line, ClipPressIpcProtocol.JsonOptions)
                ?? new IpcResponse(false, "Malformed response from ClipPress GUI.");
        }
        catch (TimeoutException)
        {
            return new IpcResponse(false, "ClipPress GUI no está en ejecución o no respondió a tiempo.");
        }
        catch (IOException ex)
        {
            return new IpcResponse(false, $"No se pudo comunicar con ClipPress GUI: {ex.Message}");
        }
    }
}
