using System;

// Moves bytes between devices and nothing else. It opens and closes connections and reports what arrives.
// Sign-in, players and sync all live in StarNet, so a new transport only has to implement this class.
// Raise the events on the main thread (from Poll) so StarNet never runs on a background thread.
[Serializable]
public abstract class StarTransport {
    // A connection is open. Server side: a player connected to us. Client side: we reached the server.
    public event Action<StarConnection> ConnectionOpened;
    public event Action<StarConnection> ConnectionClosed;
    public event Action<StarConnection, ArraySegment<byte>> DataReceived;

    public abstract bool IsListening { get; }

    public abstract void StartServer(ushort port);
    public abstract void StopServer();

    // Starts a connection to a server. It returns at once. ConnectionOpened fires later, if it connects.
    public abstract StarConnection Connect(string address, ushort port);

    // Called once per frame by StarNet, on the main thread.
    public abstract void Poll();
    public abstract void Shutdown();

    protected void RaiseOpened(StarConnection connection) {
        ConnectionOpened?.Invoke(connection);
    }

    protected void RaiseClosed(StarConnection connection) {
        ConnectionClosed?.Invoke(connection);
    }

    protected void RaiseData(StarConnection connection, ArraySegment<byte> data) {
        DataReceived?.Invoke(connection, data);
    }
}
