using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using OnEntrega.Contracts.V1;

namespace OnEntrega.LoadTests;

// SignalR JSON protocol over actual TLS/WebSockets; no TestServer transport or mocked hub.
internal sealed class LiveSocket : IAsyncDisposable
{
    private readonly ClientWebSocket socket = new();
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim sending = new(1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> replies = new();
    private readonly Action<JsonElement>? onEvent;
    private readonly Action<Exception> onError;
    private string pending = "";
    private Task? receiver, heartbeat;
    private int sequence;
    private LiveSocket(Action<JsonElement>? onEvent, Action<Exception> onError) { this.onEvent = onEvent; this.onError = onError; }
    public static async Task<LiveSocket> Open(string path, string token, bool central, Action<JsonElement>? onEvent, Action<Exception> onError)
    {
        var result = new LiveSocket(onEvent, onError);
        try
        {
            result.socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await result.socket.ConnectAsync(new Uri("wss://localhost:7245" + path), timeout.Token);
            await result.Send("{\"protocol\":\"json\",\"version\":1}", timeout.Token);
            if ((await result.Frame(timeout.Token)).TryGetProperty("error", out _)) throw new InvalidOperationException("Handshake SignalR recusado.");
            if (central && (await result.Frame(timeout.Token)).GetProperty("target").GetString() != "Subscribed")
                throw new InvalidOperationException("Assinatura da central não confirmada.");
            result.receiver = result.Receive();
            result.heartbeat = result.Heartbeat();
            return result;
        }
        catch { await result.DisposeAsync(); throw; }
    }
    public async Task<bool> Report(ReportPositionRequest position)
    {
        var id = Interlocked.Increment(ref sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        replies[id] = completion;
        try
        {
            await Send(JsonSerializer.Serialize(new { type = 1, invocationId = id, target = "ReportPosition", arguments = new[] { position } }, Files.Json), stop.Token);
            var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(20));
            if (response.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString());
            return response.GetProperty("result").GetProperty("accepted").GetBoolean();
        }
        finally { replies.TryRemove(id, out _); }
    }
    private async Task Receive()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var frame = await Frame(stop.Token);
                if (!frame.TryGetProperty("type", out var type)) continue;
                switch (type.GetInt32())
                {
                    case 3:
                        if (replies.TryGetValue(frame.GetProperty("invocationId").GetString()!, out var reply)) reply.TrySetResult(frame);
                        break;
                    case 1: onEvent?.Invoke(frame); break;
                    case 7: throw new InvalidOperationException("SignalR encerrou a conexão.");
                }
            }
        }
        catch (Exception error) when (stop.IsCancellationRequested || error is WebSocketException or InvalidOperationException)
        {
            if (!stop.IsCancellationRequested) onError(error);
            foreach (var reply in replies.Values) reply.TrySetException(new IOException("Conexão SignalR encerrada."));
        }
    }
    private async Task Heartbeat()
    {
        try { while (!stop.IsCancellationRequested) { await Task.Delay(10000, stop.Token); await Send("{\"type\":6}", stop.Token); } }
        catch (Exception error) when (stop.IsCancellationRequested || error is WebSocketException or InvalidOperationException)
        { if (!stop.IsCancellationRequested) onError(error); }
    }
    private async Task Send(string json, CancellationToken ct)
    {
        await sending.WaitAsync(ct);
        try { await socket.SendAsync(Encoding.UTF8.GetBytes(json + '\u001e'), WebSocketMessageType.Text, true, ct); }
        finally { sending.Release(); }
    }
    private async Task<JsonElement> Frame(CancellationToken ct)
    {
        var buffer = new byte[8192];
        while (!pending.Contains('\u001e'))
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("WebSocket fechado.");
            pending += Encoding.UTF8.GetString(buffer, 0, result.Count);
            if (pending.Length > 131072) throw new InvalidOperationException("Mensagem SignalR acima do limite do teste.");
        }
        var end = pending.IndexOf('\u001e');
        var frame = JsonSerializer.Deserialize<JsonElement>(pending[..end]);
        pending = pending[(end + 1)..];
        return frame;
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel(); socket.Abort();
        if (receiver is not null) try { await receiver; } catch (OperationCanceledException) { }
        if (heartbeat is not null) try { await heartbeat; } catch (OperationCanceledException) { }
        socket.Dispose(); stop.Dispose(); sending.Dispose();
    }
}
