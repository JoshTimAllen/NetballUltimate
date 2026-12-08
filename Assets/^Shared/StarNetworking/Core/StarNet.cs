using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The networking manager. Put one on a persistent object. It runs the transport, signs players in and keeps the
// player list. The server owns the transform state and sends snapshots. Clients predict between them
// (see StarNetworkTransform). The server can hand a transform to a player it trusts (SetOwner): that player's device then
// moves it and sends where it is.
public class StarNet : MonoBehaviour {
    public static StarNet Instance { get; private set; }

#if UNITY_WEBGL
    [SerializeReference] StarTransport transport = new WebSocketTransport();
#else
    [SerializeReference] StarTransport transport = new LiteNetLibTransport();
#endif

    // Client: how this device signs in when Connect is called.
    [SerializeReference] StarAuthenticator clientAuthenticator = new DeviceAuthenticator();

    // Server: the sign-in methods this server accepts. Any other method is refused.
    [SerializeReference] List<StarAuthenticator> allowedAuthenticators = new List<StarAuthenticator> { new DeviceAuthenticator() };

    [SerializeField] string address = "127.0.0.1";
    [SerializeField] ushort port = 7777;

    [Tooltip("Master switch for position prediction. A StarNetworkTransform also needs its own prediction ticked.")]
    public bool prediction = true;

    [Tooltip("Seconds between the server's transform snapshots.")]
    [SerializeField] float snapshotInterval = 0.05f;

    [Tooltip("Seconds between a player's updates for the transforms it owns.")]
    [SerializeField] float ownedSendInterval = 1f / 30f;

    [SerializeField] bool keepAcrossScenes = false;

    public bool IsServer { get; private set; }
    public bool IsClient => clientConnection != null;
    public bool IsConnected { get; private set; }
    public int LocalPlayerId { get; private set; } = -1;
    public string LocalPlayerName { get; private set; } = "";
    public IReadOnlyDictionary<int, string> Players => playerNames;

    public float SnapshotInterval {
        get => snapshotInterval;
        set => snapshotInterval = Mathf.Max(0.02f, value);
    }

    // Client: round trip time to the server in milliseconds, or -1 when unknown
    public int RoundTripMs => clientConnection != null ? clientConnection.RoundTripMs : -1;

    // Server and clients. Also fires for the local player once the server accepts them.
    public event Action<int, string> PlayerConnected;
    public event Action<int> PlayerDisconnected;

    // Client only.
    public event Action LocalConnected;
    public event Action<string> LocalDisconnected;

    // Server: write the game's own state into each snapshot, after the transforms. Clients read it in the same order from
    // SnapshotPayloadReceived, so the positions and the game state on a client always come from the same moment.
    public event Action<BinaryWriter> SnapshotWriting;
    public event Action<BinaryReader> SnapshotPayloadReceived;

    // Server and clients: a transform's owner changed (netId, player id or -1 for the server)
    public event Action<ushort, int> OwnerChanged;

    readonly List<StarConnection> serverConnections = new List<StarConnection>();
    readonly Dictionary<int, string> playerNames = new Dictionary<int, string>();
    readonly Dictionary<byte, Action<StarConnection, BinaryReader>> handlers = new Dictionary<byte, Action<StarConnection, BinaryReader>>();
    readonly List<StarNetworkTransform> ownedScratch = new List<StarNetworkTransform>();

    StarConnection clientConnection;
    bool signingIn;
    byte pendingMethod;
    string pendingToken = "";
    string rejectReason = "";
    int nextConnectionId = 1;
    float nextSnapshotTime;
    float lastSnapshotTime;
    uint snapshotTick;
    uint lastSnapshotTick;
    float nextOwnedSendTime;
    float lastOwnedSendTime;

    void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (keepAcrossScenes && transform.parent == null) {
            DontDestroyOnLoad(gameObject);
        }
        if (transport == null) {
            Debug.LogError("StarNet needs a transport.", this);
            enabled = false;
            return;
        }
        transport.ConnectionOpened += OnConnectionOpened;
        transport.ConnectionClosed += OnConnectionClosed;
        transport.DataReceived += OnDataReceived;
    }

    void Update() {
        transport.Poll();
        float now = Time.realtimeSinceStartup;
        if (IsServer && now >= nextSnapshotTime) {
            SendSnapshot();
        }
        if (IsConnected && now >= nextOwnedSendTime) {
            SendOwnedTransforms();
        }
    }

    void OnDestroy() {
        if (Instance == this) {
            Instance = null;
        }
        if (transport != null) {
            transport.Shutdown();
        }
    }

    public void StartServer(ushort serverPort) {
        port = serverPort;
        StartServer();
    }

    public void StartServer() {
        if (IsServer || IsClient) {
            Debug.LogWarning("StarNet: already running.", this);
            return;
        }
        transport.StartServer(port);
        IsServer = transport.IsListening;
        lastSnapshotTime = Time.realtimeSinceStartup;
        nextSnapshotTime = lastSnapshotTime;
        if (IsServer) {
            Debug.Log("StarNet: server listening on port " + port, this);
        }
    }

    public void StopServer() {
        if (!IsServer) {
            return;
        }
        IsServer = false;
        foreach (StarConnection connection in serverConnections.ToArray()) {
            connection.Disconnect();
        }
        transport.StopServer();
    }

    public void Connect() {
        Connect(address, port);
    }

    // Signs in with clientAuthenticator, then opens the connection. The server decides when the player is accepted.
    public void Connect(string serverAddress, ushort serverPort) {
        if (IsServer || IsClient || signingIn) {
            Debug.LogWarning("StarNet: already connected or connecting.", this);
            return;
        }
        signingIn = true;
        lastSnapshotTick = 0;
        clientAuthenticator.SignIn((ok, token) => {
            signingIn = false;
            if (!ok) {
                LocalDisconnected?.Invoke("Sign-in failed");
                return;
            }
            pendingMethod = (byte)clientAuthenticator.Method;
            pendingToken = token;
            rejectReason = "";
            clientConnection = transport.Connect(serverAddress, serverPort);
            clientConnection.Id = 0;
        });
    }

    public void Disconnect() {
        if (clientConnection != null) {
            clientConnection.Disconnect();
        }
    }

    // Client: sends a game message to the server. Server: sends it to every signed-in player.
    public void Send(byte type, Action<BinaryWriter> body, StarChannel channel = StarChannel.Reliable) {
        if (!IsGameType(type)) {
            return;
        }
        byte[] message = StarMessages.Build(type, body);
        if (IsServer) {
            Broadcast(message, channel, null);
        }
        else if (IsConnected) {
            clientConnection.Send(new ArraySegment<byte>(message), channel);
        }
    }

    // Server only: sends a game message to one signed-in player.
    public void SendTo(int playerId, byte type, Action<BinaryWriter> body, StarChannel channel = StarChannel.Reliable) {
        if (!IsServer || !IsGameType(type)) {
            return;
        }
        StarConnection target = FindPlayer(playerId);
        if (target != null) {
            target.Send(new ArraySegment<byte>(StarMessages.Build(type, body)), channel);
        }
    }

    // Runs for game messages of this type. Clients get them from the server. The server gets them from signed-in players.
    public void RegisterHandler(byte type, Action<StarConnection, BinaryReader> handler) {
        if (!IsGameType(type)) {
            return;
        }
        handlers[type] = handler;
    }

    // Server: round trip time to a player in milliseconds, or -1 when unknown
    public int RoundTripMsTo(int playerId) {
        StarConnection player = FindPlayer(playerId);
        return player != null ? player.RoundTripMs : -1;
    }

    // Server: the network address a player connected from, or "" when they aren't connected
    public string PlayerAddress(int playerId) {
        StarConnection player = FindPlayer(playerId);
        return player != null ? player.Address : "";
    }

    // Server: hands a transform to a player, whose device moves it from now on, or back to the server (-1). Every player
    // is told. The server takes the owner's positions as they are, so only hand transforms to players you trust.
    public void SetOwner(ushort netId, int playerId) {
        if (!IsServer || !StarNetworkTransform.TryGet(netId, out StarNetworkTransform target) || target.OwnerId == playerId) {
            return;
        }
        target.SetOwner(playerId);
        Broadcast(OwnerChangedMessage(netId, playerId), StarChannel.Reliable, null);
        OwnerChanged?.Invoke(netId, playerId);
    }

    static bool IsGameType(byte type) {
        if (type < StarMessages.FirstGameMessage) {
            Debug.LogError("StarNet: game message types start at " + StarMessages.FirstGameMessage + ".");
            return false;
        }
        return true;
    }

    void OnConnectionOpened(StarConnection connection) {
        if (connection.IsServerSide) {
            if (!IsServer) {
                connection.Disconnect();
                return;
            }
            connection.Id = nextConnectionId++;
            serverConnections.Add(connection);
            return;
        }

        if (connection == clientConnection) {
            byte[] request = StarMessages.Build(StarMessages.AuthRequest, writer => {
                writer.Write(StarMessages.ProtocolVersion);
                writer.Write(pendingMethod);
                writer.Write(pendingToken);
            });
            connection.Send(new ArraySegment<byte>(request), StarChannel.Reliable);
        }
    }

    void OnConnectionClosed(StarConnection connection) {
        if (connection.IsServerSide) {
            serverConnections.Remove(connection);
            if (!connection.Authenticated) {
                return;
            }
            playerNames.Remove(connection.Id);
            if (IsServer) {
                Broadcast(StarMessages.Build(StarMessages.PlayerDisconnected, writer => writer.Write(connection.Id)), StarChannel.Reliable, null);
                // Whatever the player moved goes back to the server
                foreach (StarNetworkTransform sync in StarNetworkTransform.Registered) {
                    if (sync.OwnerId == connection.Id) ownedScratch.Add(sync);
                }
                foreach (StarNetworkTransform sync in ownedScratch) {
                    SetOwner(sync.netId, -1);
                }
                ownedScratch.Clear();
            }
            PlayerDisconnected?.Invoke(connection.Id);
            return;
        }

        if (connection == clientConnection) {
            clientConnection = null;
            IsConnected = false;
            LocalPlayerId = -1;
            LocalPlayerName = "";
            playerNames.Clear();
            foreach (StarNetworkTransform sync in StarNetworkTransform.Registered) {
                sync.SetOwner(-1);
            }
            LocalDisconnected?.Invoke(rejectReason != "" ? rejectReason : "Disconnected");
        }
    }

    void OnDataReceived(StarConnection connection, ArraySegment<byte> data) {
        if (data.Count == 0 || data.Count > StarMessages.MaxMessageBytes) {
            return;
        }
        try {
            using (var stream = new MemoryStream(data.Array, data.Offset, data.Count, false))
            using (var reader = new BinaryReader(stream)) {
                byte type = reader.ReadByte();
                if (type >= StarMessages.FirstGameMessage) {
                    HandleGameMessage(connection, type, reader);
                }
                else {
                    HandleSystemMessage(connection, type, reader);
                }
            }
        }
        catch (Exception e) {
            Debug.LogWarning("StarNet: dropped a bad message from connection " + connection.Id + ": " + e.Message, this);
        }
    }

    void HandleGameMessage(StarConnection connection, byte type, BinaryReader reader) {
        if (connection.IsServerSide && !connection.Authenticated) {
            return;
        }
        if (handlers.TryGetValue(type, out Action<StarConnection, BinaryReader> handler)) {
            handler(connection, reader);
        }
    }

    void HandleSystemMessage(StarConnection connection, byte type, BinaryReader reader) {
        switch (type) {
            case StarMessages.AuthRequest:
                if (IsServer && connection.IsServerSide) {
                    HandleAuthRequest(connection, reader);
                }
                break;

            case StarMessages.AuthResult:
                if (connection == clientConnection && !IsServer) {
                    HandleAuthResult(reader);
                }
                break;

            case StarMessages.PlayerConnected:
                if (connection == clientConnection && !IsServer) {
                    int id = reader.ReadInt32();
                    string name = reader.ReadString();
                    if (id != LocalPlayerId) {
                        playerNames[id] = name;
                        PlayerConnected?.Invoke(id, name);
                    }
                }
                break;

            case StarMessages.PlayerDisconnected:
                if (connection == clientConnection && !IsServer) {
                    int id = reader.ReadInt32();
                    playerNames.Remove(id);
                    PlayerDisconnected?.Invoke(id);
                }
                break;

            case StarMessages.Snapshot:
                if (connection == clientConnection && !IsServer) {
                    ReadSnapshot(reader);
                }
                break;

            case StarMessages.OwnerChanged:
                if (connection == clientConnection && !IsServer) {
                    ushort netId = reader.ReadUInt16();
                    int owner = reader.ReadInt32();
                    if (StarNetworkTransform.TryGet(netId, out StarNetworkTransform owned)) {
                        owned.SetOwner(owner);
                    }
                    OwnerChanged?.Invoke(netId, owner);
                }
                break;

            case StarMessages.OwnedTransforms:
                if (IsServer && connection.IsServerSide && connection.Authenticated) {
                    float interval = reader.ReadSingle();
                    ReadTransforms(reader, interval, Time.realtimeSinceStartup, connection.Id);
                }
                break;
        }
    }

    void HandleAuthRequest(StarConnection connection, BinaryReader reader) {
        if (connection.Authenticated) {
            return;
        }
        byte protocol = reader.ReadByte();
        byte method = reader.ReadByte();
        string token = reader.ReadString();

        if (protocol != StarMessages.ProtocolVersion) {
            RejectPlayer(connection, "Game version mismatch");
            return;
        }
        StarAuthenticator authenticator = FindAllowed((StarAuthMethod)method);
        if (authenticator == null) {
            RejectPlayer(connection, "Sign-in method not allowed");
            return;
        }
        authenticator.Validate(token, result => {
            if (!IsServer || !connection.IsOpen || !serverConnections.Contains(connection)) {
                return;
            }
            if (result.Success) {
                AcceptPlayer(connection, result.Name);
            }
            else {
                RejectPlayer(connection, result.Reason);
            }
        });
    }

    void AcceptPlayer(StarConnection connection, string name) {
        connection.Authenticated = true;
        connection.PlayerName = string.IsNullOrEmpty(name) ? "Player " + connection.Id : name;
        playerNames[connection.Id] = connection.PlayerName;

        byte[] accepted = StarMessages.Build(StarMessages.AuthResult, writer => {
            writer.Write(true);
            writer.Write(connection.Id);
            writer.Write(connection.PlayerName);
            writer.Write("");
        });
        connection.Send(new ArraySegment<byte>(accepted), StarChannel.Reliable);

        // The new player learns who is already here, and who moves what...
        foreach (StarConnection other in serverConnections) {
            if (other != connection && other.Authenticated) {
                connection.Send(new ArraySegment<byte>(PlayerConnectedMessage(other)), StarChannel.Reliable);
            }
        }
        foreach (StarNetworkTransform sync in StarNetworkTransform.Registered) {
            if (sync.OwnerId >= 0) {
                connection.Send(new ArraySegment<byte>(OwnerChangedMessage(sync.netId, sync.OwnerId)), StarChannel.Reliable);
            }
        }
        // ...and everyone else learns about the new player.
        Broadcast(PlayerConnectedMessage(connection), StarChannel.Reliable, connection);
        PlayerConnected?.Invoke(connection.Id, connection.PlayerName);
    }

    void RejectPlayer(StarConnection connection, string reason) {
        byte[] refused = StarMessages.Build(StarMessages.AuthResult, writer => {
            writer.Write(false);
            writer.Write(0);
            writer.Write("");
            writer.Write(reason);
        });
        connection.Send(new ArraySegment<byte>(refused), StarChannel.Reliable);
        connection.Disconnect();
    }

    void HandleAuthResult(BinaryReader reader) {
        bool ok = reader.ReadBoolean();
        int id = reader.ReadInt32();
        string name = reader.ReadString();
        string reason = reader.ReadString();

        if (!ok) {
            rejectReason = reason;
            Debug.LogWarning("StarNet: the server refused sign-in: " + reason, this);
            clientConnection.Disconnect();
            return;
        }
        LocalPlayerId = id;
        LocalPlayerName = name;
        IsConnected = true;
        playerNames[id] = name;
        PlayerConnected?.Invoke(id, name);
        LocalConnected?.Invoke();
    }

    // =========================================================
    //  SNAPSHOTS AND OWNED TRANSFORMS
    // =========================================================

    // Server: every synced transform, then the game's own state. Sequenced, so a late snapshot is dropped rather than
    // shown after a newer one. Nothing is built while nobody is signed in.
    void SendSnapshot() {
        float now = Time.realtimeSinceStartup;
        float interval = Mathf.Clamp(now - lastSnapshotTime, 0.01f, 5f);
        lastSnapshotTime = now;
        nextSnapshotTime = now + snapshotInterval;

        IReadOnlyList<StarNetworkTransform> synced = StarNetworkTransform.Registered;
        if (playerNames.Count == 0 || (synced.Count == 0 && SnapshotWriting == null)) {
            return;
        }
        uint tick = ++snapshotTick;
        byte[] snapshot = StarMessages.Build(StarMessages.Snapshot, writer => {
            writer.Write(tick);
            writer.Write(interval);
            writer.Write((ushort)synced.Count);
            foreach (StarNetworkTransform sync in synced) {
                WriteTransform(writer, sync);
            }
            SnapshotWriting?.Invoke(writer);
        });
        Broadcast(snapshot, StarChannel.Sequenced, null);
    }

    void ReadSnapshot(BinaryReader reader) {
        uint tick = reader.ReadUInt32();
        if (tick <= lastSnapshotTick) {
            return;   // older than one already shown
        }
        lastSnapshotTick = tick;
        float interval = reader.ReadSingle();
        ReadTransforms(reader, interval, Time.realtimeSinceStartup, -1);
        if (reader.BaseStream.Position < reader.BaseStream.Length) {
            SnapshotPayloadReceived?.Invoke(reader);
        }
    }

    // Client: where this device has moved the transforms it owns, about thirty times a second
    void SendOwnedTransforms() {
        float now = Time.realtimeSinceStartup;
        float interval = Mathf.Clamp(now - lastOwnedSendTime, 0.01f, 5f);
        lastOwnedSendTime = now;
        nextOwnedSendTime = now + ownedSendInterval;

        ownedScratch.Clear();
        foreach (StarNetworkTransform sync in StarNetworkTransform.Registered) {
            if (sync.OwnedHere) ownedScratch.Add(sync);
        }
        if (ownedScratch.Count == 0) {
            return;
        }
        byte[] message = StarMessages.Build(StarMessages.OwnedTransforms, writer => {
            writer.Write(interval);
            writer.Write((ushort)ownedScratch.Count);
            foreach (StarNetworkTransform sync in ownedScratch) {
                WriteTransform(writer, sync);
            }
        });
        ownedScratch.Clear();
        clientConnection.Send(new ArraySegment<byte>(message), StarChannel.Sequenced);
    }

    static void WriteTransform(BinaryWriter writer, StarNetworkTransform sync) {
        Vector3 position = sync.transform.position;
        writer.Write(sync.netId);
        writer.Write(position.x);
        writer.Write(position.y);
        writer.Write(position.z);
        writer.Write(PackYaw(sync.transform.eulerAngles.y));
        writer.Write(sync.InputKind);
        writer.Write(sync.Input.x);
        writer.Write(sync.Input.y);
        writer.Write(sync.Input.z);
        writer.Write(sync.InputScale);
    }

    // Reads (netId, position, facing) entries. fromOwner >= 0: an owner's update, which may only move what it owns.
    // -1: a snapshot from the server, which skips whatever this device moves itself
    static void ReadTransforms(BinaryReader reader, float interval, float arrivedAt, int fromOwner) {
        ushort count = reader.ReadUInt16();
        for (int i = 0; i < count; i++) {
            ushort netId = reader.ReadUInt16();
            float x = reader.ReadSingle();
            float y = reader.ReadSingle();
            float z = reader.ReadSingle();
            float yaw = UnpackYaw(reader.ReadUInt16());
            byte inputKind = reader.ReadByte();
            var input = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            float inputScale = reader.ReadSingle();
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z) || !IsFinite(input.x) || !IsFinite(input.y) || !IsFinite(input.z) || !IsFinite(inputScale)) {
                continue;
            }
            if (!StarNetworkTransform.TryGet(netId, out StarNetworkTransform target)) {
                continue;
            }
            if (fromOwner >= 0 ? target.OwnerId != fromOwner : target.OwnedHere) {
                continue;
            }
            target.ReceiveSnapshot(new Vector3(x, y, z), yaw, interval, arrivedAt, inputKind, input, inputScale);
        }
    }

    static bool IsFinite(float value) {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    // Facing in two bytes: about 0.005 degrees a step
    static ushort PackYaw(float degrees) {
        return (ushort)Mathf.RoundToInt(Mathf.Repeat(degrees, 360f) / 360f * 65535f);
    }

    static float UnpackYaw(ushort packed) {
        return packed / 65535f * 360f;
    }

    void Broadcast(byte[] message, StarChannel channel, StarConnection except) {
        var segment = new ArraySegment<byte>(message);
        foreach (StarConnection connection in serverConnections) {
            if (connection.Authenticated && connection != except && connection.IsOpen) {
                connection.Send(segment, channel);
            }
        }
    }

    StarConnection FindPlayer(int playerId) {
        foreach (StarConnection connection in serverConnections) {
            if (connection.Authenticated && connection.Id == playerId) {
                return connection;
            }
        }
        return null;
    }

    StarAuthenticator FindAllowed(StarAuthMethod method) {
        foreach (StarAuthenticator authenticator in allowedAuthenticators) {
            if (authenticator != null && authenticator.Method == method) {
                return authenticator;
            }
        }
        return null;
    }

    static byte[] PlayerConnectedMessage(StarConnection player) {
        return StarMessages.Build(StarMessages.PlayerConnected, writer => {
            writer.Write(player.Id);
            writer.Write(player.PlayerName);
        });
    }

    static byte[] OwnerChangedMessage(ushort netId, int playerId) {
        return StarMessages.Build(StarMessages.OwnerChanged, writer => {
            writer.Write(netId);
            writer.Write(playerId);
        });
    }
}
