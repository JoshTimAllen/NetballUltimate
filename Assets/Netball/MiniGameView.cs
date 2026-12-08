using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The training mini-game screen. It draws one round of a MiniGame and passes the player's controls in. The rules and the
// score live in MiniGame; this only shows them. Space, tap or click presses. Arrow keys, WASD and the on-screen arrows answer
// agility prompts. Accuracy aims with the pointer and fires on a press.
public class MiniGameView : MonoBehaviour {
    MiniGame game;
    Action<float> onDone;
    bool running;

    GameObject root;
    Text title, promptText, feedback, scoreText, hint;
    Image track, beatDot, ring, targetImage, crosshair, jumpBar, jumpMarker, jumpPeak;
    RectTransform fieldArea;
    Button[] arrowButtons;

    // Where things move, taken from the layout in the scene
    Vector2 beatStart;      // the far end of the speed track, where each beat starts
    float ringX;            // the middle of the ring, where the beat should be pressed
    Vector2 markerStart;    // the jump marker, which rides the jump bar
    float barCentreY, barHalf;
    float fieldHalf;        // the aiming area, from its centre to its edge

    // The screen is laid out in the MainMenu scene, under "Training Game Canvas". This finds its pieces and wires them up.
    public void Bind(Transform canvas) {
        root = canvas.Find("Training Game/Training Game Panel").gameObject;
        Transform t = root.transform;
        title = t.Find("Game Title").GetComponent<Text>();
        promptText = t.Find("Game Prompt").GetComponent<Text>();
        feedback = t.Find("Game Feedback").GetComponent<Text>();
        scoreText = t.Find("Game Score").GetComponent<Text>();
        hint = t.Find("Game Hint").GetComponent<Text>();

        track = t.Find("Speed Track").GetComponent<Image>();
        ring = t.Find("Speed Ring").GetComponent<Image>();
        beatDot = t.Find("Speed Beat").GetComponent<Image>();
        beatStart = beatDot.rectTransform.anchoredPosition;
        ringX = ring.rectTransform.anchoredPosition.x;

        fieldArea = (RectTransform)t.Find("Aim Field");
        targetImage = fieldArea.Find("Target").GetComponent<Image>();
        crosshair = fieldArea.Find("Crosshair").GetComponent<Image>();
        fieldHalf = fieldArea.rect.width * 0.5f;

        jumpBar = t.Find("Jump Bar").GetComponent<Image>();
        jumpMarker = t.Find("Jump Marker").GetComponent<Image>();
        jumpPeak = t.Find("Jump Top").GetComponent<Image>();
        markerStart = jumpMarker.rectTransform.anchoredPosition;
        barCentreY = jumpBar.rectTransform.anchoredPosition.y;
        barHalf = jumpBar.rectTransform.rect.height * 0.5f;

        // Agility: on-screen arrows for touch screens. Keys work too.
        string[] names = { "LEFT", "RIGHT", "UP", "DOWN" };
        arrowButtons = new Button[names.Length];
        for (int i = 0; i < names.Length; i++) {
            var direction = (Direction)i;
            arrowButtons[i] = t.Find(names[i] + " Button").GetComponent<Button>();
            arrowButtons[i].onClick.AddListener(() => Answer(direction));
        }

        // Cancelling leaves the game and scores nothing for it
        t.Find("CANCEL Button").GetComponent<Button>().onClick.AddListener(Cancel);
    }

    // Opens the screen for a game. onDone gets the score (0 to 1) when the game ends. Cancelling calls onDone with -1.
    public void Begin(MiniGame miniGame, Action<float> done) {
        game = miniGame;
        onDone = done;
        running = true;
        title.text = Training.Names[(int)game.Stat] + " TRAINING";
        feedback.text = "";
        root.SetActive(true);
        SetVisuals();
    }

    void Update() {
        if (!running) return;
        game.Update(Time.unscaledDeltaTime);
        ReadControls();
        Render();
        if (game.Finished) Finish(game.Score);
    }

    void ReadControls() {
        var keyboard = Keyboard.current;
        var pointer = Pointer.current;
        bool press = (keyboard != null && keyboard.spaceKey.wasPressedThisFrame)
            || (pointer != null && pointer.press.wasPressedThisFrame);

        switch (game.Stat) {
            case TrainableStat.Speed:
            case TrainableStat.Jump:
                if (press) game.Press();
                break;
            case TrainableStat.Agility:
                if (keyboard == null) break;
                if (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame) Answer(Direction.Left);
                else if (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame) Answer(Direction.Right);
                else if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.wKey.wasPressedThisFrame) Answer(Direction.Up);
                else if (keyboard.downArrowKey.wasPressedThisFrame || keyboard.sKey.wasPressedThisFrame) Answer(Direction.Down);
                break;
            case TrainableStat.Accuracy:
                if (pointer != null) {
                    Vector2 local;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(fieldArea, pointer.position.ReadValue(), null, out local)) {
                        game.Aim(local.x / fieldHalf, local.y / fieldHalf);
                    }
                }
                if (keyboard != null && keyboard.spaceKey.wasPressedThisFrame) game.Fire();
                else if (pointer != null && pointer.press.wasPressedThisFrame) game.Fire();
                break;
        }
    }

    void Answer(Direction direction) {
        if (running && game.Stat == TrainableStat.Agility) game.Answer(direction);
    }

    void Cancel() {
        if (!running) return;
        running = false;
        root.SetActive(false);
        var done = onDone;
        onDone = null;
        if (done != null) done(-1f);
    }

    void Finish(float score) {
        running = false;
        root.SetActive(false);
        var done = onDone;
        onDone = null;
        if (done != null) done(score);
    }

    // Shows only what the current game needs
    void SetVisuals() {
        bool speed = game.Stat == TrainableStat.Speed;
        bool agility = game.Stat == TrainableStat.Agility;
        bool accuracy = game.Stat == TrainableStat.Accuracy;
        bool jump = game.Stat == TrainableStat.Jump;
        hint.text = HintFor(game.Stat);
        track.gameObject.SetActive(speed);
        ring.gameObject.SetActive(speed);
        beatDot.gameObject.SetActive(speed);
        promptText.gameObject.SetActive(agility);
        foreach (var button in arrowButtons) button.gameObject.SetActive(agility);
        fieldArea.gameObject.SetActive(accuracy);
        jumpMarker.gameObject.SetActive(jump);
        jumpPeak.gameObject.SetActive(jump);
        jumpBar.gameObject.SetActive(jump);
    }

    void Render() {
        int active = game.ActiveRound();
        int hits = game.Hits;
        int misses = game.Misses;
        scoreText.text = "HITS " + hits + "    MISSES " + misses;
        feedback.text = active >= 0 ? "GO" : "WAIT";

        switch (game.Stat) {
            case TrainableStat.Speed: {
                int next = 0;
                while (next < game.Rounds - 1 && game.RoundTime(next) < game.Elapsed - 0.02f) next++;
                float interval = game.RoundTime(1) - game.RoundTime(0);
                float untilBeat = game.RoundTime(next) - game.Elapsed;
                float along = 1f - Mathf.Clamp01(untilBeat / interval);
                beatDot.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(beatStart.x, ringX, along), beatStart.y);
                break;
            }
            case TrainableStat.Agility:
                promptText.text = active >= 0 ? DirectionName(game.PromptFor(active)) : "READY";
                break;
            case TrainableStat.Accuracy:
                targetImage.gameObject.SetActive(active >= 0);
                if (active >= 0) {
                    targetImage.rectTransform.anchoredPosition = new Vector2(game.TargetX(active) * fieldHalf, game.TargetY(active) * fieldHalf);
                }
                crosshair.rectTransform.anchoredPosition = new Vector2(game.AimX * fieldHalf, game.AimY * fieldHalf);
                break;
            case TrainableStat.Jump: {
                float phase = active >= 0 ? ((game.Elapsed - game.WindowOpen(active)) / MiniGame.JumpPeriod) % 1f : 0.5f;
                float height = 0.5f - 0.5f * Mathf.Cos(phase * 2f * Mathf.PI);
                jumpMarker.rectTransform.anchoredPosition = new Vector2(markerStart.x, Mathf.Lerp(barCentreY - barHalf, barCentreY + barHalf, height));
                break;
            }
        }

        scoreText.text += "    ROUND " + Mathf.Min(game.Rounds, Mathf.Max(1, active + 1)) + " OF " + game.Rounds;
    }

    // The line under the play area, saying how this game is played
    static string HintFor(TrainableStat stat) {
        switch (stat) {
            case TrainableStat.Speed: return "SPACE, TAP OR CLICK AS THE BALL REACHES THE RING";
            case TrainableStat.Agility: return "ARROW KEYS, WASD OR THE ARROWS ON SCREEN";
            case TrainableStat.Accuracy: return "AIM WITH THE POINTER, THEN CLICK OR TAP";
            default: return "SPACE, TAP OR CLICK AT THE TOP OF THE JUMP";
        }
    }

    static string DirectionName(Direction direction) {
        switch (direction) {
            case Direction.Left: return "LEFT";
            case Direction.Right: return "RIGHT";
            case Direction.Up: return "UP";
            default: return "DOWN";
        }
    }
}
