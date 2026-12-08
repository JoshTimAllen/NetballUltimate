#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;

// A browser WebSocket, through Plugins/WebGL/StarWebSocket.jslib. The browser queues events for each socket, and
// Pump() reads them on the main thread. No C# runs inside a browser callback.
public class WebGLWebSocketConnection : StarConnection {
    [DllImport("__Internal")] static extern int StarWS_Open(string url);
    [DllImport("__Internal")] static extern void StarWS_Send(int handle, byte[] data, int length);
    [DllImport("__Internal")] static extern void StarWS_Close(int handle);
    [DllImport("__Internal")] static extern int StarWS_State(int handle);
    [DllImport("__Internal")] static extern int StarWS_PeekLength(int handle);
    [DllImport("__Internal")] static extern int StarWS_Dequeue(int handle, byte[] buffer, int capacity);

    // WebSocket.readyState: 0 connecting, 1 open, 2 closing, 3 closed.
    const int ReadyStateOpen = 1;

    // Event types from the jslib.
    const int EventOpened = 0;
    const int EventMessage = 1;
    const int EventClosed = 2;

    readonly string url;
    readonly int handle;
    byte[] scratch = new byte[8192];

    public WebGLWebSocketConnection(string url) : base(false) {
        this.url = url;
        handle = StarWS_Open(url);
    }

    public override string Address => url;
    public override bool IsOpen => StarWS_State(handle) == ReadyStateOpen;

    public override void Send(ArraySegment<byte> data, StarChannel channel) {
        byte[] bytes = new byte[data.Count];
        Array.Copy(data.Array, data.Offset, bytes, 0, data.Count);
        StarWS_Send(handle, bytes, bytes.Length);
    }

    public override void Disconnect() {
        StarWS_Close(handle);
    }

    // Delivers queued events. Returns true once the socket has closed and that close was delivered.
    public bool Pump(Action<StarConnection> opened, Action<StarConnection> closed, Action<StarConnection, ArraySegment<byte>> data) {
        int length;
        while ((length = StarWS_PeekLength(handle)) >= 0) {
            if (length > scratch.Length) {
                scratch = new byte[length];
            }
            int type = StarWS_Dequeue(handle, scratch, scratch.Length);
            if (type == EventOpened) {
                opened(this);
            }
            else if (type == EventMessage) {
                data(this, new ArraySegment<byte>(scratch, 0, length));
            }
            else if (type == EventClosed) {
                closed(this);
                return true;
            }
        }
        return false;
    }
}
#endif
