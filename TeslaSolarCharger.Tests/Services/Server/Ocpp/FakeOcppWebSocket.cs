using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// A charge point connection that stays open until either side closes it. Tests hand it the frames the charge point
/// sends and read what the server sent back.
/// </summary>
internal sealed class FakeOcppWebSocket : WebSocket
{
    /// <summary>A null entry is the charge point closing the connection.</summary>
    private readonly Channel<string?> _incoming = Channel.CreateUnbounded<string?>();
    private readonly List<string> _sent = new();
    private WebSocketState _state = WebSocketState.Open;

    public bool WasClosedByServer { get; private set; }

    /// <summary>
    /// The close handshake never completes, so frames the charge point sent meanwhile still arrive on this connection.
    /// </summary>
    public bool IgnoresCloseByServer { get; init; }

    public override WebSocketCloseStatus? CloseStatus => null;
    public override string? CloseStatusDescription => null;
    public override WebSocketState State => _state;
    public override string? SubProtocol => null;

    public IReadOnlyList<string> SentFrames
    {
        get
        {
            lock (_sent)
            {
                return _sent.ToList();
            }
        }
    }

    /// <summary>A frame the charge point sends to the server.</summary>
    public void Receive(string frame) => _incoming.Writer.TryWrite(frame);

    /// <summary>The charge point closes the connection.</summary>
    public void CloseByChargePoint() => _incoming.Writer.TryWrite(null);

    /// <summary>Waits for the first frame the server sent that matches.</summary>
    public async Task<string> WaitForSentFrame(Func<string, bool> predicate, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            var frame = SentFrames.FirstOrDefault(predicate);
            if (frame != null)
            {
                return frame;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException($"No matching frame was sent within {timeout}. Sent: {string.Join(" | ", SentFrames)}");
    }

    public override void Abort() => Close();

    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
    {
        WasClosedByServer = true;
        if (!IgnoresCloseByServer)
        {
            Close();
        }
        return Task.CompletedTask;
    }

    public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        => CloseAsync(closeStatus, statusDescription, cancellationToken);

    public override void Dispose()
    {
    }

    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
    {
        var frame = await _incoming.Reader.ReadAsync(cancellationToken);
        if (frame == null)
        {
            _state = WebSocketState.Closed;
            return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true);
        }
        var bytes = Encoding.UTF8.GetBytes(frame);
        if (bytes.Length > buffer.Count)
        {
            throw new NotSupportedException("The fake delivers every frame in one read; keep test frames below the receive buffer size.");
        }
        bytes.CopyTo(buffer.Array!, buffer.Offset);
        return new WebSocketReceiveResult(bytes.Length, WebSocketMessageType.Text, true);
    }

    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        lock (_sent)
        {
            _sent.Add(Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count));
        }
        return Task.CompletedTask;
    }

    private void Close()
    {
        _state = WebSocketState.Closed;
        _incoming.Writer.TryWrite(null);
    }
}
