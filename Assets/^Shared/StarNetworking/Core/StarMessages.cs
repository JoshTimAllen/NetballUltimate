using System;
using System.IO;

// Wire format shared by every transport. Each message starts with one type byte.
public static class StarMessages {
    // Raise this whenever the wire format changes, so an older build is turned away at sign-in instead of misreading messages
    public const byte ProtocolVersion = 5;   // 5: the lobby message says which seat it is for, and whether the room is on a dedicated server

    // Bigger messages drop the connection. Snapshots are far smaller than this.
    public const int MaxMessageBytes = 1 << 20;

    // StarNet uses the numbers below this. Game messages (RegisterHandler) must be this or higher.
    public const byte FirstGameMessage = 32;

    public const byte AuthRequest = 1;        // client -> server: protocol version, method, token
    public const byte AuthResult = 2;         // server -> client: ok, player id, name, reason
    public const byte PlayerConnected = 3;    // server -> clients: player id, name
    public const byte PlayerDisconnected = 4; // server -> clients: player id
    // A transform entry is netId, x, y, z, yaw, then the input moving it: kind, x, y, z, scale (see StarNetworkTransform.Input)
    public const byte Snapshot = 5;           // server -> clients: tick, interval, count, transform entries, then the game's state
    public const byte OwnerChanged = 6;       // server -> clients: netId, owner player id (-1: the server moves it)
    public const byte OwnedTransforms = 7;    // owner -> server: interval, count, transform entries for the transforms it moves

    public static byte[] Build(byte type, Action<BinaryWriter> body) {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream)) {
            writer.Write(type);
            body?.Invoke(writer);
            writer.Flush();
            return stream.ToArray();
        }
    }
}
