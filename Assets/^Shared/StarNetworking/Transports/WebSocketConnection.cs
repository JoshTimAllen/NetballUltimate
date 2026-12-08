#if !UNITY_WEBGL || UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

// Wraps a System.Net.WebSockets socket: either a socket the server accepted, or a ClientWebSocket.
// A WebSocket allows one send at a time, so sends go through a queue that one task drains.
public class WebSocketConnection : StarConnection {
    readonly string address;
    readonly ConcurrentQueue<byte[]> outbox = new ConcurrentQueue<byte[]>();
    int sending;

    public WebSocketConnection(WebSocket socket, bool isServerSide, string address) : base(isServerSide) {
        Socket = socket;
        this.address = address;
    }

    public WebSocket Socket { get; }

    public override string Address => address;
    public override bool IsOpen => Socket.State == WebSocketState.Open;

    public override void Send(ArraySegment<byte> data, StarChannel channel) {
        byte[] copy = new byte[data.Count];
        Array.Copy(data.Array, data.Offset, copy, 0, data.Count);
        outbox.Enqueue(copy);
        if (Interlocked.CompareExchange(ref sending, 1, 0) == 0) {
            _ = SendQueuedAsync();
        }
    }

    public override void Disconnect() {
        if (Socket.State == WebSocketState.Open || Socket.State == WebSocketState.CloseReceived) {
            _ = Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Disconnected", CancellationToken.None);
        }
    }

    async Task SendQueuedAsync() {
        bool failed = false;
        while (outbox.TryDequeue(out byte[] message)) {
            try {
                await Socket.SendAsync(new ArraySegment<byte>(message), WebSocketMessageType.Binary, true, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception) {
                // The socket is closing. The receive loop reports the close.
                failed = true;
                break;
            }
        }
        if (failed) {
            while (outbox.TryDequeue(out _)) { }
        }
        Interlocked.Exchange(ref sending, 0);
        // A send may have been queued after the loop ended but before the flag cleared.
        if (!outbox.IsEmpty && Interlocked.CompareExchange(ref sending, 1, 0) == 0) {
            _ = SendQueuedAsync();
        }
    }
}
#endif
