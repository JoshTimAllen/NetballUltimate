using UnityEngine;
using UnityEngine.UI;

// The lobby a hosted match waits in. Player 1 is the host, and plays red. Player 2 is the guest, and plays green. Each player
// presses READY, and the host starts the match a few seconds after both are ready. Until then no athlete moves, and no AI
// plays for either side.
public class NetballLobby : MonoBehaviour {
    static readonly Vector2 Middle = new Vector2(0.5f, 0.5f);
    static readonly Color Faint = new Color(1f, 1f, 1f, 0.8f);
    static readonly Color Maroon = new Color(0.55f, 0.12f, 0.12f);

    NetballNet net;
    bool isHost;
    Canvas canvas;
    Text player1Title, player2Title, player1Status, player2Status, message, readyLabel;
    Text roomText;                                    // the room's game settings, read out to both players
    RectTransform roomPanel;                          // the host's panel to change them
    Button roomButton, useMainButton, passShootButton, whistleButton;
    float noticeUntil;
    string notice = "";

    // Shows the lobby, which is laid out in the Play scene under "Lobby Canvas". The address line tells the host how the
    // other player finds the match.
    public void Setup(NetballNet net, bool isHost, string addressLine) {
        this.net = net;
        this.isHost = isHost;

        canvas = GameObject.Find("Lobby Canvas").GetComponent<Canvas>();
        Transform root = canvas.transform.Find("Lobby");
        root.gameObject.SetActive(true);

        root.Find("Lobby Address").GetComponent<Text>().text = addressLine;
        player1Title = root.Find("Player 1 Title").GetComponent<Text>();
        player1Title.text = "PLAYER 1  -  RED  -  " + (isHost ? "YOU" : "HOST");
        player1Status = root.Find("Player 1 Status").GetComponent<Text>();
        player2Title = root.Find("Player 2 Title").GetComponent<Text>();
        player2Title.text = "PLAYER 2  -  GREEN  -  " + (isHost ? "GUEST" : "YOU");
        player2Status = root.Find("Player 2 Status").GetComponent<Text>();

        Button ready = root.Find("READY Button").GetComponent<Button>();
        ready.onClick.AddListener(ToggleReady);
        readyLabel = ready.GetComponentInChildren<Text>();
        message = root.Find("Lobby Message").GetComponent<Text>();

        Button leave = root.Find("LEAVE Button").GetComponent<Button>();
        leave.GetComponentInChildren<Text>().text = isHost ? "CLOSE MATCH" : "LEAVE";
        leave.onClick.AddListener(Leave);

        BindRoomSettings(root);
    }

    // The room's game settings. Both players see them on the line, and the host changes them in a panel. Anything the Lobby
    // canvas doesn't have is skipped, so the lobby still works without these objects.
    void BindRoomSettings(Transform root) {
        roomText = FindChild<Text>(root, "Room Settings Text");
        roomPanel = root.Find("Room Settings") as RectTransform;
        roomButton = FindChild<Button>(root, "Room Settings Button");
        if (roomButton != null) {
            roomButton.gameObject.SetActive(isHost);
            roomButton.onClick.AddListener(ShowRoomSettings);
        }
        if (roomPanel == null) return;

        roomPanel.gameObject.SetActive(false);
        if (!isHost) return;

        useMainButton = FindChild<Button>(roomPanel, "Use Main Button");
        passShootButton = FindChild<Button>(roomPanel, "Pass Shoot Button");
        whistleButton = FindChild<Button>(roomPanel, "Whistle Button");
        if (useMainButton != null) useMainButton.onClick.AddListener(() => {
            net.SetRoomUsesMain(!net.LobbyUsesMain);
            RefreshRoomSettings();
        });
        if (passShootButton != null) passShootButton.onClick.AddListener(() => {
            int next = (net.LobbyGame.passShootIndex + 1) % GameSettings.PassShootOptions.Length;
            net.SetRoomGame(next, net.LobbyGame.whistleIndex);
            RefreshRoomSettings();
        });
        if (whistleButton != null) whistleButton.onClick.AddListener(() => {
            int next = (net.LobbyGame.whistleIndex + 1) % GameSettings.WhistleOptions.Length;
            net.SetRoomGame(net.LobbyGame.passShootIndex, next);
            RefreshRoomSettings();
        });
        FindChild<Button>(roomPanel, "BACK Button")?.onClick.AddListener(HideRoomSettings);
    }

    void ShowRoomSettings() {
        if (roomPanel == null) return;
        RefreshRoomSettings();
        roomPanel.gameObject.SetActive(true);
    }

    void HideRoomSettings() {
        if (roomPanel != null) roomPanel.gameObject.SetActive(false);
    }

    // The host's panel. With "use main settings" on, the values shown are the host's own, and they can't be changed here
    void RefreshRoomSettings() {
        if (roomPanel == null || !isHost) return;
        GameSettings game = net.LobbyGame;
        bool useMain = net.LobbyUsesMain;
        // Each row's name is in its art: the label is the value
        SetLabel(useMainButton, useMain ? "ON" : "OFF");
        SetLabel(passShootButton, game.PassShootSeconds + " SEC");
        SetLabel(whistleButton, game.WhistleSeconds + " SEC");
        if (passShootButton != null) passShootButton.interactable = !useMain;
        if (whistleButton != null) whistleButton.interactable = !useMain;
    }

    // The line both players see: the values the match will use, and whose they are
    string RoomLine() {
        GameSettings game = net.LobbyGame;
        string whose = net.LobbyUsesMain ? (isHost ? "YOUR MAIN SETTINGS" : "THE HOST'S MAIN SETTINGS") : "ROOM SETTINGS";
        return game.PassShootSeconds + " S SHOOT TIME  -  " + game.WhistleSeconds + " S WHISTLE  (" + whose + ")";
    }

    static T FindChild<T>(Transform parent, string name) where T : Component {
        Transform child = parent.Find(name);
        return child == null ? null : child.GetComponent<T>();
    }

    static void SetLabel(Button button, string text) {
        if (button == null) return;
        Text label = button.GetComponentInChildren<Text>();
        if (label != null) label.text = text;
    }

    // A line for the lobby, shown for a few seconds (for example, the host has left)
    public void Notice(string text) {
        notice = text;
        noticeUntil = Time.unscaledTime + 4f;
    }

    // Takes the lobby off the screen, once the match has started
    public void Close() {
        if (canvas != null) canvas.transform.Find("Lobby").gameObject.SetActive(false);
        canvas = null;
    }

    // Puts the lobby back on the screen: the host took both players back to it after a match. The match waits behind it
    public void Reopen(string line) {
        canvas = GameObject.Find("Lobby Canvas").GetComponent<Canvas>();
        canvas.transform.Find("Lobby").gameObject.SetActive(true);
        HideRoomSettings();
        Notice(line);
    }

    public bool IsOpen => canvas != null;

    void Update() {
        if (canvas == null || net == null) return;

        readyLabel.text = net.LocalReady ? "NOT READY" : "READY";
        // On a dedicated server there is no host, and the player missing can be either one
        bool redMissing = net.Dedicated && !net.GuestSeated && net.LobbySeat == TeamSide.Green;
        bool greenMissing = !net.GuestSeated && !redMissing;
        player1Status.text = redMissing ? "WAITING FOR PLAYER 1 TO JOIN" : net.LobbyHostReady ? "READY" : "NOT READY";
        player2Status.text = greenMissing ? "WAITING FOR PLAYER 2 TO JOIN" : net.LobbyGuestReady ? "READY" : "NOT READY";
        if (net.Dedicated) {
            bool red = net.LobbySeat == TeamSide.Red;
            player1Title.text = "PLAYER 1  -  RED  -  " + (red ? "YOU" : "OPPONENT");
            player2Title.text = "PLAYER 2  -  GREEN  -  " + (red ? "OPPONENT" : "YOU");
        }
        if (roomText != null) roomText.text = RoomLine();

        if (Time.unscaledTime < noticeUntil) message.text = notice;
        else if (net.Countdown > 0f) message.text = "BOTH READY - STARTING IN " + Mathf.CeilToInt(net.Countdown);
        else if (!net.GuestSeated) message.text = isHost ? "Waiting for player 2" : net.Dedicated ? "Waiting for the other player" : "Waiting for the host";
        else message.text = "Both players press READY to start";
    }

    void ToggleReady() {
        net.SetReady(!net.LocalReady);
    }

    void Leave() {
        GameSession.Ensure().ReturnToMenu();
    }
}
