using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using Multiball.Core;

namespace Multiball.Web;

/// <summary>
/// Live updates (R-REM-1): every open companion keeps a WebSocket; when something changes (on the cabinet or in any
/// companion) a short notice names what changed ("library", "status", "problems", "devices") and the pages reload
/// that part. Notices of the same kind within 150 ms are sent once.
/// </summary>
public sealed class LiveHub
{
    readonly ConcurrentDictionary<Guid, (WebSocket Socket, SemaphoreSlim Gate, string DeviceId)> _clients = new();
    readonly ConcurrentDictionary<string, bool> _pending = new();
    int _flushQueued;

    public int Count => _clients.Count;

    public void Changed(string what)
    {
        _pending[what] = true;
        if (Interlocked.Exchange(ref _flushQueued, 1) == 0)
            _ = Task.Delay(150).ContinueWith(_ => Flush());
    }

    async Task Flush()
    {
        Interlocked.Exchange(ref _flushQueued, 0);
        var kinds = _pending.Keys.ToList();
        foreach (var k in kinds) _pending.TryRemove(k, out _);
        if (kinds.Count == 0) return;
        var msg = Encoding.UTF8.GetBytes("{\"changed\":[" + string.Join(",", kinds.Select(k => $"\"{k}\"")) + "]}");
        foreach (var (id, c) in _clients) await Send(id, c.Socket, c.Gate, msg);
    }

    /// <summary>Closes the sockets of a removed device.</summary>
    public void Drop(string deviceId)
    {
        foreach (var (id, c) in _clients.Where(c => c.Value.DeviceId == deviceId))
        {
            _clients.TryRemove(id, out _);
            try { c.Socket.Abort(); } catch { }
        }
    }

    public async Task Serve(WebSocket socket, string deviceId, CancellationToken stop)
    {
        var id = Guid.NewGuid();
        var gate = new SemaphoreSlim(1, 1);
        _clients[id] = (socket, gate, deviceId);
        var buffer = new byte[1024];
        try
        {
            await Send(id, socket, gate, Encoding.UTF8.GetBytes("{\"hello\":true}"));
            using var ping = new Timer(_ => _ = Send(id, socket, gate, Encoding.UTF8.GetBytes("{\"ping\":true}")), null, 25000, 25000);
            while (socket.State == WebSocketState.Open && !stop.IsCancellationRequested)
            {
                var r = await socket.ReceiveAsync(buffer, stop);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            _clients.TryRemove(id, out _);
            if (socket.State == WebSocketState.Open)
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { }
        }
    }

    async Task Send(Guid id, WebSocket socket, SemaphoreSlim gate, byte[] msg)
    {
        await gate.WaitAsync();
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.SendAsync(msg, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            _clients.TryRemove(id, out _);
        }
        catch (Exception e) { Log.Warn($"live update failed: {e.Message}"); }
        finally { gate.Release(); }
    }
}
