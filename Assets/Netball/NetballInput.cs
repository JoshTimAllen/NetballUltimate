using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using EnhancedTouchSupport = UnityEngine.InputSystem.EnhancedTouch.EnhancedTouchSupport;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

// The input source for one seat (one side's human player). It is the only thing that reads devices for that seat: the
// seat's keys and gamepad stick through its own input actions, the screen's touches and mouse for taps and aim drags, and
// the on-screen joystick and buttons. Keys and buttons only raise requests; the controller consumes them once per frame.
// Requests made while the game is paused are dropped, so nothing queued before a pause fires after it. Belongs to the
// match scene, not a global. The match simulation never reads any of this.
public class NetballInput : MonoBehaviour {
    public VariableJoystick moveJoystick;

    // Scripted input, for testing without a keyboard: set these in the inspector or from another script
    [Header("Scripted input (testing)")]
    public Vector2 debugMove;
    public bool debugPass;
    public bool debugShoot;
    public bool debugSwitch;
    public bool debugCatch;

    // Movement in screen space, -1..1 (x right, y up the screen)
    public Vector2 Move { get; private set; }

    bool passRequested;
    bool shootRequested;
    bool switchRequested;
    bool catchRequested;
    bool skipRequested;
    bool pickNextRequested;
    bool pickPrevRequested;

    // PASS is held while its on-screen button or Space is down. Holding it aims a throw (touch to move), and letting it
    // go throws
    public bool PassHeld { get; private set; }
    bool passButtonDown;
    bool passReleased;


    // This seat's keys and stick. Each seat has its own map, so a second seat can be given other keys or a gamepad
    // without changing this script
    InputActionMap seat;
    InputAction keyMove, stickMove, passHeldKey, passKey, shootKey, switchKey, catchKey, pickNextKey, pickPrevKey, skipKey;

    // The shot aim's drag: the touch that is dragging it, or whether the mouse is dragging it
    bool aimTouchDown;
    int aimTouchId;
    bool aimMouseDown;

    void Awake() {
        BuildSeat();
    }

    void OnEnable() {
        EnhancedTouchSupport.Enable();
        seat.Enable();
    }

    void OnDisable() {
        seat.Disable();
        EnhancedTouchSupport.Disable();
    }

    void OnDestroy() {
        seat.Dispose();
    }

    void Update() {
        if (Time.timeScale <= 0f) {
            Move = Vector2.zero;
            ClearRequests();
            return;
        }

        Vector2 keys = keyMove.ReadValue<Vector2>();
        Vector2 stick = stickMove.ReadValue<Vector2>();
        Vector2 onScreen = moveJoystick != null ? new Vector2(moveJoystick.Horizontal, moveJoystick.Vertical) : Vector2.zero;
        Move = Vector2.ClampMagnitude(keys + stick + onScreen + debugMove, 1f);

        bool wasHeld = PassHeld;
        PassHeld = passButtonDown || passHeldKey.IsPressed();
        if (wasHeld && !PassHeld) passReleased = true;

        if (passKey.WasPressedThisFrame()) RequestPass();
        if (shootKey.WasPressedThisFrame()) RequestShoot();
        if (switchKey.WasPressedThisFrame()) RequestSwitch();
        if (catchKey.WasPressedThisFrame()) RequestCatch();
        if (pickNextKey.WasPressedThisFrame()) RequestPickNext();
        if (pickPrevKey.WasPressedThisFrame()) RequestPickPrev();
        if (skipKey.WasPressedThisFrame()) RequestSkip();

        if (debugPass) { RequestPass(); debugPass = false; }
        if (debugShoot) { RequestShoot(); debugShoot = false; }
        if (debugSwitch) { RequestSwitch(); debugSwitch = false; }
        if (debugCatch) { RequestCatch(); debugCatch = false; }
    }

    // The keys and stick this seat uses, as the game has always used them: WASD, the arrows or the stick to move, Space to
    // hold PASS, T to pass, U to shoot, Tab to switch, C to catch (or block), Q and E to step the pick, and Enter to skip a
    // cut-scene
    void BuildSeat() {
        seat = new InputActionMap("Netball seat");

        // Digital (not normalised), so the keys act the same as before: a diagonal is full speed, and the stick adds to it
        keyMove = seat.AddAction("Move keys", InputActionType.Value, expectedControlLayout: "Vector2");
        keyMove.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Keyboard>/w").With("Up", "<Keyboard>/upArrow")
            .With("Down", "<Keyboard>/s").With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/a").With("Left", "<Keyboard>/leftArrow")
            .With("Right", "<Keyboard>/d").With("Right", "<Keyboard>/rightArrow");

        stickMove = seat.AddAction("Move stick", InputActionType.Value, "<Gamepad>/leftStick", expectedControlLayout: "Vector2");

        passHeldKey = seat.AddAction("Pass held", InputActionType.Button, "<Keyboard>/space");
        passKey = seat.AddAction("Pass", InputActionType.Button, "<Keyboard>/t");
        shootKey = seat.AddAction("Shoot", InputActionType.Button, "<Keyboard>/u");
        switchKey = seat.AddAction("Switch", InputActionType.Button, "<Keyboard>/tab");
        catchKey = seat.AddAction("Catch", InputActionType.Button, "<Keyboard>/c");
        pickNextKey = seat.AddAction("Pick next", InputActionType.Button, "<Keyboard>/e");
        pickPrevKey = seat.AddAction("Pick previous", InputActionType.Button, "<Keyboard>/q");
        skipKey = seat.AddAction("Skip", InputActionType.Button, "<Keyboard>/enter");
        skipKey.AddBinding("<Keyboard>/numpadEnter");
        skipKey.AddBinding("<Gamepad>/start");
    }

    public void PassDown() { passButtonDown = true; }
    public void PassUp() { passButtonDown = false; }

    public void RequestPass() { passRequested = true; }
    public void RequestShoot() { shootRequested = true; }
    public void RequestSwitch() { switchRequested = true; }
    public void RequestCatch() { catchRequested = true; }
    public void RequestSkip() { skipRequested = true; }
    public void RequestPickNext() { pickNextRequested = true; }
    public void RequestPickPrev() { pickPrevRequested = true; }

    public bool ConsumePickNext() {
        bool value = pickNextRequested;
        pickNextRequested = false;
        return value;
    }

    public bool ConsumePickPrev() {
        bool value = pickPrevRequested;
        pickPrevRequested = false;
        return value;
    }

    public bool ConsumePass() {
        bool value = passRequested;
        passRequested = false;
        return value;
    }

    public bool ConsumePassRelease() {
        bool value = passReleased;
        passReleased = false;
        return value;
    }

    public bool ConsumeShoot() {
        bool value = shootRequested;
        shootRequested = false;
        return value;
    }

    public bool ConsumeSwitch() {
        bool value = switchRequested;
        switchRequested = false;
        return value;
    }

    public bool ConsumeSkip() {
        bool value = skipRequested;
        skipRequested = false;
        return value;
    }

    public bool ConsumeCatch() {
        bool value = catchRequested;
        catchRequested = false;
        return value;
    }

    // A new tap this frame that is not on the on-screen controls, with its screen position. Touches come first. The mouse is
    // only read while no touch is down, because a touch can also arrive as a mouse click.
    public bool TryReadTap(out Vector2 screen) {
        var touches = ETouch.activeTouches;
        for (int i = 0; i < touches.Count; i++) {
            var touch = touches[i];
            if (touch.phase == TouchPhase.Began && !OverUI(touch.screenPosition)) {
                screen = touch.screenPosition;
                return true;
            }
        }

        if (touches.Count == 0 && MouseButtonPressedThisFrame() && !OverUI(MousePosition())) {
            screen = MousePosition();
            return true;
        }

        screen = Vector2.zero;
        return false;
    }

    // Where the finger or the mouse is while it is down, for dragging players in the practice tool
    public bool TryReadHeld(out Vector2 screen) {
        var touches = ETouch.activeTouches;
        screen = touches.Count > 0 ? touches[0].screenPosition : MousePosition();
        return touches.Count > 0 || MouseButtonHeld();
    }

    // The drag this frame that turns the shot aim, in screen pixels. A drag starts off the on-screen controls, with a touch or
    // with the mouse. A touch is read first, and the mouse only while no touch is down.
    public Vector2 ReadAimDrag() {
        Vector2 drag = Vector2.zero;
        var touches = ETouch.activeTouches;
        if (touches.Count > 0) {
            for (int i = 0; i < touches.Count; i++) {
                var touch = touches[i];
                if (touch.phase == TouchPhase.Began) {
                    if (!aimTouchDown && !OverUI(touch.screenPosition)) {
                        aimTouchDown = true;
                        aimTouchId = touch.touchId;
                    }
                }
                else if (aimTouchDown && touch.touchId == aimTouchId) {
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) aimTouchDown = false;
                    else drag += touch.delta;
                }
            }
        }
        else {
            if (MouseButtonPressedThisFrame()) aimMouseDown = !OverUI(MousePosition());
            if (!MouseButtonHeld()) aimMouseDown = false;
            if (aimMouseDown) drag = Mouse.current.delta.ReadValue();
        }
        return drag;
    }

    static Vector2 MousePosition() {
        return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
    }

    static bool MouseButtonPressedThisFrame() {
        return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
    }

    static bool MouseButtonHeld() {
        return Mouse.current != null && Mouse.current.leftButton.isPressed;
    }

    // True when a point is over a UI element (the joystick, the buttons), so a touch there never counts as a tap on the court.
    // It checks the point itself, because the EventSystem's pointer state can lag a frame behind a new touch.
    static bool OverUI(Vector2 screen) {
        if (EventSystem.current == null) return false;
        var pointer = new PointerEventData(EventSystem.current) { position = screen };
        var hits = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        return hits.Count > 0;
    }

    void ClearRequests() {
        pickNextRequested = false;
        pickPrevRequested = false;
        passRequested = false;
        passReleased = false;
        shootRequested = false;
        switchRequested = false;
        catchRequested = false;
        skipRequested = false;
    }
}
