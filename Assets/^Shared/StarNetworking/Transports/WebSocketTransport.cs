using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
#if !UNITY_WEBGL || UNITY_EDITOR
using System.Net;
using System.Net.WebSockets;
#endif

// WebSocket transport. Browsers, phones and PCs can all use it, so it is what makes phone vs browser play work.
// Native builds use System.Net sockets and can host a server. WebGL builds use the browser's WebSocket through
// Plugins/WebGL/StarWebSocket.jslib, so a browser can only be a client.
[Serializable]
public class WebSocketTransport : StarTransport {
    [Tooltip("ws for plain sockets. wss when the server uses TLS. Browsers on an https page must use wss.")]
    public string scheme = "ws";

    readonly ConcurrentQueue<Action> pending = new ConcurrentQueue<Action>();

#if UNITY_WEBGL && !UNITY_EDITOR
    readonly List<WebGLWebSocketConnection> browserSockets = new List<WebGLWebSocketConnection>();
#else
    [NonSerialized] HttpListener listener;
#endif

    public override bool IsListening {
        get {
#if UNITY_WEBGL && !UNITY_EDITOR
            return false;
#else
            return listener != null && listener.IsListening;
#endif
        }
    }

    public override void StartServer(ushort port) {
#if UNITY_WEBGL && !UNITY_EDITOR
        Debug.LogError("StarNet: a browser build can't host a WebSocket server.");
#else
        try {
            listener = new HttpListener();
            listener.Prefixes.Add("http://+:" + port + "/");
            listener.Start();
        }
        catch (Exception e) {
            listener = null;
            Debug.LogError("StarNet: WebSocket server couldn't start on port " + port + ": " + e.Message
                + ". On Windows, run as administrator or reserve the URL with netsh http add urlacl.");
            return;
        }
        _ = AcceptLoopAsync(listener);
#endif
    }

    public override void StopServer() {
#if !UNITY_WEBGL || UNITY_EDITOR
        if (listener == null) {
            return;
        }
        try {
            listener.Close();
        }
        catch (Exception) { }
        listener = null;
#endif
    }

    public override StarConnection Connect(string serverAddress, ushort serverPort) {
        string url = scheme + "://" + serverAddress + ":" + serverPort + "/";
#if UNITY_WEBGL && !UNITY_EDITOR
        var browserSocket = new WebGLWebSocketConnection(url);
        browserSockets.Add(browserSocket);
        return browserSocket;
#else
        var client = new ClientWebSocket();
        var connection = new WebSocketConnection(client, false, serverAddress);
        _ = OpenClientAsync(client, connection, new Uri(url));
        return connection;
#endif
    }

    public override void Poll() {
        while (pending.TryDequeue(out Action action)) {
            action();
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        for (int i = browserSockets.Count - 1; i >= 0; i--) {
            if (browserSockets[i].Pump(RaiseOpened, RaiseClosed, RaiseData)) {
                browserSockets.RemoveAt(i);
            }
        }
#endif
    }

    public override void Shutdown() {
        StopServer();
#if UNITY_WEBGL && !UNITY_EDITOR
        foreach (WebGLWebSocketConnection socket in browserSockets) {
            socket.Disconnect();
        }
#endif
    }

#if !UNITY_WEBGL || UNITY_EDITOR
    // Background tasks queue their events here. Poll() raises them on the main thread.
    void Post(Action action) {
        pending.Enqueue(action);
    }

    async Task AcceptLoopAsync(HttpListener server) {
        while (server.IsListening) {
            HttpListenerContext context;
            try {
                context = await server.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) {
                // The listener was closed.
                break;
            }
            if (!context.Request.IsWebSocketRequest) {
                context.Response.StatusCode = 400;
                context.Response.Close();
                continue;
            }
            _ = AcceptSocketAsync(context);
        }
    }

    async Task AcceptSocketAsync(HttpListenerContext context) {
        WebSocket socket;
        try {
            HttpListenerWebSocketContext socketContext = await context.AcceptWebSocketAsync(null).ConfigureAwait(false);
            socket = socketContext.WebSocket;
        }
        catch (Exception e) {
            Debug.LogWarning("StarNet: WebSocket handshake failed: " + e.Message);
            return;
        }
        string remote = context.Request.RemoteEndPoint != null ? context.Request.RemoteEndPoint.Address.ToString() : "";
        var connection = new WebSocketConnection(socket, true, remote);
        Post(() => RaiseOpened(connection));
        await ReceiveLoopAsync(connection).ConfigureAwait(false);
    }

    async Task OpenClientAsync(ClientWebSocket client, WebSocketConnection connection, Uri uri) {
        try {
            await client.ConnectAsync(uri, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) {
            Debug.LogWarning("StarNet: couldn't reach " + uri + ": " + e.Message);
            Post(() => RaiseClosed(connection));
            return;
        }
        Post(() => RaiseOpened(connection));
        await ReceiveLoopAsync(connection).ConfigureAwait(false);
    }

    async Task ReceiveLoopAsync(WebSocketConnection connection) {
        WebSocket socket = connection.Socket;
        var buffer = new byte[8192];
        using (var message = new MemoryStream()) {
            try {
                while (socket.State == WebSocketState.Open) {
                    WebSocketReceiveResult result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) {
                        break;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (message.Length > StarMessages.MaxMessageBytes) {
                        break;
                    }
                    if (result.EndOfMessage) {
                        byte[] data = message.ToArray();
                        message.SetLength(0);
                        Post(() => RaiseData(connection, new ArraySegment<byte>(data)));
                    }
                }
            }
            catch (Exception) {
                // The socket dropped. Fall through and close it.
            }
        }
        try {
            if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived) {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception) { }
        Post(() => RaiseClosed(connection));
    }
#endif
}
