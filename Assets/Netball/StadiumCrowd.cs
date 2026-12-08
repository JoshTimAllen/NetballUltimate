using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The crowd in the stands: a flat card on most seats, each showing one of the people in the crowd atlas (Netball/Crowd/Crowd
// Atlas.png: the game's own APS2 characters in everyday clothes, rendered once in the editor by Netball > Crowd > Render
// Atlas, in four poses: seated, seated cheer, and two frames of a standing cheer). No character meshes, skinning or Animators run for the crowd: every person is 4 vertices, and the whole crowd is
// one mesh, one material and one draw call. Built for phones:
//  - each card is cut to the outline of its pose (cropped from its atlas cell), so the GPU tests as few empty pixels as it can
//  - the mesh doesn't change while the crowd sits; in a cheer only the standing cards move, at most 20 times a second, and
//    not at all while no camera can see the stands
//  - unlit, cut out, no shadows cast or received; the atlas is mipmapped
// They stand up and jump for a goal, as the teams line up and at full time, flipping between the two frames of their cheer,
// and those who stay seated cheer from their seats. The seats were read from the arena's seat
// cards into `seats` in the editor, so nothing is looked for at runtime. Looks only: the match never reads it.
public class StadiumCrowd : MonoBehaviour {
    public Material material;
    [Tooltip("One per seat: where the person's feet go")]
    public Vector3[] seats = new Vector3[0];
    public int people = 32;            // people in the atlas
    public int columns = 16;           // the atlas grid: each pose takes people/columns rows, one pose after another
    public int rows = 8;
    [Range(0f, 1f)] public float filled = 0.85f;
    public Vector2 cardSize = new Vector2(1.1f, 2.2f);   // metres: one whole atlas cell
    [Tooltip("For each pose (seated, seated cheer, cheer A, cheer B), the part of a cell anyone fills (0-1 across from the left, " +
             "up from the feet). Written by Netball > Crowd > Render Atlas")]
    public Rect[] crops = {
        new Rect(0.2f, 0f, 0.6f, 0.66f), new Rect(0.15f, 0f, 0.7f, 0.85f), new Rect(0.15f, 0f, 0.7f, 1f), new Rect(0.15f, 0f, 0.7f, 1f),
    };
    public int seed = 7;

    const float GoalCheer = 4f, LineUpCheer = 3f, FullTimeCheer = 7f;   // seconds the crowd stays up
    const int Sit = 0, SitCheer = 1, CheerA = 2, CheerB = 3;
    const float StandBeat = 2.4f, SeatBeat = 1.7f;   // flips a second between a cheer's two frames, standing and seated
    // Shows the crowd's own cost in the Profiler (and costs nothing when the Profiler isn't recording)
    static readonly Unity.Profiling.ProfilerMarker AnimateMarker = new Unity.Profiling.ProfilerMarker("StadiumCrowd.Animate");
    const float UpdateEvery = 0.05f;   // the jumping moves 20 times a second at most
    const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;

    Mesh mesh;
    MeshRenderer view;
    Vector3[] vertices;
    Vector2[] uvs;
    Vector3[] feet;          // each card's bottom middle
    Vector3[] across;        // each card's right as the viewer sees it, one metre long
    int[] person;            // which person each card shows
    bool[] mirrored;         // shown flipped left to right, so half the crowd cheers with the other hand
    float[] beat;            // each card's place in the jump, 0-1
    bool[] standing;         // up for this cheer
    bool[] seatCheer;        // cheering from their seat
    sbyte[] fan;             // whose fan each person is: 0 red, 1 green, -1 neither. Fans sit in clumps, like supporters' sections
    float cheerStart, cheerEnd, nextUpdate;
    bool cheering;
    NetballMatch match;
    NetballMatch.Cutscene lastCutscene = NetballMatch.Cutscene.None;
    bool wasFullTime;
    int redSeen, greenSeen;

    const float FanSection = 7f;        // metres: seats in the same block of the stand lean to the same team
    const float SectionLoyalty = 0.7f;  // share of a section that follows its team; the rest are the other team's or neutral
    const float NeutralShare = 0.2f;

    void Awake() {
        Build();
    }

    // The match whose goals the crowd cheers. A goal is seen from the score, so a guest's crowd cheers the same goals
    public void Setup(NetballMatch m) {
        match = m;
        if (match != null) {
            redSeen = match.RedScore;
            greenSeen = match.GreenScore;
        }
    }

    void OnDestroy() {
        if (mesh != null) Destroy(mesh);
    }

    // An interception or a block brings that team's fans up for a moment, unless a bigger cheer is already on
    public void WatchMoments(PlayMoments moments) {
        moments.Intercepted += by => { if (by != null) Rise(by.side); };
        moments.BlockedBy += Rise;
    }

    void Rise(TeamSide side) {
        if (!cheering) CheerFor(side, 0.35f, 0.5f, 1.8f);
    }

    void Update() {
        if (match != null) {
            if (match.CurrentCutscene != lastCutscene) {
                lastCutscene = match.CurrentCutscene;
                if (lastCutscene == NetballMatch.Cutscene.LineUp) Cheer(0.45f, 0.4f, LineUpCheer);
            }
            // A goal: the scoring team's fans are up, the neutrals half as keen, the other team's fans stay in their seats
            if (match.RedScore > redSeen) CheerFor(TeamSide.Red, 0.85f, 0.7f, GoalCheer);
            else if (match.GreenScore > greenSeen) CheerFor(TeamSide.Green, 0.85f, 0.7f, GoalCheer);
            redSeen = match.RedScore;
            greenSeen = match.GreenScore;

            // Full time: the winners' fans celebrate, the losers' mostly applaud from their seats. A draw gets a cheer from all
            bool fullTime = match.CurrentPhase == NetballMatch.Phase.FullTime;
            if (fullTime && !wasFullTime) {
                if (match.RedScore == match.GreenScore) Cheer(0.5f, 0.6f, FullTimeCheer);
                else CheerFor(match.RedScore > match.GreenScore ? TeamSide.Red : TeamSide.Green, 0.95f, 0.85f, FullTimeCheer, 0.1f, 0.5f);
            }
            wasFullTime = fullTime;
        }
        if (cheering) {
            using (AnimateMarker.Auto()) Animate();
        }
    }

    // Most seats get a person, the same ones every match, each a little forward or back so neighbours never fight over the
    // same pixels
    void Build() {
        if (material == null || seats == null || seats.Length == 0 || people <= 0) {
            enabled = false;
            return;
        }
        var rng = new System.Random(seed);
        var cardFeet = new List<Vector3>();
        var cardAcross = new List<Vector3>();
        var who = new List<int>();
        var flip = new List<bool>();
        foreach (var seat in seats) {
            if (rng.NextDouble() >= filled) continue;
            Vector3 facing = FacingFrom(seat);
            cardFeet.Add(seat + facing * (0.1f + (float)rng.NextDouble() * 0.06f));
            // The viewer looks back at the card, so their right is the person's left
            cardAcross.Add(Vector3.Cross(Vector3.up, -facing).normalized);
            who.Add(rng.Next(people));
            flip.Add(rng.NextDouble() < 0.5);
        }
        int n = cardFeet.Count;
        feet = cardFeet.ToArray();
        across = cardAcross.ToArray();
        person = who.ToArray();
        mirrored = flip.ToArray();
        beat = new float[n];
        standing = new bool[n];
        seatCheer = new bool[n];
        fan = new sbyte[n];
        for (int c = 0; c < n; c++) {
            // Each block of the stand leans to one team, picked from the block's position so it is the same every match
            Vector3 f = feet[c];
            int section = Mathf.FloorToInt(f.x / FanSection) * 7919 + Mathf.FloorToInt(f.z / FanSection) * 104729;
            int lean = (int)((uint)(section * 2654435761u) >> 31);
            double r = rng.NextDouble();
            fan[c] = (sbyte)(r < NeutralShare ? -1 : r < NeutralShare + (1 - NeutralShare) * SectionLoyalty ? lean : 1 - lean);
        }
        vertices = new Vector3[n * 4];
        uvs = new Vector2[n * 4];
        var triangles = new int[n * 6];
        for (int c = 0; c < n; c++) {
            int v = c * 4;
            triangles[c * 6] = v;
            triangles[c * 6 + 1] = v + 1;
            triangles[c * 6 + 2] = v + 2;
            triangles[c * 6 + 3] = v;
            triangles[c * 6 + 4] = v + 2;
            triangles[c * 6 + 5] = v + 3;
            beat[c] = (float)rng.NextDouble();
            SetCard(c, Sit, 0f);
        }

        mesh = new Mesh { name = "Stadium Crowd" };
        mesh.indexFormat = vertices.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.MarkDynamic();
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        var bounds = mesh.bounds;
        bounds.Expand(new Vector3(1f, 2f, 1f));   // room to stand up and jump, so the bounds never change
        mesh.bounds = bounds;

        var filter = GetComponent<MeshFilter>();
        if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        view = GetComponent<MeshRenderer>();
        if (view == null) view = gameObject.AddComponent<MeshRenderer>();
        view.sharedMaterial = material;
        view.shadowCastingMode = ShadowCastingMode.Off;
        view.receiveShadows = false;
        view.lightProbeUsage = LightProbeUsage.Off;
        view.reflectionProbeUsage = ReflectionProbeUsage.Off;
        view.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        transform.localScale = Vector3.one;
    }

    // People face the court: straight across from the long sides, straight up the court from the ends
    static Vector3 FacingFrom(Vector3 seat) {
        var target = new Vector3(Mathf.Clamp(seat.x, -13f, 13f), seat.y, Mathf.Clamp(seat.z, -5f, 5f));
        Vector3 facing = target - seat;
        facing.y = 0f;
        if (facing.sqrMagnitude < 0.01f) facing = new Vector3(-seat.x, 0f, -seat.z);
        return facing.sqrMagnitude > 0.0001f ? facing.normalized : Vector3.forward;
    }

    Rect Crop(int pose) {
        return crops != null && pose < crops.Length ? crops[pose] : new Rect(0f, 0f, 1f, 1f);
    }

    // A card's corners and atlas corners: its person in a pose, cut to that pose's outline, lifted for a jump
    void SetCard(int card, int pose, float lift) {
        Rect crop = Crop(pose);
        bool flip = mirrored != null && mirrored[card];
        // A flipped card covers the mirror image of the outline
        float left = ((flip ? 1f - crop.xMax : crop.xMin) - 0.5f) * cardSize.x, right = ((flip ? 1f - crop.xMin : crop.xMax) - 0.5f) * cardSize.x;
        float bottom = crop.yMin * cardSize.y + lift, top = crop.yMax * cardSize.y + lift;
        Vector3 f = feet[card], a = across[card];
        int v = card * 4;
        vertices[v] = f + a * left + new Vector3(0f, bottom, 0f);
        vertices[v + 1] = f + a * left + new Vector3(0f, top, 0f);
        vertices[v + 2] = f + a * right + new Vector3(0f, top, 0f);
        vertices[v + 3] = f + a * right + new Vector3(0f, bottom, 0f);

        int perRow = Mathf.Max(1, columns);
        int p = person[card];
        int row = p / perRow + pose * ((people + perRow - 1) / perRow);
        float cw = 1f / perRow, ch = 1f / Mathf.Max(1, rows);
        float u0 = (p % perRow) * cw, v0 = 1f - (row + 1) * ch;
        float uL = u0 + (flip ? crop.xMax : crop.xMin) * cw, uR = u0 + (flip ? crop.xMin : crop.xMax) * cw;
        uvs[v] = new Vector2(uL, v0 + crop.yMin * ch);
        uvs[v + 1] = new Vector2(uL, v0 + crop.yMax * ch);
        uvs[v + 2] = new Vector2(uR, v0 + crop.yMax * ch);
        uvs[v + 3] = new Vector2(uR, v0 + crop.yMin * ch);
    }

    // share of the crowd stands up and cheers for this many seconds, and seated of the rest cheer from their seats
    void Cheer(float share, float seated, float seconds) {
        Cheer(c => share, c => seated, seconds);
    }

    // A cheer for one team: its fans at share/seated, the neutrals at half that, and the other team's fans at rivalShare
    // standing and rivalSeated in their seats (none by default: they don't cheer the other team's goal)
    void CheerFor(TeamSide side, float share, float seated, float seconds, float rivalShare = 0f, float rivalSeated = 0f) {
        int team = side == TeamSide.Red ? 0 : 1;
        Cheer(c => fan[c] == team ? share : fan[c] < 0 ? share * 0.5f : rivalShare,
              c => fan[c] == team ? seated : fan[c] < 0 ? seated * 0.5f : rivalSeated, seconds);
    }

    void Cheer(System.Func<int, float> share, System.Func<int, float> seated, float seconds) {
        if (mesh == null) return;
        var rng = new System.Random(Mathf.RoundToInt(Time.time * 1000f));
        for (int c = 0; c < person.Length; c++) {
            standing[c] = rng.NextDouble() < share(c);
            seatCheer[c] = !standing[c] && rng.NextDouble() < seated(c);
            SetCard(c, standing[c] ? CheerA : seatCheer[c] ? SitCheer : Sit, 0f);
        }
        Upload(true);
        cheerStart = Time.time;
        cheerEnd = Time.time + seconds;
        nextUpdate = 0f;
        cheering = true;
    }

    // Those standing jump and flip between their cheer's two frames, each on their own beat and lower as the cheer dies
    // down; those cheering seated flip between sitting and their seated cheer. Then everyone sits again
    void Animate() {
        float now = Time.time;
        if (now >= cheerEnd) {
            cheering = false;
            for (int c = 0; c < person.Length; c++) {
                standing[c] = seatCheer[c] = false;
                SetCard(c, Sit, 0f);
            }
            Upload(true);
            return;
        }
        if (now < nextUpdate || (view != null && !view.isVisible)) return;
        nextUpdate = now + UpdateEvery;

        float t = now - cheerStart;
        float fade = Mathf.Clamp01((cheerEnd - now) / 1.5f);
        for (int c = 0; c < person.Length; c++) {
            if (standing[c]) {
                float jump = Mathf.Max(0f, Mathf.Sin((t * 1.7f + beat[c]) * Mathf.PI * 2f)) * 0.22f * fade;
                bool second = Mathf.Repeat(t * StandBeat + beat[c], 1f) > 0.5f;
                SetCard(c, second ? CheerB : CheerA, jump);
            } else if (seatCheer[c]) {
                // Settling back down for the last half second
                bool up = now < cheerEnd - 0.5f && Mathf.Repeat(t * SeatBeat + beat[c], 1f) < 0.6f;
                SetCard(c, up ? SitCheer : Sit, 0f);
            }
        }
        Upload(true);
    }

    void Upload(bool withUVs) {
        mesh.SetVertices(vertices, 0, vertices.Length, Quiet);
        if (withUVs) mesh.SetUVs(0, uvs, 0, uvs.Length, Quiet);
    }
}
