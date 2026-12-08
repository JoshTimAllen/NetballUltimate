#if !UNITY_WEBGL
using System;
using System.Net;
using System.Net.Sockets;
using StarNetworking.LiteNetLib;
using UnityEngine;

// UDP through LiteNetLib. Phones, PCs and Macs can use it. Browsers can't open UDP, so they use WebSocketTransport.
[Serializable]
public class LiteNetLibTransport : StarTransport, INetEventListener {
    [Tooltip("Client and server must use the same key. Connections with another key are refused.")]
    public string connectionKey = "StarNetworking";

    [Tooltip("Milliseconds without hearing from the other device before the connection drops. Phones on Wi-Fi can stall for a few seconds.")]
    public int disconnectTimeoutMs = 10000;

    [NonSerialized] NetManager manager;
    [NonSerialized] bool serving;

    public override bool IsListening => serving && manager != null && manager.IsRunning;

    NetManager Manager() {
        if (manager == null) {
            manager = new NetManager(this);
            manager.DisconnectTimeout = disconnectTimeoutMs;
        }
        return manager;
    }

    public override void StartServer(ushort port) {
        Manager();
        if (manager.IsRunning) {
            manager.Stop();
        }
        serving = manager.Start(port);
        if (!serving) {
            Debug.LogError("StarNet: LiteNetLib couldn't open UDP port " + port + ".");
        }
    }

    public override void StopServer() {
        serving = false;
        if (manager != null && manager.IsRunning) {
            manager.Stop();
        }
    }

    public override StarConnection Connect(string serverAddress, ushort serverPort) {
        Manager();
        if (!manager.IsRunning) {
            manager.Start(0);
        }
        NetPeer peer = manager.Connect(serverAddress, serverPort, connectionKey);
        var connection = new LiteNetConnection(peer, false);
        peer.Tag = connection;
        return connection;
    }

    public override void Poll() {
        if (manager != null && manager.IsRunning) {
            manager.PollEvents();
        }
    }

    public override void Shutdown() {
        StopServer();
    }

    public void OnPeerConnected(NetPeer peer) {
        // Outgoing peers already have their wrapper from Connect. Incoming peers get one here.
        var connection = peer.Tag as LiteNetConnection ?? new LiteNetConnection(peer, true);
        peer.Tag = connection;
        RaiseOpened(connection);
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo) {
        if (peer.Tag is LiteNetConnection connection) {
            RaiseClosed(connection);
        }
    }

    public void OnNetworkError(IPEndPoint endPoint, SocketError socketError) {
        Debug.LogWarning("StarNet: LiteNetLib network error " + socketError + " from " + endPoint);
    }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod) {
        if (peer.Tag is LiteNetConnection connection) {
            RaiseData(connection, reader.GetRemainingBytesSegment());
        }
        reader.Recycle();
    }

    public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType) {
        reader.Recycle();
    }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }

    public void OnConnectionRequest(ConnectionRequest request) {
        request.AcceptIfKey(connectionKey);
    }
}
#endif
