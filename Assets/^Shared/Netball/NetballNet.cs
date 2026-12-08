using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

// Which device runs the match. Offline is a match on this device alone. The host runs the simulation and plays red.
// A client plays green when the seat is free, and watches otherwise.
public enum NetRole { Offline, Host, Client }

// What a client needs to build the same match as the host: its seat, and the settings the host's match was built from.
public struct NetballSetup {
    public bool hasSeat;
    public TeamSide seat;
    public int seed;
    public int quarterMinutesIndex;
    public int quarterCountIndex;
    public int difficultyLevel;
    public bool threeSecondRule;
    public int rulesOff;
    public int bodyIndex;
    public GameSettings game;               // the game settings the match uses: the room's, or the host's main ones
    public AthleteSnapshot[] redLineup;     // the host's athletes, by position
    public AthleteSnapshot[] greenLineup;   // the guest's athletes, by position
    public TeamDress redDress;              // the host's team: its name, kit and colours
    public TeamDress greenDress;            // the guest's
}

// Carries a netball match over StarNet. The lobby comes first: player 1 (the host) plays red, and player 2 (the guest) plays
// green. Each player presses READY, and the host starts the match after a short countdown once both are ready. Then the host
// runs the simulation (NetballMatch, the ball and the AI). Its state rides in StarNet's snapshots, twenty times a second, and
// notices, sounds and AI shots go as they happen. A client builds the same court and players, shows the host's state, and
// sends its seat's commands. The host only takes a command for a player on that seat's team.
//
// A LAN game trusts the guest (Josh's rule): during play the guest's own device moves the athlete it controls, and the host
// takes those positions as they are, so the guest's athlete answers the stick with no delay. A guest from outside the local
// network sends its input, and the host moves its athletes. The ball always stays with the host, so catches can't disagree.
public class NetballNet : MonoBehaviour {
    public const ushort DefaultPort = 7777;
    public const ushort BallNetId = 14;   // players use their id (0-13) as their netId

    // Game message types. StarNet's own messages are below 32. 33 was the match state, which now rides in the snapshots
    const byte MsgSetup = 32;         // host -> guest: its seat and the match settings, when the match starts
    const byte MsgEvent = 34;         // host -> clients: a notice, a sound or an AI shot
    const byte MsgMove = 35;          // client -> host: walking input for one of its athletes
    const byte MsgPass = 36;          // client -> host: a pass to a player
    const byte MsgPassToSpot = 37;    // client -> host: a pass to a spot on the court
    const byte MsgShoot = 38;         // client -> host: a shot
    const byte MsgCatch = 39;         // client -> host: a CATCH press
    // 40 was the shot aim on or off, from when aiming stopped the three second clock. It no longer does
    const byte MsgReady = 41;         // guest -> host: READY pressed or released
    const byte MsgLobby = 42;         // host -> guest: the lobby state and the countdown
    const byte MsgFull = 43;          // host -> a device that arrives after the two players: no room for it
    const byte MsgPause = 44;         // host -> guest: the match is paused or resumed
    const byte MsgPauseRequest = 45;  // guest -> host: pause or resume the match
    const byte MsgRoster = 47;        // guest -> host: its lineup, sent just before READY
    const byte MsgBlock = 48;         // client -> host: a BLOCK jump
    const byte MsgControl = 49;       // guest -> host: the athlete the guest is driving
    const byte MsgMoveTo = 50;        // guest -> host: walk an athlete to a spot, or stop the walk
    const byte MsgBall = 51;          // either way: a throw, a catch, a placing, or (host) the whole ball, see NetballBall
    const byte MsgGesture = 52;       // LAN guest -> host: a pose one of its athletes is playing
    const byte MsgRoom = 53;          // host -> guest: the match restarted, went back to the lobby, or started again from it

    const byte EventNotice = 0;
    const byte EventSfx = 1;
    const byte EventAIShot = 2;
    const byte NoSeat = 2;            // in the setup message: this client only watches
    const float SnapshotInterval = 0.05f;   // twenty snapshots a second
    const float StartCountdown = 3f;  // seconds between both players being ready and the match starting
    const float MoveResend = 0.1f;    // walking input is repeated this often while it lasts, so a lost packet is soon replaced
    const float MinMoveGap = 1f / 30f;// changes to the walking input go out at most this often
    const float ControlResend = 0.5f; // the athlete the guest drives is repeated this often
    const float TargetResend = 0.5f;  // the same walk-to spot is repeated this often at most
    const float NetLogInterval = 10f; // seconds between the [Net] lines in the log

    // Client: the host's setup has arrived. Build the match, then call AttachClient.
    public event Action<NetballSetup> SetupReceived;

    // The lineups for the match: this device's own (set by NetballGame before READY), and the guest's (held by the host)
    public AthleteSnapshot[] LocalRoster;
    public AthleteSnapshot[] GuestRoster { get; private set; }
    // Each side's team dress (name, kit, colours), sent with its lineup
    public TeamDress LocalDress;
    public TeamDress GuestDress { get; private set; } = TeamDress.Plain("GREEN", 0.12f, 0.6f, 0.3f);
    // Client: the connection ended. The reason is for the player to read.
    public event Action<string> Disconnected;
    // Client: the host already has two players, so this device can't join
    public event Action Full;
    // Host: both players are ready and the countdown has run out. Build the match, then call BeginHostedMatch (or, back in
    // the lobby after a match, start that match over and call BeginRematch)
    public event Action MatchStarting;
    // Guest: the host restarted the match, took both players back to the lobby, or started again from it, with these game settings
    public event Action<RoomChange, GameSettings> RoomChangedByHost;
    // The match paused or resumed on this device
    public event Action<bool> PauseChanged;
    // Dedicated server: both players have left the room
    public event Action RoomEmpty;

    // Only the host can restart an online match or take it back to the lobby. Both devices keep the match they built
    public enum RoomChange : byte { Restart, ToLobby, Rematch }

    // Both players are back in the lobby after a match: the match waits behind it, and nothing pauses
    public bool InLobbyAgain => IsHost ? backInLobby : guestBackInLobby;

    public bool IsHost { get; private set; }
    public bool IsClient { get; private set; }

    // The lobby: whether each player is ready, whether player 2 is in it, and the countdown to the start (0 when not counting)
    public bool LobbyHostReady => lobbyHostReady;
    public bool LobbyGuestReady => lobbyGuestReady;
    // This device's own READY, whichever seat it has
    public bool LocalReady => IsHost || LobbySeat == TeamSide.Red ? lobbyHostReady : lobbyGuestReady;
    // Client: the seat the lobby has given this device
    public TeamSide LobbySeat { get; private set; } = TeamSide.Green;
    // The room is on a dedicated server, with no player on the server itself
    public bool Dedicated { get; private set; }
    public bool GuestSeated => IsHost ? seat != null : guestSeated;
    public float Countdown => countdown;

    // The match has begun on this device: the host has built it, or the guest has received the host's setup
    public bool MatchRunning => IsHost ? matchStarted : match != null;

    // Host: the guest is on the local network, so its device moves its own athlete
    public bool GuestTrusted => guestTrusted;

    // Round trip time to the other device in milliseconds, or -1 when unknown
    public int RoundTripMs => IsHost ? (seat != null ? star.RoundTripMsTo(seat.playerId) : -1) : star.RoundTripMs;

    // The room's game settings. The host edits them in the lobby. The match uses the host's main ones instead while the host
    // has "use main settings" on, and either way nothing here changes anyone's saved settings. A guest sees what the host sent.
    public GameSettings MatchGame => roomUsesMain ? mainGame : roomGame;
    public GameSettings LobbyGame => IsHost ? MatchGame : lobbyGame;
    public bool LobbyUsesMain => IsHost ? roomUsesMain : lobbyUsesMain;

    // The guest's seat on the host. Its athlete under control is tracked, so the AI leaves that athlete alone.
    sealed class Seat {
        public int playerId;
        public TeamSide side;
        public NetballPlayer controlled;
        public ushort lastMoveSeq;
        public bool haveMoveSeq;
    }

    StarNet star;
    NetballMatch match;
    NetballTeamBrain greenBrain;
    MatchSettings hostSettings;
    GameSettings mainGame = new GameSettings();     // host: the host's main game settings
    GameSettings roomGame = new GameSettings();     // host: the room's own game settings
    bool roomUsesMain = true;                       // host: the match uses the host's main game settings instead
    GameSettings lobbyGame = new GameSettings();    // guest: the game settings the host sent to the lobby
    bool lobbyUsesMain = true;                      // guest: the host is using its main game settings
    Seat seat;                  // the green seat
    Seat redSeat;               // dedicated server: the red seat. Otherwise the host plays red itself
    NetballTeamBrain redBrain;
    bool matchStarted;          // host: the match has been built and begun
    bool starting;              // host: the countdown has run out and the match is about to be built
    bool backInLobby;           // host: BACK TO LOBBY was pressed after the match began
    bool guestBackInLobby;      // guest: the host has taken both players back to the lobby
    bool lobbyHostReady;
    bool lobbyGuestReady;
    bool guestSeated;           // client: the host has player 2 in the lobby
    bool guestTrusted;          // host: the guest is on the local network
    bool teamOwned;             // host: the guest's device moves the guest's whole team (a LAN game, during play)
    float countdown;
    int lastCountdownSecond = -1;
    bool setupSeen;
    float nextNetLog;

    // Client: what has been sent to the host
    int desiredControl = -1;
    int sentControl = -1;
    float nextControlSend;
    int lastMoveId = -1;
    Vector3 lastMoveDir;
    ushort moveSeq;
    float nextMoveSend;
    float lastMoveSent;
    int lastTargetId = -1;
    Vector3 lastTargetPoint;
    bool lastTargetStop;
    float nextTargetSend;

    void Awake() {
        star = GetComponent<StarNet>();
        if (star == null) star = gameObject.AddComponent<StarNet>();
    }

    void Update() {
        if (IsHost && matchStarted) {
            UpdateOwnership();
            LogNetStats();
            // Back in the lobby, the countdown below starts the match over
            if (!backInLobby) return;
        }
        if (IsClient && match != null) {
            UpdateClientSends();
            LogNetStats();
            return;
        }
        if (IsHost && !starting) UpdateCountdown();
    }

    // =========================================================
    //  HOST
    // =========================================================

    // Starts listening for the guest. The lobby waits until the guest has joined and both players are ready.
    public bool StartListening(ushort port, bool advertise) {
        star.SnapshotInterval = SnapshotInterval;
        star.StartServer(port);
        if (!star.IsServer) return false;

        // LAN: broadcast this match so searching devices on the same Wi-Fi can list it
        if (advertise) {
            gameObject.AddComponent<StarLanDiscovery>().Advertise(SystemInfo.deviceName, port);
        }

        IsHost = true;
        star.PlayerConnected += OnPlayerConnected;
        star.PlayerDisconnected += OnPlayerDisconnected;
        star.RegisterHandler(MsgReady, OnReady);
        star.RegisterHandler(MsgRoster, OnRoster);
        star.RegisterHandler(MsgMove, OnMove);
        star.RegisterHandler(MsgControl, OnControl);
        star.RegisterHandler(MsgMoveTo, OnMoveTo);
        star.RegisterHandler(MsgPass, OnPass);
        star.RegisterHandler(MsgPassToSpot, OnPassToSpot);
        star.RegisterHandler(MsgShoot, OnShoot);
        star.RegisterHandler(MsgCatch, OnCatch);
        star.RegisterHandler(MsgBlock, OnBlock);
        star.RegisterHandler(MsgBall, OnBall);
        star.RegisterHandler(MsgGesture, OnGesture);
        star.RegisterHandler(MsgPauseRequest, OnPauseRequest);
        return true;
    }

    // A dedicated server: no player on this device. The first two devices to join play red and green, and the server moves
    // every athlete, wherever the players are.
    public bool StartDedicated(ushort port, GameSettings game) {
        Dedicated = true;
        OpenRoom(game);
        roomUsesMain = false;
        return StartListening(port, false);
    }

    // Both players are ready: the match has been built with red on this device. Green is the guest's seat, so the AI
    // makes no decisions for green. Then the guest is sent its seat and the settings, and the match begins. On a dedicated
    // server red is a seat too, so red is given as well.
    public void BeginHostedMatch(NetballMatch m, NetballTeamBrain green, MatchSettings settings, NetballTeamBrain red = null) {
        match = m;
        greenBrain = green;
        redBrain = red;
        hostSettings = settings;
        matchStarted = true;
        match.Net = this;
        star.SnapshotWriting += WriteMatchState;

        // Once the match has begun, stop announcing it, so no one else tries to join
        var discovery = GetComponent<StarLanDiscovery>();
        if (discovery != null) discovery.StopAdvertising();

        if (redSeat != null) {
            redBrain.HumanSeat = true;
            star.SendTo(redSeat.playerId, MsgSetup, writer => WriteSetup(writer, (byte)TeamSide.Red));
        }
        if (seat == null) return;
        greenBrain.HumanSeat = true;
        star.SendTo(seat.playerId, MsgSetup, writer => WriteSetup(writer, (byte)TeamSide.Green));
    }

    // Host: RESTART MATCH or REMATCH. NetballGame has put the match back to its line-up; the snapshots carry that to the guest,
    // and this tells it to clear what it counts and shows itself (the stats, the coins line)
    public void SendRestart() {
        SendRoom(RoomChange.Restart);
    }

    // Host: BACK TO LOBBY. Both players go back to the lobby, where the host can change the room's settings and both press
    // READY again. The countdown then starts the match over (MatchStarting, then BeginRematch)
    public void ReturnToLobby() {
        if (!IsHost || !matchStarted) return;
        backInLobby = true;
        starting = false;
        countdown = 0f;
        lastCountdownSecond = -1;
        lobbyHostReady = false;
        lobbyGuestReady = false;
        SendRoom(RoomChange.ToLobby);
        SendLobby();
    }

    // Host: the match has started over from the lobby, with the room's settings as they are now
    public void BeginRematch(MatchSettings settings) {
        hostSettings = settings;
        backInLobby = false;
        starting = false;
        SendRoom(RoomChange.Rematch);
    }

    void SendRoom(RoomChange change) {
        if (!IsHost || seat == null || hostSettings == null) return;
        GameSettings game = change == RoomChange.ToLobby ? MatchGame : hostSettings.game;
        star.SendTo(seat.playerId, MsgRoom, writer => {
            writer.Write((byte)change);
            writer.Write(game.passShootIndex);
            writer.Write(game.whistleIndex);
        });
    }

    // The match state rides in every snapshot, so the positions and the state on the guest's screen always match
    void WriteMatchState(BinaryWriter writer) {
        if (match != null) match.WriteState(writer);
    }

    // READY, from either player. The host sets its own state here. The guest sends its state to the host.
    public void SetReady(bool ready) {
        if (IsHost) {
            lobbyHostReady = ready;
            SendLobby();
        }
        else if (IsClient && star.IsConnected) {
            if (LobbySeat == TeamSide.Red) lobbyHostReady = ready;
            else lobbyGuestReady = ready;
            if (ready) star.Send(MsgRoster, writer => { LineupCodec.Write(writer, LocalRoster); LocalDress.Write(writer); });
            star.Send(MsgReady, writer => writer.Write(ready));
        }
    }

    // Called when the host opens its room. The room starts from a copy of the host's main game settings.
    public void OpenRoom(GameSettings main) {
        mainGame = main;
        roomGame = main.Clone();
        roomUsesMain = true;
    }

    // Host, in the lobby: the room's game settings change. Both players press READY again, so nobody agrees to settings they
    // have not seen. Only the host can change them.
    public void SetRoomGame(int passShootIndex, int whistleIndex) {
        if (!IsHost) return;
        roomGame.passShootIndex = passShootIndex;
        roomGame.whistleIndex = whistleIndex;
        RoomChanged();
    }

    public void SetRoomUsesMain(bool on) {
        if (!IsHost) return;
        roomUsesMain = on;
        RoomChanged();
    }

    void RoomChanged() {
        lobbyHostReady = false;
        lobbyGuestReady = false;
        SendLobby();
    }

    // The guest's lineup, sent just before its READY. Only the guest's seat counts.
    void OnRoster(StarConnection conn, BinaryReader reader) {
        AthleteSnapshot[] lineup = LineupCodec.Read(reader);
        TeamDress dress = TeamDress.Read(reader);
        Seat from = SeatOf(conn.Id);
        if (from == null) return;
        if (from == redSeat) {
            LocalRoster = lineup;
            LocalDress = dress;
            return;
        }
        GuestRoster = lineup;
        GuestDress = dress;
    }

    // The guest's READY. Only the guest's seat counts.
    void OnReady(StarConnection conn, BinaryReader reader) {
        bool ready = reader.ReadBoolean();
        Seat from = SeatOf(conn.Id);
        if (from == null) return;
        if (from == redSeat) lobbyHostReady = ready;
        else lobbyGuestReady = ready;
        SendLobby();
    }

    // The first device to join is player 2 (green). Any other device is turned away, since the match holds two players.
    // A guest on the local network is trusted
    void OnPlayerConnected(int id, string name) {
        if (matchStarted || (seat != null && (!Dedicated || redSeat != null))) {
            star.SendTo(id, MsgFull, writer => { });
            return;
        }
        if (Dedicated && redSeat == null) {
            redSeat = new Seat { playerId = id, side = TeamSide.Red };
            lobbyHostReady = false;
            Debug.Log($"[Net] red player joined from {star.PlayerAddress(id)}");
            SendLobby();
            return;
        }
        seat = new Seat { playerId = id, side = TeamSide.Green };
        lobbyGuestReady = false;
        string address = star.PlayerAddress(id);
        guestTrusted = !Dedicated && IsTrustedAddress(address);
        Debug.Log($"[Net] player 2 joined from {address}: "
            + (guestTrusted ? "on this network, so its device moves its own athlete" : "not on this network, so the host moves every athlete"));
        SendLobby();
    }

    // The guest left. During a match the AI takes green over. In the lobby, the seat is left open for the next player.
    // StarNet hands anything the guest moved back to the host
    void OnPlayerDisconnected(int id) {
        Seat left = SeatOf(id);
        if (left == null) return;
        if (matchStarted) {
            if (left.controlled != null) left.controlled.SetControlled(false);
            if (left == redSeat) redBrain.HumanSeat = false;
            else greenBrain.HumanSeat = false;
            match.Notice(left == redSeat ? "RED PLAYER LEFT" : "GREEN PLAYER LEFT");
        }
        if (left == redSeat) {
            redSeat = null;
            lobbyHostReady = false;
        }
        else {
            seat = null;
            teamOwned = false;
            guestTrusted = false;
            lobbyGuestReady = false;
        }
        countdown = 0f;
        if (!Dedicated) return;
        if (seat == null && redSeat == null) RoomEmpty?.Invoke();
        else SendLobby();
    }

    // The seat a connected player has, or null for a device that was turned away
    Seat SeatOf(int playerId) {
        if (seat != null && seat.playerId == playerId) return seat;
        if (redSeat != null && redSeat.playerId == playerId) return redSeat;
        return null;
    }

    // The lobby state for the guest, and the red player on a dedicated server. Sent on each change, and once a second during
    // the countdown.
    void SendLobby() {
        if (!IsHost) return;
        if (seat != null) SendLobbyTo(seat);
        if (redSeat != null) SendLobbyTo(redSeat);
    }

    void SendLobbyTo(Seat to) {
        GameSettings game = MatchGame;
        star.SendTo(to.playerId, MsgLobby, writer => {
            writer.Write(lobbyHostReady);
            writer.Write(!Dedicated || (seat != null && redSeat != null));   // every seat is taken
            writer.Write(lobbyGuestReady);
            writer.Write(countdown);
            writer.Write(roomUsesMain);
            writer.Write(game.passShootIndex);
            writer.Write(game.whistleIndex);
            writer.Write((byte)to.side);
            writer.Write(Dedicated);
        });
    }

    // Host: when both are ready, count down, then start. The lobby cancels the countdown if either player unreadies.
    void UpdateCountdown() {
        bool bothReady = seat != null && (!Dedicated || redSeat != null) && lobbyHostReady && lobbyGuestReady;
        if (!bothReady) {
            if (countdown > 0f) {
                countdown = 0f;
                lastCountdownSecond = -1;
                SendLobby();
            }
            return;
        }

        if (countdown <= 0f) countdown = StartCountdown;
        countdown -= Time.unscaledDeltaTime;

        int second = Mathf.CeilToInt(countdown);
        if (second != lastCountdownSecond) {
            lastCountdownSecond = second;
            SendLobby();
        }

        if (countdown <= 0f) {
            countdown = 0f;
            starting = true;
            MatchStarting?.Invoke();
        }
    }

    // A seat's commands are only taken from that seat, and only for an athlete on its team
    bool SeatMayUse(StarConnection conn, int playerId) {
        Seat from = SeatOf(conn.Id);
        if (from == null || match == null) return false;
        NetballPlayer p = match.PlayerById(playerId);
        return p != null && p.side == from.side;
    }

    // The athlete the guest drives is taken out of the AI's hands (a guest the host moves for)
    void TakeControl(Seat from, NetballPlayer athlete) {
        if (from.controlled == athlete) return;
        if (from.controlled != null) from.controlled.SetControlled(false);
        from.controlled = athlete;
        athlete.SetControlled(true);
    }

    // A LAN game is the guest's to run: during play the guest's device moves its whole team (its AI moves the teammates
    // there) and sends where they are. Restarts and cut-scenes walk everyone to their spots, so the host takes the team back
    // for those, and hands it over again when play resumes
    void UpdateOwnership() {
        bool give = guestTrusted && seat != null && match != null && match.IsPlaying;
        if (give == teamOwned) return;
        teamOwned = give;
        foreach (var p in match.Players) {
            if (p.side != seat.side) continue;
            if (give) p.SetInput(Vector3.zero);   // the host's last walking input no longer counts
            star.SetOwner((ushort)p.id, give ? seat.playerId : -1);
        }
    }

    // The guest's device moves this athlete itself
    bool GuestMoves(int playerId) {
        NetballPlayer p = match != null ? match.PlayerById(playerId) : null;
        return teamOwned && p != null && seat != null && p.side == seat.side;
    }

    void OnControl(StarConnection conn, BinaryReader reader) {
        int id = reader.ReadInt32();
        if (!SeatMayUse(conn, id)) return;
        TakeControl(SeatOf(conn.Id), match.PlayerById(id));
    }

    // Walking input for an athlete the host moves. Numbered, so an older packet that arrives late is ignored
    void OnMove(StarConnection conn, BinaryReader reader) {
        int id = reader.ReadInt32();
        ushort sequence = reader.ReadUInt16();
        Vector3 direction = NetballWire.ReadVector(reader);
        if (!SeatMayUse(conn, id)) return;
        Seat from = SeatOf(conn.Id);
        if (from.haveMoveSeq && (short)(sequence - from.lastMoveSeq) <= 0) return;
        from.lastMoveSeq = sequence;
        from.haveMoveSeq = true;

        if (GuestMoves(id)) return;   // the guest's device moves it
        TakeControl(from, match.PlayerById(id));
        match.SetMoveInput(id, Vector3.ClampMagnitude(direction, 1f));
    }

    // Tap to move, and the walk back into the passing area, for an athlete the host moves
    void OnMoveTo(StarConnection conn, BinaryReader reader) {
        int id = reader.ReadInt32();
        bool stop = reader.ReadBoolean();
        Vector3 point = NetballWire.ReadVector(reader);
        if (!SeatMayUse(conn, id) || GuestMoves(id)) return;
        if (stop) match.ClearMoveTarget(id);
        else match.SetMoveTarget(id, point);
    }

    void OnPass(StarConnection conn, BinaryReader reader) {
        int from = reader.ReadInt32();
        int to = reader.ReadInt32();
        Vector3 aim = NetballWire.ReadVector(reader);
        if (!SeatMayUse(conn, from) || (to >= 0 && !SeatMayUse(conn, to))) return;
        match.TryPass(from, to, aim);
    }

    void OnPassToSpot(StarConnection conn, BinaryReader reader) {
        int from = reader.ReadInt32();
        Vector3 spot = NetballWire.ReadVector(reader);
        int receiver = reader.ReadInt32();
        if (!SeatMayUse(conn, from)) return;
        match.TryPassToSpot(from, spot, receiver);
    }

    void OnShoot(StarConnection conn, BinaryReader reader) {
        int shooter = reader.ReadInt32();
        float aimZ = NetballWire.ReadFinite(reader);
        float aimY = NetballWire.ReadFinite(reader);
        if (!SeatMayUse(conn, shooter)) return;
        match.TryShoot(shooter, aimZ, aimY);
    }

    void OnCatch(StarConnection conn, BinaryReader reader) {
        int id = reader.ReadInt32();
        if (!SeatMayUse(conn, id)) return;
        match.TryCatch(id);
    }

    void OnBlock(StarConnection conn, BinaryReader reader) {
        int id = reader.ReadInt32();
        if (!SeatMayUse(conn, id)) return;
        match.TryBlock(id);
    }

    void WriteSetup(BinaryWriter writer, byte seatByte) {
        writer.Write(seatByte);
        writer.Write(hostSettings.seed);
        writer.Write(hostSettings.quarterMinutesIndex);
        writer.Write(hostSettings.quarterCountIndex);
        writer.Write(hostSettings.difficultyLevel);
        writer.Write(hostSettings.threeSecondRule);
        writer.Write(hostSettings.rulesOff);
        writer.Write(hostSettings.bodyIndex);
        writer.Write(hostSettings.game.passShootIndex);
        writer.Write(hostSettings.game.whistleIndex);
        LineupCodec.Write(writer, LocalRoster);
        LineupCodec.Write(writer, GuestRoster);
        LocalDress.Write(writer);
        GuestDress.Write(writer);
    }

    // Host: the match's notices, sounds and AI shots, as they happen
    public void SendNotice(string text, Color colour) {
        if (!IsHost || star.Players.Count == 0) return;
        star.Send(MsgEvent, writer => {
            writer.Write(EventNotice);
            writer.Write(text);
            writer.Write(colour.r);
            writer.Write(colour.g);
            writer.Write(colour.b);
        });
    }

    public void SendSfx(NetballSfx sfx) {
        if (!IsHost || star.Players.Count == 0) return;
        star.Send(MsgEvent, writer => {
            writer.Write(EventSfx);
            writer.Write((byte)sfx);
        });
    }

    public void SendAIShot(int shooterId, Vector3 goal) {
        if (!IsHost || star.Players.Count == 0) return;
        star.Send(MsgEvent, writer => {
            writer.Write(EventAIShot);
            writer.Write(shooterId);
            NetballWire.Write(writer, goal);
        });
    }

    // =========================================================
    //  CLIENT
    // =========================================================

    // Connects to a host. The lobby shows until the host starts the match. The match is built when the host's setup arrives.
    public void JoinHost(string address, ushort port) {
        IsClient = true;
        star.RegisterHandler(MsgLobby, OnLobby);
        star.RegisterHandler(MsgFull, OnMatchFull);
        star.RegisterHandler(MsgSetup, OnSetup);
        star.RegisterHandler(MsgEvent, OnEvent);
        star.RegisterHandler(MsgPause, OnPause);
        star.RegisterHandler(MsgBall, OnBall);
        star.RegisterHandler(MsgRoom, OnRoom);
        star.SnapshotPayloadReceived += OnSnapshotPayload;
        star.LocalDisconnected += OnDisconnected;
        star.Connect(address, port);
    }

    // From now on the match on this device is a view of the host's match, and its commands go to the host
    public void AttachClient(NetballMatch m) {
        match = m;
        IsClient = true;
        match.Net = this;
    }

    // The host's lobby state: whether each player is ready, and the countdown
    void OnLobby(StarConnection conn, BinaryReader reader) {
        lobbyHostReady = reader.ReadBoolean();
        guestSeated = reader.ReadBoolean();
        lobbyGuestReady = reader.ReadBoolean();
        countdown = reader.ReadSingle();
        lobbyUsesMain = reader.ReadBoolean();
        lobbyGame = new GameSettings { passShootIndex = reader.ReadInt32(), whistleIndex = reader.ReadInt32() };
        LobbySeat = reader.ReadByte() == (byte)TeamSide.Red ? TeamSide.Red : TeamSide.Green;
        Dedicated = reader.ReadBoolean();
    }

    // The host restarted the match, took both players back to the lobby, or started again from it
    void OnRoom(StarConnection conn, BinaryReader reader) {
        var change = (RoomChange)reader.ReadByte();
        var game = new GameSettings { passShootIndex = reader.ReadInt32(), whistleIndex = reader.ReadInt32() };
        if (match == null) return;
        guestBackInLobby = change == RoomChange.ToLobby;
        if (guestBackInLobby) {
            lobbyHostReady = false;
            lobbyGuestReady = false;
            countdown = 0f;
        }
        RoomChangedByHost?.Invoke(change, game);
    }

    void OnMatchFull(StarConnection conn, BinaryReader reader) {
        Full?.Invoke();
    }

    void OnSetup(StarConnection conn, BinaryReader reader) {
        if (setupSeen) return;
        setupSeen = true;

        byte seatByte = reader.ReadByte();
        var setup = new NetballSetup {
            hasSeat = seatByte != NoSeat,
            seat = seatByte == (byte)TeamSide.Green ? TeamSide.Green : TeamSide.Red,
            seed = reader.ReadInt32(),
            quarterMinutesIndex = reader.ReadInt32(),
            quarterCountIndex = reader.ReadInt32(),
            difficultyLevel = reader.ReadInt32(),
            threeSecondRule = reader.ReadBoolean(),
            rulesOff = reader.ReadInt32(),
            bodyIndex = reader.ReadInt32(),
            game = new GameSettings { passShootIndex = reader.ReadInt32(), whistleIndex = reader.ReadInt32() },
            redLineup = LineupCodec.Read(reader),
            greenLineup = LineupCodec.Read(reader),
            redDress = TeamDress.Read(reader),
            greenDress = TeamDress.Read(reader)
        };
        SetupReceived?.Invoke(setup);
    }

    // The match state from a snapshot. Before the match is built there is nothing to read it into
    void OnSnapshotPayload(BinaryReader reader) {
        if (IsClient && match != null) match.ReadState(reader);
    }

    void OnEvent(StarConnection conn, BinaryReader reader) {
        if (!IsClient || match == null) return;

        byte kind = reader.ReadByte();
        if (kind == EventNotice) {
            string text = reader.ReadString();
            float r = reader.ReadSingle();
            float g = reader.ReadSingle();
            float b = reader.ReadSingle();
            match.ShowRemoteNotice(text, new Color(r, g, b));
        }
        else if (kind == EventSfx) {
            match.PlaySfxFromHost((NetballSfx)reader.ReadByte());
        }
        else if (kind == EventAIShot) {
            int shooter = reader.ReadInt32();
            match.ShowRemoteAIShot(shooter, NetballWire.ReadVector(reader));
        }
    }

    void OnDisconnected(string reason) {
        Disconnected?.Invoke(reason);
    }

    // The athlete this seat drives, from the controller every frame. The host hears about a change at once, and again now
    // and then, so it can hand the athlete over on a LAN (see UpdateClientSends)
    public void NoteControlled(int playerId) {
        desiredControl = playerId;
    }

    void UpdateClientSends() {
        if (!star.IsConnected || desiredControl < 0) return;
        float now = Time.unscaledTime;
        if (desiredControl == sentControl && now < nextControlSend) return;
        int id = desiredControl;
        star.Send(MsgControl, writer => writer.Write(id));
        sentControl = id;
        nextControlSend = now + ControlResend;
    }

    // Walking input for an athlete the host moves. Each packet is numbered, so the host ignores one that arrives late. A
    // stop goes reliably, so a lost packet can't leave the athlete running. Movement repeats ten times a second, so a lost
    // packet is soon replaced, and a change goes out at once (at most thirty times a second)
    public void SendMove(int playerId, Vector3 direction) {
        bool stopped = direction.sqrMagnitude < 0.0001f;
        bool changed = playerId != lastMoveId || (direction - lastMoveDir).sqrMagnitude >= 0.0004f;
        float now = Time.unscaledTime;
        lastMoveId = playerId;
        lastMoveDir = direction;

        if (stopped) {
            if (changed) SendMovePacket(playerId, Vector3.zero, StarChannel.Reliable);
            return;
        }
        if (now < nextMoveSend && (!changed || now - lastMoveSent < MinMoveGap)) return;
        lastMoveSent = now;
        nextMoveSend = now + MoveResend;
        SendMovePacket(playerId, direction, StarChannel.Sequenced);
    }

    void SendMovePacket(int playerId, Vector3 direction, StarChannel channel) {
        ushort sequence = ++moveSeq;
        star.Send(MsgMove, writer => {
            writer.Write(playerId);
            writer.Write(sequence);
            NetballWire.Write(writer, direction);
        }, channel);
    }

    // Walks an athlete the host moves to a spot, or stops the walk. The same spot isn't sent again every frame
    public void SendMoveTarget(int playerId, Vector3 point, bool stop) {
        float now = Time.unscaledTime;
        bool same = playerId == lastTargetId && stop == lastTargetStop && (stop || (point - lastTargetPoint).sqrMagnitude < 0.09f);
        if (same && now < nextTargetSend) return;
        lastTargetId = playerId;
        lastTargetStop = stop;
        lastTargetPoint = point;
        nextTargetSend = now + TargetResend;
        star.Send(MsgMoveTo, writer => {
            writer.Write(playerId);
            writer.Write(stop);
            NetballWire.Write(writer, point);
        });
    }

    public void SendPass(int fromId, int toId, Vector3 aim) {
        star.Send(MsgPass, writer => {
            writer.Write(fromId);
            writer.Write(toId);
            NetballWire.Write(writer, aim);
        });
    }

    public void SendPassToSpot(int fromId, Vector3 spot, int receiverId) {
        star.Send(MsgPassToSpot, writer => {
            writer.Write(fromId);
            NetballWire.Write(writer, spot);
            writer.Write(receiverId);
        });
    }

    public void SendShoot(int shooterId, float aimZ, float aimY) {
        star.Send(MsgShoot, writer => {
            writer.Write(shooterId);
            writer.Write(aimZ);
            writer.Write(aimY);
        });
    }

    public void SendCatch(int playerId) {
        star.Send(MsgCatch, writer => writer.Write(playerId));
    }

    public void SendBlock(int playerId) {
        star.Send(MsgBlock, writer => writer.Write(playerId));
    }

    // Pauses or resumes the match for both players. The host decides: a guest asks, and the host tells both devices.
    // Nothing pauses in the lobby, since the countdown runs on unscaled time.
    public void RequestPause(bool paused) {
        if (!MatchRunning || (paused && InLobbyAgain)) return;
        if (IsHost) {
            SetPausedEverywhere(paused);
        }
        else if (IsClient && star.IsConnected) {
            star.Send(MsgPauseRequest, writer => writer.Write(paused));
        }
    }

    // Host: the match pauses or resumes on this device, and on the guest's device
    void SetPausedEverywhere(bool paused) {
        PauseChanged?.Invoke(paused);
        if (seat != null) star.SendTo(seat.playerId, MsgPause, writer => writer.Write(paused));
        if (redSeat != null) star.SendTo(redSeat.playerId, MsgPause, writer => writer.Write(paused));
    }

    // Host: a guest asks to pause or resume. Only the guest's seat may ask
    void OnPauseRequest(StarConnection conn, BinaryReader reader) {
        bool paused = reader.ReadBoolean();
        if (SeatOf(conn.Id) == null) return;
        SetPausedEverywhere(paused);
    }

    // Guest: the host has paused or resumed the match
    void OnPause(StarConnection conn, BinaryReader reader) {
        PauseChanged?.Invoke(reader.ReadBoolean());
    }

    // =========================================================
    //  WHAT GOES ON
    // =========================================================

    // A line in the log every ten seconds: the round trip time, who moves the guest's athlete, and the trust
    void LogNetStats() {
        float now = Time.unscaledTime;
        if (now < nextNetLog) return;
        nextNetLog = now + NetLogInterval;

        if (IsHost) {
            string mover = teamOwned ? "the guest's device moves its team" : "this device moves every athlete";
            Debug.Log($"[Net] host: ping {RoundTripMs} ms, guest {(guestTrusted ? "on this network (trusted)" : "checked by the host")}, {mover}, ball {match.Ball.CurrentState} #{match.Ball.FlightId:X}");
        }
        else {
            int owned = 0;
            foreach (var p in match.Players) {
                if (p.OwnedHere) owned++;
            }
            string mover = owned > 0 ? "this device moves " + owned + " athletes" : "the host moves every athlete";
            Debug.Log($"[Net] guest: ping {RoundTripMs} ms, {mover}, ball {match.Ball.CurrentState} #{match.Ball.FlightId:X}");
        }
    }

    // =========================================================
    //  BALL AND POSES
    // =========================================================

    // Half the round trip: how long ago, roughly, something the other device sends happened there
    public float OneWaySeconds {
        get {
            int rtt = RoundTripMs;
            return rtt > 0 ? Mathf.Min(rtt, 500) / 2000f : 0f;
        }
    }

    // A ball event from this device (see NetballBall): to the guest from the host, to the host from the guest
    public void SendBall(Action<BinaryWriter> body) {
        if (IsHost && seat == null && redSeat == null) return;
        star.Send(MsgBall, body);
    }

    void OnBall(StarConnection conn, BinaryReader reader) {
        if (match == null) return;
        if (IsHost) {
            if (SeatOf(conn.Id) == null) return;
            // A throw or catch that no longer fits the ball here: the host's ball stands, and the guest is put right
            if (!match.Ball.ApplyRemote(reader, false)) SendBall(match.Ball.WriteSync);
            return;
        }
        match.Ball.ApplyRemote(reader, true);
    }

    // A LAN guest's athlete plays a pose (a throw winding up, a catch, a block), so the host shows it too
    public void SendGesture(int playerId, byte index, float seconds) {
        if (!IsClient || !star.IsConnected) return;
        star.Send(MsgGesture, writer => {
            writer.Write(playerId);
            writer.Write(index);
            writer.Write(seconds);
        });
    }

    void OnGesture(StarConnection conn, BinaryReader reader) {
        int id = reader.ReadInt32();
        byte index = reader.ReadByte();
        float seconds = NetballWire.ReadFinite(reader);
        if (!SeatMayUse(conn, id) || !GuestMoves(id)) return;
        match.PlayerById(id).PlayRemoteGesture(index, seconds);
    }

    // A guest on the same local network can be trusted (Josh's rule for LAN games): the private IPv4 ranges, this machine,
    // and IPv6 link-local or unique-local addresses
    static bool IsTrustedAddress(string text) {
        if (!IPAddress.TryParse(text, out IPAddress address)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        byte[] b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork) {
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }
        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC;
    }

    // An IPv4 address other devices on this network can reach this one at, for the host to share
    public static string LocalAddress() {
        try {
            foreach (IPAddress address in Dns.GetHostAddresses(Dns.GetHostName())) {
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address)) {
                    return address.ToString();
                }
            }
        }
        catch (Exception) { }
        return "127.0.0.1";
    }
}

// Vectors on the wire. A bad float reads as zero, so one garbled message can't send an athlete off to infinity.
public static class NetballWire {
    public static void Write(BinaryWriter writer, Vector3 v) {
        writer.Write(v.x);
        writer.Write(v.y);
        writer.Write(v.z);
    }

    public static Vector3 ReadVector(BinaryReader reader) {
        float x = ReadFinite(reader);
        float y = ReadFinite(reader);
        float z = ReadFinite(reader);
        return new Vector3(x, y, z);
    }

    public static float ReadFinite(BinaryReader reader) {
        float value = reader.ReadSingle();
        return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
    }
}
