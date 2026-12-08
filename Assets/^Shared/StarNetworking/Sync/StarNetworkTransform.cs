using System.Collections.Generic;
using UnityEngine;

// Syncs one transform's position and facing. By default the server moves it and sends snapshots, and clients predict
// between them. The server can hand it to a player (StarNet.SetOwner): that player's device then moves it and sends where it
// is, and the server takes that as it is and passes it on. Only do that for a player you trust, such as a guest on a LAN.
// Put it on anything that has to match across devices, such as players and the ball. Each one needs a unique netId,
// and the server and every client must agree on it.
[DisallowMultipleComponent]
public class StarNetworkTransform : MonoBehaviour {
    [Tooltip("Unique across the scene. The server and every client must use the same value.")]
    public ushort netId;

    [Tooltip("Use position prediction for this object. StarNet's prediction switch must be on too.")]
    public bool prediction = true;

    [Tooltip("If the prediction is further than this (metres) from the object, jump to the latest snapshot.")]
    public float snapDistance = 10f;

    [Tooltip("Sync the facing (the turn about the vertical axis). Off for things with no facing, such as a ball.")]
    public bool syncRotation = true;

    [Tooltip("Degrees per second a followed object turns toward the latest facing.")]
    public float turnSpeed = 720f;

    [Tooltip("The game moves this object itself on every device, from the input the other device sends (RemoteInput), and " +
        "calls Correct to nudge it toward the synced position. Off: the sync alone moves it.")]
    public bool gameDrivesMovement;

    // The input that moves this object, set every frame by the device that moves it, and sent with its position: whatever
    // the controls are (a stick direction and strength, or a spot to walk to and a pace). The kind says which, for the game
    [System.NonSerialized] public byte InputKind;
    [System.NonSerialized] public Vector3 Input;
    [System.NonSerialized] public float InputScale;

    // The input the other device sent last, for this device to move the object with
    public byte RemoteInputKind { get; private set; }
    public Vector3 RemoteInput { get; private set; }
    public float RemoteInputScale { get; private set; }

    // The speed the other device is moving it at, from its last two positions
    public float RemoteSpeed => predictor.Speed;

    static readonly List<StarNetworkTransform> registered = new List<StarNetworkTransform>();
    static readonly Dictionary<ushort, StarNetworkTransform> byId = new Dictionary<ushort, StarNetworkTransform>();

    readonly StarPositionPredictor predictor = new StarPositionPredictor();
    Quaternion targetRotation = Quaternion.identity;
    bool hasRotation;

    public static IReadOnlyList<StarNetworkTransform> Registered => registered;

    // The player whose device moves this object, or -1 when the server does
    public int OwnerId { get; private set; } = -1;

    // While true, this device places the object itself (a ball drawn along its arc, say) and snapshots don't move it.
    // They still arrive, so it picks up from the latest one when this goes back to false.
    [System.NonSerialized] public bool SuspendFollowing;

    // This device shows the object where the network says it is: a client, unless it owns the object, or the server
    // when a player owns it
    public bool FollowsNetwork {
        get {
            StarNet net = StarNet.Instance;
            if (net == null) return false;
            if (net.IsServer) return OwnerId >= 0;
            if (net.IsClient) return OwnerId < 0 || OwnerId != net.LocalPlayerId;
            return false;
        }
    }

    // This client moves the object, and sends where it is to the server
    public bool OwnedHere {
        get {
            StarNet net = StarNet.Instance;
            return net != null && net.IsClient && OwnerId >= 0 && OwnerId == net.LocalPlayerId;
        }
    }

    // Registered from Start, not OnEnable, so netId is already set. The netball builder sets it right after AddComponent.
    bool started;

    void OnEnable() {
        if (started) Register();
    }

    void Start() {
        started = true;
        Register();
    }

    void Register() {
        if (byId.TryGetValue(netId, out StarNetworkTransform existing) && existing != this) {
            Debug.LogWarning("StarNet: duplicate netId " + netId + " on " + existing.name + " and " + name, this);
        }
        registered.Add(this);
        byId[netId] = this;
    }

    void OnDisable() {
        registered.Remove(this);
        if (byId.TryGetValue(netId, out StarNetworkTransform existing) && existing == this) {
            byId.Remove(netId);
        }
    }

    void Update() {
        if (SuspendFollowing || !FollowsNetwork || gameDrivesMovement) {
            return;
        }
        predictor.Apply(transform, StarNet.Instance.prediction && prediction, 1f, snapDistance);
        if (syncRotation && hasRotation) {
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, turnSpeed * Time.deltaTime);
        }
    }

    // gameDrivesMovement: after the game has moved the object from RemoteInput, this nudges it toward the synced position,
    // at share of the sender's speed (Athletic used 0.3)
    public void Correct(float share) {
        if (SuspendFollowing || !FollowsNetwork) {
            return;
        }
        predictor.Apply(transform, StarNet.Instance.prediction && prediction, share, snapDistance);
    }

    public static bool TryGet(ushort id, out StarNetworkTransform found) {
        return byId.TryGetValue(id, out found);
    }

    // Called by StarNet when a snapshot (or the owner's update) arrives for this object. yaw is in degrees.
    public void ReceiveSnapshot(Vector3 position, float yaw, float interval, float arrivedAt, byte inputKind, Vector3 input, float inputScale) {
        predictor.Receive(position, interval, arrivedAt);
        RemoteInputKind = inputKind;
        RemoteInput = input;
        RemoteInputScale = inputScale;
        if (syncRotation) {
            targetRotation = Quaternion.Euler(0f, yaw, 0f);
            hasRotation = true;
        }
    }

    // Called by StarNet when the owner changes. The old samples came from the old owner, so they are dropped
    internal void SetOwner(int playerId) {
        if (playerId == OwnerId) {
            return;
        }
        OwnerId = playerId;
        predictor.Reset();
        hasRotation = false;
        RemoteInputKind = 0;
        RemoteInput = Vector3.zero;
    }
}
