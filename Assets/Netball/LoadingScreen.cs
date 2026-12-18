using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// The loading screen: a full-screen picture of the game, a bar and a percentage. It covers a scene change from start to finish:
// the scene loading in the background (an async load) and, for a match, what the scene builds when it starts, which is the
// court and the athletes (the baking of their bodies is in there, see CharacterBakeCache). The bar only reaches 100% when
// all of that has finished, and the screen goes away then.
//
// The objects are in the prefab Resources/UI/Loading Screen (Netball > Build Loading Screen makes it). This script finds them by
// name and holds the logic only.
public class LoadingScreen : MonoBehaviour {
    // The scene loading takes this share of the bar when the scene then builds a match. Without a build it takes all of it.
    const float SceneShare = 0.3f;
    const float PhotoSeconds = 3.5f;
    const float FadeSeconds = 0.3f;
    const float BarSpeed = 1.6f;      // the bar's most per second, so it fills smoothly even when the work jumps
    const float GiveUpSeconds = 45f;  // a scene that never reports ready is shown anyway, with a warning

    public Sprite[] photos;           // screenshots of the game, set in the prefab
    public string[] tips;

    static LoadingScreen instance;
    CanvasGroup group;
    Image photoA, photoB, fill;
    Text percent, status, tip;

    float target;                     // how far the work is, 0 to 1
    float shown;                      // how far the bar is
    bool visible;
    bool sceneReady;                  // the scene's own Start has finished
    int photo;

    public static bool Showing { get { return instance != null && instance.visible; } }
    public static float Progress { get { return instance != null ? instance.shown : 0f; } }

    // The scene is loaded and its Start has run (NetballGame says so when the match is built, or waiting in a lobby)
    public static void SceneReady() {
        if (instance != null) instance.sceneReady = true;
    }

    // How far the match build has got, 0 to 1, and what it's doing. Only counts while a match scene is loading
    public static void Building(float done, string what) {
        if (instance == null || !instance.visible) return;
        instance.target = Mathf.Max(instance.target, SceneShare + Mathf.Clamp01(done) * (1f - SceneShare));
        instance.status.text = what;
    }

    // Loads a scene behind the loading screen. buildsMatch: the scene reports its build through Building and SceneReady.
    public static void Load(string scene, bool buildsMatch) {
        if (instance == null) {
            var prefab = Resources.Load<GameObject>("UI/Loading Screen");
            if (prefab == null) {
                // Without the prefab the scene still loads, just with no screen
                Debug.LogWarning("[Loading] no Loading Screen prefab in Resources/UI. Netball > Build Loading Screen makes it");
                SceneManager.LoadScene(scene);
                return;
            }
            var go = Instantiate(prefab);
            go.name = "Loading Screen";
            DontDestroyOnLoad(go);
            instance = go.GetComponent<LoadingScreen>();
            instance.Find();
        }
        if (instance.visible) return;   // already loading
        instance.gameObject.SetActive(true);
        instance.StartCoroutine(instance.Run(scene, buildsMatch));
    }

    void Find() {
        group = GetComponent<CanvasGroup>();
        photoA = transform.Find("Photo A").GetComponent<Image>();
        photoB = transform.Find("Photo B").GetComponent<Image>();
        fill = transform.Find("Bar/Fill").GetComponent<Image>();
        percent = transform.Find("Percent").GetComponent<Text>();
        status = transform.Find("Status").GetComponent<Text>();
        tip = transform.Find("Tip").GetComponent<Text>();
    }

    IEnumerator Run(string scene, bool buildsMatch) {
        visible = true;
        float started = Time.realtimeSinceStartup;
        sceneReady = false;
        target = 0f;
        shown = 0f;
        photo = Random.Range(0, Mathf.Max(1, photos != null ? photos.Length : 1));
        ShowPhotos(true);
        tip.text = tips != null && tips.Length > 0 ? tips[Random.Range(0, tips.Length)] : "";
        status.text = "LOADING";
        Draw();
        gameObject.SetActive(true);
        group.alpha = 1f;
        StartCoroutine(Photos());
        StartCoroutine(Bar());

        // A frame to draw the screen before the load starts
        yield return null;

        // The ad goes over this screen. Going to the menu it waits until the scene being left is gone, so a Wi-Fi match's
        // other player isn't held up; going anywhere else it plays first, so the match doesn't start behind it
        bool toMenu = scene == GameSession.MenuScene;
        if (!toMenu) yield return Ad();

        var load = SceneManager.LoadSceneAsync(scene);
        load.allowSceneActivation = false;
        float sceneEnd = buildsMatch ? SceneShare : 0.95f;
        while (load.progress < 0.9f) {
            target = Mathf.Max(target, load.progress / 0.9f * sceneEnd);
            yield return null;
        }
        target = Mathf.Max(target, sceneEnd);
        status.text = buildsMatch ? "BUILDING THE MATCH" : "STARTING";
        load.allowSceneActivation = true;
        while (!load.isDone) yield return null;

        // The new scene's Start runs on its first frame. A match scene then builds, a frame at a time, and says when it's done
        float waited = 0f;
        yield return null;
        if (buildsMatch) {
            while (!sceneReady && waited < GiveUpSeconds) {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!sceneReady) Debug.LogWarning("[Loading] the match scene didn't report it was ready, showing it anyway");
        }

        if (toMenu) yield return Ad();

        status.text = "READY";
        target = 1f;
        while (shown < 1f) yield return null;
        yield return new WaitForSecondsRealtime(0.15f);

        for (float t = 0f; t < FadeSeconds; t += Time.unscaledDeltaTime) {
            group.alpha = 1f - t / FadeSeconds;
            yield return null;
        }
        visible = false;
        gameObject.SetActive(false);
        GameAnalytics.Log("loading_done", ("scene", scene), ("seconds", Time.realtimeSinceStartup - started));
        Debug.Log("[Loading] " + scene + " loaded in " + (Time.realtimeSinceStartup - started).ToString("F2") + " s");
    }

    // Plays the loading ad if one is ready, and waits until it closes
    IEnumerator Ad() {
        bool done = false;
        group.blocksRaycasts = false;   // the editor's stand-in ad is drawn by Unity and needs its taps
        AdService.WhileLoading(() => done = true);
        while (!done) yield return null;
        group.blocksRaycasts = true;
    }

    // The bar follows the work at a steady speed, so it never jumps and only reads 100% once target is 1
    IEnumerator Bar() {
        while (visible) {
            shown = Mathf.MoveTowards(shown, target, BarSpeed * Time.unscaledDeltaTime);
            Draw();
            yield return null;
        }
    }

    void Draw() {
        // The fill is a plain image stretched over the bar; its right edge follows the work
        fill.rectTransform.anchorMax = new Vector2(shown, 1f);
        // Never reads 100 until the bar is full, so a rounded 99.6 shows as 99
        percent.text = (shown >= 1f ? 100 : Mathf.Min(99, Mathf.FloorToInt(shown * 100f))) + "%";
    }

    // Two pictures cross-fade, one after the other
    IEnumerator Photos() {
        if (photos == null || photos.Length == 0) yield break;
        photoA.sprite = photos[photo % photos.Length];
        while (visible) {
            yield return new WaitForSecondsRealtime(PhotoSeconds);
            if (!visible) yield break;
            photo++;
            photoB.sprite = photos[photo % photos.Length];
            for (float t = 0f; t < 0.8f && visible; t += Time.unscaledDeltaTime) {
                photoB.color = new Color(1f, 1f, 1f, t / 0.8f);
                yield return null;
            }
            photoA.sprite = photoB.sprite;
            photoB.color = new Color(1f, 1f, 1f, 0f);
        }
    }

    void ShowPhotos(bool on) {
        photoA.enabled = on && photos != null && photos.Length > 0;
        photoB.color = new Color(1f, 1f, 1f, 0f);
    }
}
