using UnityEngine;
using UnityEngine.Rendering;

// A soft round shadow on the court straight under the ball, so you can tell where the ball is over the court while it's in
// the air (the sun's shadow falls off to one side, and the phone build has none). It grows and fades as the ball rises.
// One quad, one small texture made at start, one draw call. Looks only.
public class BallShadow : MonoBehaviour {
    const float FloorY = 0.006f;        // just above the court lines
    const float Size = 0.42f;           // metres across with the ball on the floor
    const float MaxAlpha = 0.5f;
    const float FadeHeight = 6.5f;      // gone by this height (shots peak around 4 m)

    static Texture2D blob;
    static Material shared;

    Transform shadow;
    Material material;
    float shownAlpha = -1f;

    void Start() {
        var go = new GameObject("Ball Shadow");
        shadow = go.transform;
        go.AddComponent<MeshFilter>().sharedMesh = Quad();
        var view = go.AddComponent<MeshRenderer>();
        if (shared == null) {
            // Sprites/Default is always in the build and blends, unlit
            shared = new Material(Shader.Find("Sprites/Default")) { name = "Ball Shadow", mainTexture = Blob() };
            shared.renderQueue = 2990;   // before the other see-through things, after the court
        }
        material = new Material(shared);
        view.sharedMaterial = material;
        view.shadowCastingMode = ShadowCastingMode.Off;
        view.receiveShadows = false;
        view.lightProbeUsage = LightProbeUsage.Off;
        view.reflectionProbeUsage = ReflectionProbeUsage.Off;
        view.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        LateUpdate();
    }

    void LateUpdate() {
        if (shadow == null) return;
        Vector3 p = transform.position;
        float height = Mathf.Max(0f, p.y - NetballRules.BallRadius);
        float t = Mathf.Clamp01(height / FadeHeight);
        shadow.position = new Vector3(p.x, FloorY, p.z);
        shadow.localScale = Vector3.one * Size * (1f + t * 1.2f);
        float alpha = MaxAlpha * (1f - t);
        if (Mathf.Abs(alpha - shownAlpha) > 0.01f) {
            shownAlpha = alpha;
            material.color = new Color(0f, 0f, 0f, alpha);
        }
    }

    void OnDisable() {
        if (shadow != null) shadow.gameObject.SetActive(false);
    }

    void OnEnable() {
        if (shadow != null) shadow.gameObject.SetActive(true);
    }

    void OnDestroy() {
        if (shadow != null) Destroy(shadow.gameObject);
        if (material != null) Destroy(material);
    }

    static Mesh quad;

    // Flat on the floor, facing up, one metre across
    static Mesh Quad() {
        if (quad != null) return quad;
        quad = new Mesh { name = "Ball Shadow" };
        quad.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
        quad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        quad.RecalculateBounds();
        quad.UploadMeshData(true);
        return quad;
    }

    // A white disc that fades out to the edge; the material's colour makes it black and sets how dark
    static Texture2D Blob() {
        if (blob != null) return blob;
        const int n = 32;
        blob = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "Ball Shadow", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++) {
            for (int x = 0; x < n; x++) {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * (3f - 2f * a);   // soft edge
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        blob.SetPixels32(pixels);
        blob.Apply(true, true);
        return blob;
    }
}
