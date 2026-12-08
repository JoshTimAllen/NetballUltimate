#if !UNITY_WEBGL
using System;
using StarNetworking.LiteNetLib;

// Wraps a LiteNetLib peer (UDP).
public class LiteNetConnection : StarConnection {
    readonly NetPeer peer;

    public LiteNetConnection(NetPeer peer, bool isServerSide) : base(isServerSide) {
        this.peer = peer;
    }

    public override string Address => peer.Address.ToString();
    public override bool IsOpen => peer.ConnectionState == ConnectionState.Connected;
    public override int RoundTripMs => peer.RoundTripTime;

    public override void Send(ArraySegment<byte> data, StarChannel channel) {
        DeliveryMethod method = channel == StarChannel.Unreliable ? DeliveryMethod.Unreliable
            : channel == StarChannel.Sequenced ? DeliveryMethod.Sequenced
            : DeliveryMethod.ReliableOrdered;
        // Only reliable packets can be split. One bigger than the link takes goes reliably, rather than throwing
        if (method != DeliveryMethod.ReliableOrdered && data.Count > peer.GetMaxSinglePacketSize(method)) {
            method = DeliveryMethod.ReliableOrdered;
        }
        peer.Send(data.Array, data.Offset, data.Count, 0, method);
    }

    public override void Disconnect() {
        peer.Disconnect();
    }
}
#endif
