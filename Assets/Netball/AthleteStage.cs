using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

// The team on a stage, shown as a slide. The athletes line up in a row with the focused one in front. Athletes further
// away are smaller and fade out. Only the cards near the front are built, so the roster can be any size. The last card is a
// plus, for a new athlete. The stage has its own camera, which draws into a render texture for the menus.
public class AthleteStage : MonoBehaviour {
    const float Spacing = 1.7f;          // world units between neighbouring cards
    const float Reach = 2.6f;            // cards further than this from the front are not built
    const float DepthStep = 0.4f;        // cards further away sit a little back
    const float TurnStep = 24f;          // degrees a card turns for each place away from the front
    const float PixelsPerCard = 230f;    // how far a drag must go to move one card
    const float SlideSpeed = 8f;
    const float PodiumTop = 0.07f;       // the podium's top face, so the athlete in front stands on it, not in it
    const float PodiumRadius = 0.8f;
    static readonly Vector3 Origin = new Vector3(0f, -500f, 0f);
    static readonly Color TeamRed = new Color(0.9f, 0.18f, 0.18f);

    public RenderTexture Texture { get; private set; }

    // The card the slide is settling on. The roster uses this to follow a drag.
    public int TargetIndex { get { return Mathf.RoundToInt(target); } }

    GameObject maleBody, femaleBody, maleShirt, femaleShirt;
    Transform strip;
    // The team the cards are shown in: its kit on athletes without one, else its colours on the plain shirt and shorts
    public TeamDress dress = TeamDress.Plain("", TeamRed.r, TeamRed.g, TeamRed.b);
    List<AthleteSnapshot> looks = new List<AthleteSnapshot>();
    bool plusCard;                       // a plus card after the last athlete
    readonly Dictionary<int, GameObject> built = new Dictionary<int, GameObject>();
    float position;                      // the card at the front, as a fraction
    float target;                        // the card the slide is heading to

    int CardCount { get { return looks.Count + (plusCard ? 1 : 0); } }

    public void Build(GameObject maleModel, GameObject femaleModel, GameObject maleOutfit, GameObject femaleOutfit) {
        maleBody = maleModel;
        femaleBody = femaleModel;
        maleShirt = maleOutfit;
        femaleShirt = femaleOutfit;

        // As wide as the stage frames, so cropping to a frame cuts little off the top and bottom
        Texture = new RenderTexture(1280, 640, 16);
        Texture.antiAliasing = 2;

        strip = new GameObject("Stage Strip").transform;
        strip.SetParent(transform, false);
        strip.position = Origin;

        // A navy floor that fades into the backdrop, and a lit podium with a gold rim where the athlete in front stands.
        // The podium stays put while the cards slide past it.
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Stage Floor";
        floor.transform.SetParent(transform, false);
        floor.transform.position = Origin + new Vector3(0f, -0.05f, 2f);
        floor.transform.localScale = new Vector3(2f * Reach * Spacing + 6f, 0.1f, 12f);
        floor.GetComponent<Renderer>().sharedMaterial = Matte(new Color(0.02f, 0.05f, 0.13f));
        Destroy(floor.GetComponent<Collider>());

        var rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rim.name = "Podium Rim";
        rim.transform.SetParent(transform, false);
        rim.transform.position = Origin + new Vector3(0f, 0.02f, 0f);
        rim.transform.localScale = new Vector3(1.75f, 0.03f, 1.75f);
        rim.GetComponent<Renderer>().sharedMaterial = NetballGame.MakeMaterial(new Color(1f, 0.77f, 0.2f));
        Destroy(rim.GetComponent<Collider>());

        var podium = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        podium.name = "Podium";
        podium.transform.SetParent(transform, false);
        podium.transform.position = Origin + new Vector3(0f, 0.03f, 0f);
        podium.transform.localScale = new Vector3(1.6f, 0.04f, 1.6f);
        podium.GetComponent<Renderer>().sharedMaterial = Matte(new Color(0.1f, 0.26f, 0.6f));
        Destroy(podium.GetComponent<Collider>());

        var cameraGo = new GameObject("Stage Camera");
        cameraGo.transform.SetParent(transform, false);
        var cam = cameraGo.AddComponent<Camera>();
        cam.targetTexture = Texture;
        cam.clearFlags = CameraClearFlags.SolidColor;
        // The menu's navy, so the render sits in the stage frame without a seam
        cam.backgroundColor = new Color(0.03f, 0.1f, 0.23f);
        cam.fieldOfView = 28f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 60f;
        // Framed tight on the athlete in front, head to feet on the podium, at about chest height
        cameraGo.transform.position = Origin + new Vector3(0f, 1.55f, -4.5f);
        cameraGo.transform.LookAt(Origin + new Vector3(0f, 0.86f, 0f));

        var lightGo = new GameObject("Stage Light");
        lightGo.transform.SetParent(transform, false);
        lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 0.9f;

        // A warm spotlight from above the front, so the athlete in focus is the brightest thing on the stage
        var spotGo = new GameObject("Stage Spotlight");
        spotGo.transform.SetParent(transform, false);
        spotGo.transform.position = Origin + new Vector3(0f, 5.5f, -1.6f);
        spotGo.transform.LookAt(Origin + new Vector3(0f, 0.6f, 0f));
        var spot = spotGo.AddComponent<Light>();
        spot.type = LightType.Spot;
        spot.spotAngle = 38f;
        spot.range = 12f;
        spot.intensity = 3f;
        spot.shadows = LightShadows.None;   // a shadow from above the front lands behind the athlete as a giant figure
        spot.color = new Color(1f, 0.95f, 0.85f);
    }

    // Shows a new set of athletes, with the slide on `focus`. A plus card follows the last athlete when `withPlus` is set.
    public void Show(List<AthleteSnapshot> athletes, int focus, bool withPlus) {
        ClearBuilt();
        looks = athletes ?? new List<AthleteSnapshot>();
        plusCard = withPlus;
        target = Mathf.Clamp(focus, 0, Mathf.Max(0, CardCount - 1));
        position = target;
    }

    // Slides to a card
    public void Focus(int index) {
        target = Mathf.Clamp(index, 0, Mathf.Max(0, CardCount - 1));
    }

    // A drag: moving left brings the next card forward
    public void Slide(float pixels) {
        target = Mathf.Clamp(target - pixels / PixelsPerCard, 0f, Mathf.Max(0, CardCount - 1));
    }

    void Update() {
        if (strip == null) return;
        position = Mathf.Lerp(position, target, Time.unscaledDeltaTime * SlideSpeed);

        int first = Mathf.Max(0, Mathf.FloorToInt(position - Reach));
        int last = Mathf.Min(CardCount - 1, Mathf.CeilToInt(position + Reach));

        var stale = new List<int>();
        foreach (var pair in built) {
            if (pair.Key < first || pair.Key > last) stale.Add(pair.Key);
        }
        foreach (int key in stale) {
            Destroy(built[key]);
            built.Remove(key);
        }

        for (int i = first; i <= last; i++) {
            GameObject card;
            if (!built.TryGetValue(i, out card)) {
                card = BuildCard(i);
                built[i] = card;
            }
            Place(card.transform, i - position);
        }
    }

    // Each card moves along the row, turns a little, sinks back and fades as it leaves the front
    void Place(Transform card, float offset) {
        float distance = Mathf.Abs(offset);
        float fade = Mathf.Clamp01((Reach - distance) / 0.8f);
        float size = Mathf.Max(0.001f, (1f - 0.3f * distance / Reach) * fade);
        // Steps up onto the podium as the card reaches the front
        float lift = PodiumTop * Mathf.Clamp01(1f - distance * Spacing / PodiumRadius);
        card.localPosition = new Vector3(offset * Spacing, lift, -distance * DepthStep);
        card.localRotation = Quaternion.Euler(0f, -offset * TurnStep, 0f);
        card.localScale = Vector3.one * size;
    }

    GameObject BuildCard(int index) {
        var card = new GameObject("Card " + index);
        card.transform.SetParent(strip, false);
        if (index >= looks.Count) {
            Plus(card.transform);
            return card;
        }
        AthleteSnapshot look = dress.Dress(looks[index]);
        bool female = look.body == 1;
        GameObject body = female ? femaleBody : maleBody;
        GameObject outfit = female ? femaleShirt : maleShirt;
        Material kit = NetballGame.MakeMaterial(look.kit == Cosmetics.DefaultKit ? new Color(dress.topR, dress.topG, dress.topB) : KitColour(look.kit));
        Material skin = NetballGame.MakeMaterial(new Color(AthleteAppearance.SkinR(look.skinTone), AthleteAppearance.SkinG(look.skinTone), AthleteAppearance.SkinB(look.skinTone)));
        var model = AthleteLook.Build(card.transform, body, outfit, look, kit, skin, "Athlete " + index);
        // The models face +z, away from the stage camera, so each one is turned round to face the front
        model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        // No name tag on the stage: the athlete shows without their name
        AthleteLook.Style(model.transform, null, look, AthleteLook.ColourOf(kit), new Color(dress.bottomR, dress.bottomG, dress.bottomB));
        return card;
    }

    void Plus(Transform parent) {
        var plus = new GameObject("Plus");
        plus.transform.SetParent(parent, false);
        plus.transform.localPosition = new Vector3(0f, 1.0f, 0f);
        var text = plus.AddComponent<TextMesh>();
        text.text = "+";
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.characterSize = 0.1f;
        text.fontSize = 200;
        text.color = new Color(1f, 0.85f, 0.2f);
        text.font = NetballUI.DefaultFont();
        plus.GetComponent<MeshRenderer>().sharedMaterial = text.font.material;
    }

    void ClearBuilt() {
        foreach (var pair in built) Destroy(pair.Value);
        built.Clear();
    }

    TextMesh MakeLabel(Transform card) {
        var labelGo = new GameObject("Name Tag");
        labelGo.transform.SetParent(card, false);
        labelGo.transform.localPosition = new Vector3(0f, 2.35f, 0f);
        var label = labelGo.AddComponent<TextMesh>();
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.characterSize = 0.14f;
        label.fontSize = 64;
        label.font = NetballUI.DefaultFont();
        labelGo.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
        labelGo.SetActive(false);
        return label;
    }

    // No shine: a glossy floor picks up the sky's reflection and turns grey
    static Material Matte(Color colour) {
        var material = NetballGame.MakeMaterial(colour);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0f);
        if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 0f);
        if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0f);
        return material;
    }

    static Color KitColour(int kit) {
        ItemDef item;
        return Cosmetics.TryFind(kit, out item) ? new Color(item.r, item.g, item.b) : TeamRed;
    }
}

// The kit showcase: a male and a female teammate side by side in one kit, on a turntable in front of a clean light
// backdrop, turning all the way round. A drag turns them by hand, and they carry on turning after. Its own camera draws
// into a render texture for the shop's showcase screen. Built away from the team stage, so neither camera sees the other.
public class KitShowcase : MonoBehaviour {
    const float TurnSpeed = 28f;       // degrees a second, a slow full turn
    const float DragTurn = 0.45f;      // degrees per pixel dragged
    const float Apart = 0.48f;         // metres either side of the middle
    static readonly Vector3 Origin = new Vector3(100f, -540f, 0f);
    static readonly Color Backdrop = new Color(0.9f, 0.92f, 0.95f);

    public RenderTexture Texture { get; private set; }

    GameObject maleBody, femaleBody, maleShirt, femaleShirt;
    Transform turntable;
    readonly List<GameObject> built = new List<GameObject>();
    float angle;
    float holdUntil;   // a drag holds the turn for a moment, so it doesn't fight the hand
    Camera showCamera;
    readonly List<GameObject> lights = new List<GameObject>();

    public void Build(GameObject maleModel, GameObject femaleModel, GameObject maleOutfit, GameObject femaleOutfit) {
        maleBody = maleModel;
        femaleBody = femaleModel;
        maleShirt = maleOutfit;
        femaleShirt = femaleOutfit;

        Texture = new RenderTexture(1280, 584, 16);
        Texture.antiAliasing = 4;

        // A light floor that meets the backdrop, and a white turntable with a gold rim
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Showcase Floor";
        floor.transform.SetParent(transform, false);
        floor.transform.position = Origin + new Vector3(0f, -0.05f, 3f);
        floor.transform.localScale = new Vector3(20f, 0.1f, 14f);
        floor.GetComponent<Renderer>().sharedMaterial = Matte(new Color(0.84f, 0.87f, 0.91f));
        Destroy(floor.GetComponent<Collider>());

        var rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rim.name = "Turntable Rim";
        rim.transform.SetParent(transform, false);
        rim.transform.position = Origin + new Vector3(0f, 0.02f, 0f);
        rim.transform.localScale = new Vector3(2.25f, 0.03f, 2.25f);
        rim.GetComponent<Renderer>().sharedMaterial = NetballGame.MakeMaterial(new Color(1f, 0.77f, 0.2f));
        Destroy(rim.GetComponent<Collider>());

        turntable = new GameObject("Turntable").transform;
        turntable.SetParent(transform, false);
        turntable.position = Origin;

        var top = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        top.name = "Turntable Top";
        top.transform.SetParent(turntable, false);
        top.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        top.transform.localScale = new Vector3(2.1f, 0.04f, 2.1f);
        top.GetComponent<Renderer>().sharedMaterial = Matte(Color.white);
        Destroy(top.GetComponent<Collider>());

        var cameraGo = new GameObject("Showcase Camera");
        cameraGo.transform.SetParent(transform, false);
        var cam = cameraGo.AddComponent<Camera>();
        showCamera = cam;
        cam.targetTexture = Texture;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Backdrop;
        cam.fieldOfView = 26f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 40f;
        // Both teammates head to feet, a little from above, as on a product page
        cameraGo.transform.position = Origin + new Vector3(0f, 1.6f, -5.6f);
        cameraGo.transform.LookAt(Origin + new Vector3(0f, 0.92f, 0f));

        // Soft studio light: a key from the front left, a fill from the right, and a rim from behind
        AddLight("Key Light", Quaternion.Euler(35f, 30f, 0f), 1.0f, new Color(1f, 0.98f, 0.95f));
        AddLight("Fill Light", Quaternion.Euler(20f, -40f, 0f), 0.45f, new Color(0.9f, 0.94f, 1f));
        AddLight("Rim Light", Quaternion.Euler(30f, 180f, 0f), 0.6f, Color.white);
        SetLive(false);
    }

    void AddLight(string name, Quaternion rotation, float intensity, Color colour) {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.rotation = rotation;
        var light = go.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = colour;
        light.shadows = LightShadows.None;
        lights.Add(go);
    }

    // The showcase's camera and lights only run while its screen is up, so they light nothing else in the menu
    public void SetLive(bool on) {
        if (showCamera != null) showCamera.enabled = on;
        foreach (var go in lights) go.SetActive(on);
    }

    // Dresses the pair in a kit. They keep turning from where they were
    public void Show(int kitId) {
        foreach (var go in built) Destroy(go);
        built.Clear();
        for (int body = 0; body < 2; body++) {
            var look = AthleteSnapshot.Empty();
            look.present = true;
            look.name = "";
            look.body = body;
            look.skinTone = body == 0 ? 3 : 2;
            look.hairStyle = 1;
            look.hairColour = body == 0 ? 0 : 1;
            look.kit = kitId;
            look.items = new[] { kitId };
            var holder = new GameObject(body == 0 ? "Male" : "Female");
            holder.transform.SetParent(turntable, false);
            holder.transform.localPosition = new Vector3(body == 0 ? -Apart : Apart, 0.05f, 0f);
            // The models face +z, away from the camera, so each is turned round to face the front
            holder.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            Material kit = NetballGame.MakeMaterial(Color.white);
            Material skin = NetballGame.MakeMaterial(new Color(AthleteAppearance.SkinR(look.skinTone), AthleteAppearance.SkinG(look.skinTone), AthleteAppearance.SkinB(look.skinTone)));
            var model = AthleteLook.Build(holder.transform, body == 1 ? femaleBody : maleBody, body == 1 ? femaleShirt : maleShirt, look, kit, skin, "Showcase " + holder.name);
            AthleteLook.Style(model.transform, null, look, Color.white);
            built.Add(holder);
        }
    }

    // A drag turns the pair by hand
    public void Turn(float pixels) {
        angle -= pixels * DragTurn;
        holdUntil = Time.unscaledTime + 1.2f;
    }

    void Update() {
        if (turntable == null) return;
        if (Time.unscaledTime >= holdUntil) angle += TurnSpeed * Time.unscaledDeltaTime;
        turntable.localRotation = Quaternion.Euler(0f, angle, 0f);
    }

    static Material Matte(Color colour) {
        var material = NetballGame.MakeMaterial(colour);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0f);
        if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0f);
        return material;
    }
}

// Dragging the showcase image turns the pair
public class ShowcaseDrag : MonoBehaviour, IDragHandler {
    public KitShowcase showcase;

    public void OnDrag(PointerEventData eventData) {
        if (showcase != null) showcase.Turn(eventData.delta.x);
    }
}
