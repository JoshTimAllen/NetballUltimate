using System;

// How a message should travel. Reliable is ordered and retried. Unreliable may drop or arrive out of order. Sequenced may
// drop, and a packet that arrives after a newer one is thrown away, which suits snapshots.
// WebSocket connections are always reliable, so they ignore this.
public enum StarChannel : byte {
    Reliable,
    Unreliable,
    Sequenced
}

// One link between this device and another device. Transports make these and StarNet only talks to this class,
// so a LiteNetLib peer and a browser WebSocket look the same from the game's side.
public abstract class StarConnection {
    // Unique per server session. The client's link to its server is 0.
    public int Id { get; internal set; }

    // True for a player who connected to this server. False for the client's link to the server.
    public bool IsServerSide { get; }

    // Set by StarNet once the player has signed in.
    public bool Authenticated { get; internal set; }
    public string PlayerName { get; internal set; } = "";

    public abstract string Address { get; }
    public abstract bool IsOpen { get; }

    // Round trip time to the other device in milliseconds, or -1 when the transport can't tell
    public virtual int RoundTripMs => -1;

    protected StarConnection(bool isServerSide) {
        IsServerSide = isServerSide;
    }

    public abstract void Send(ArraySegment<byte> data, StarChannel channel);
    public abstract void Disconnect();
}
