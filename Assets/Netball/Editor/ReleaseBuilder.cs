using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Release builds for the store: applies the size-saving player settings, the app icon and splash logo,
// builds the Android player and writes a size report next to it.
//
// Netball > Release > ... in the menu. The same commands also run when a line such as "apk" is written to
// Temp/netball_release.trigger, so a build can be started without clicking (progress goes to Temp/netball_release.log).
[InitializeOnLoad]
public static class ReleaseBuilder {
    const string TriggerPath = "Temp/netball_release.trigger";
    const string LogPath = "Temp/netball_release.log";
    const string OutDir = "Builds/Release";
    const string BrandingDir = "Assets/Netball/Branding";

    static double nextPoll;

    static ReleaseBuilder() {
        EditorApplication.update += Poll;
    }

    static void Poll() {
        ScreenshotTour.Tick();
        VideoTour.Tick();
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 1.0;
        if (!File.Exists(TriggerPath)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        string cmd = File.ReadAllText(TriggerPath).Trim().ToLowerInvariant();
        File.Delete(TriggerPath);
        try {
            Run(cmd);
        } catch (Exception e) {
            Log("ERROR " + e);
        }
    }

    static void Run(string cmd) {
        Log("command: " + cmd);
        if (cmd.StartsWith("video")) {
            VideoTour.Command(cmd);
            return;
        }
        if (cmd.StartsWith("shots-vs")) {
            ScreenshotTour.BeginVs(cmd);
            return;
        }
        switch (cmd) {
            case "apply": ApplyReleaseSettings(); break;
            case "report-last": ReportLastBuild(); break;
            case "apk": BuildApk(); break;
            case "apk-dev": BuildApk(true); break;
            case "aab": BuildAab(); break;
            case "shots": ScreenshotTour.Begin(false); break;
            case "shots-play": ScreenshotTour.Begin(true); break;
            case "shots-jam": ScreenshotTour.Begin(true, "JAMAICA", "AUSTRALIA"); break;
            case "shots-jam-clean": ScreenshotTour.Begin(true, "JAMAICA", "AUSTRALIA", true); break;
            case "shots-menu": ScreenshotTour.BeginMenus(); break;
            case "gameview-16x9": GameViewSize.Set(2560, 1440); break;
            case "gameview-restore": GameViewSize.Restore(); break;
            case "gameview-list": GameViewSize.List(); break;
            case "gameview-phone": GameViewSize.Set(2960, 1440); break;   // the phone size the project was set to
            case "athlete-heads": AthleteBodies.FixHeads(); break;
            case "athlete-lod 0": AthleteBodies.SetLod(0); break;
            case "athlete-lod 1": AthleteBodies.SetLod(1); break;
            case "athlete-lod 2": AthleteBodies.SetLod(2); break;
            case "athlete-lod 3": AthleteBodies.SetLod(3); break;
            case "quit": EditorApplication.Exit(0); break;
            default: Log("unknown command"); break;
        }
    }

    public static void Log(string line) {
        Debug.Log("[Release] " + line);
        File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss") + " " + line + Environment.NewLine);
    }

    // =========================================================
    //  MENU
    // =========================================================

    [MenuItem("Netball/Release/Apply Release Settings")]
    static void MenuApply() { ApplyReleaseSettings(); }

    [MenuItem("Netball/Release/Build Store Bundle (AAB)")]
    static void MenuAab() { BuildAab(); }

    [MenuItem("Netball/Release/Build Test APK")]
    static void MenuApk() { BuildApk(); }

    [MenuItem("Netball/Release/Build Phone Test APK (Development, Test Ads)")]
    static void MenuApkDev() { BuildApk(true); }

    [MenuItem("Netball/Release/Take Store Screenshots (Jamaica vs Australia)")]
    static void MenuShots() { ScreenshotTour.Begin(true, "JAMAICA", "AUSTRALIA"); }

    // =========================================================
    //  SETTINGS
    // =========================================================

    public static void ApplyReleaseSettings() {
        var android = NamedBuildTarget.Android;

        // 64-bit ARM only. Every phone Google Play serves a 64-bit build to has it, and dropping 32-bit ARM halves the native code
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.buildApkPerCpuArchitecture = false;   // one APK file, not a folder of per-CPU ones
        PlayerSettings.SetIl2CppCodeGeneration(android, Il2CppCodeGeneration.OptimizeSize);
        PlayerSettings.SetIl2CppCompilerConfiguration(android, Il2CppCompilerConfiguration.Release);
        PlayerSettings.stripEngineCode = true;
        PlayerSettings.stripUnusedMeshComponents = true;
        PlayerSettings.mipStripping = true;

        // Store version: kept as set in Player Settings (Version, Android Bundle Version Code, iOS Build), only filled in when empty.
        // Raise all three for every store release; the stores reject a version code or build number they've already had.
        if (string.IsNullOrEmpty(PlayerSettings.bundleVersion)) PlayerSettings.bundleVersion = "1.0.0";
        if (PlayerSettings.Android.bundleVersionCode < 1) PlayerSettings.Android.bundleVersionCode = 1;

        // ASTC textures. No global size cap: the UI sprites keep their full size, and the big art is capped per folder (ShrinkTextures)
        EditorUserBuildSettings.overrideMaxTextureSize = 0;
        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
        EditorUserBuildSettings.development = false;

        ShrinkTextures();
        ApplyBranding();
        AssetDatabase.SaveAssets();
        Log("release settings applied: IL2CPP ARM64, OptimizeSize, version " +
            PlayerSettings.bundleVersion + " (" + PlayerSettings.Android.bundleVersionCode + ")");
    }

    // Android-only size caps for the art that is far bigger than a phone screen shows. The source files and the PC sizes don't change.
    // Stadium (MarpaStudio): 2048 maps, seen from the court. Colour, normal and emission maps 1024, the rest (AO, height, metal) 512.
    // The ball: 1024. APS2's outfit icons are only for its editor window: 128.
    static void ShrinkTextures() {
        int changed = 0;
        AssetDatabase.StartAssetEditing();
        try {
            changed += CapFolder("Assets/MarpaStudio/Textures", path => {
                string n = Path.GetFileNameWithoutExtension(path);
                return n.EndsWith("_Albedo") || n.EndsWith("_Normal") || n.EndsWith("_Emissive") ? 1024 : 512;
            });
            changed += CapFolder("Assets/Resources/Ball", path => 1024);
            changed += CapFolder("Assets/AdvancedPeopleSystem2/Sprites/MaleOutfitIcons", path => 128);
            changed += CapFolder("Assets/AdvancedPeopleSystem2/Sprites/FemaleOutfitIcons", path => 128);
        } finally {
            AssetDatabase.StopAssetEditing();
        }
        Log("android texture caps: " + changed + " textures changed");
    }

    static int CapFolder(string folder, Func<string, int> maxSizeFor) {
        if (!AssetDatabase.IsValidFolder(folder)) return 0;
        int changed = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder })) {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;
            int size = maxSizeFor(path);
            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            if (android.overridden && android.maxTextureSize == size) continue;
            android.overridden = true;
            android.maxTextureSize = size;
            android.format = TextureImporterFormat.Automatic;
            android.textureCompression = TextureImporterCompression.Compressed;
            importer.SetPlatformTextureSettings(android);
            importer.SaveAndReimport();
            changed++;
        }
        return changed;
    }

    // App icon (legacy, round and adaptive) and the splash screen logo, from the Netball Ultimate logo
    static void ApplyBranding() {
        Texture2D icon = ImportIcon(BrandingDir + "/AppIcon.png");
        Texture2D fg = ImportIcon(BrandingDir + "/AppIconForeground.png");
        Texture2D bg = ImportIcon(BrandingDir + "/AppIconBackground.png");
        Sprite splash = ImportSprite(BrandingDir + "/SplashLogo.png");
        if (icon == null || fg == null || bg == null || splash == null) {
            Log("branding images missing in " + BrandingDir);
            return;
        }

        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
        var android = NamedBuildTarget.Android;
        foreach (PlatformIconKind kind in PlayerSettings.GetSupportedIconKinds(android)) {
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(android, kind);
            foreach (PlatformIcon platformIcon in icons) {
                if (platformIcon.maxLayerCount >= 2) platformIcon.SetTextures(bg, fg);   // adaptive: background, foreground
                else platformIcon.SetTexture(icon);
            }
            PlayerSettings.SetPlatformIcons(android, kind, icons);
        }

        PlayerSettings.SplashScreen.show = true;
        PlayerSettings.SplashScreen.backgroundColor = new Color32(7, 26, 58, 255);
        PlayerSettings.SplashScreen.unityLogoStyle = PlayerSettings.SplashScreen.UnityLogoStyle.LightOnDark;
        PlayerSettings.SplashScreen.drawMode = PlayerSettings.SplashScreen.DrawMode.UnityLogoBelow;
        PlayerSettings.SplashScreen.animationMode = PlayerSettings.SplashScreen.AnimationMode.Dolly;
        PlayerSettings.SplashScreen.logos = new[] { PlayerSettings.SplashScreenLogo.Create(2.5f, splash) };
    }

    static Texture2D ImportIcon(string path) {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return null;
        importer.textureType = TextureImporterType.Default;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.maxTextureSize = 1024;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Sprite ImportSprite(string path) {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return null;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.maxTextureSize = 1024;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    // =========================================================
    //  BUILD
    // =========================================================

    // Signed with the project's keystore when its passwords are entered (Player Settings > Publishing Settings).
    // The store bundle must be signed, so it stops if they aren't
    public static void BuildAab() {
        if (!KeystoreReady()) {
            Log("AAB not built: enter the keystore and key passwords in Player Settings > Publishing Settings, then run Netball > Release > Build Store Bundle (AAB)");
            EditorUtility.DisplayDialog("Keystore passwords needed",
                "Enter the keystore and key passwords in Player Settings > Publishing Settings (Unity forgets them when the editor closes), then build again.", "OK");
            return;
        }
        Build(true, false);
    }

    // A test APK. Without the keystore passwords it is signed with the debug key, which is fine for size checks and side-loading.
    // development: a Development Build, for trying on a phone. It serves Google's test ads (AdUnits.Testing), so the live
    // ads are never shown or tapped on our own device, which AdMob counts as invalid traffic
    public static void BuildApk(bool development = false) {
        Build(false, !KeystoreReady(), development);
    }

    static bool KeystoreReady() {
        if (!PlayerSettings.Android.useCustomKeystore) return true;
        return !string.IsNullOrEmpty(PlayerSettings.Android.keystorePass) && !string.IsNullOrEmpty(PlayerSettings.Android.keyaliasPass);
    }

    static void Build(bool appBundle, bool debugSigned, bool development = false) {
        ApplyReleaseSettings();
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android) {
            Log("switching to Android");
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
        }

        Directory.CreateDirectory(OutDir);
        string name = "NetballUltimate-" + PlayerSettings.bundleVersion
            + (appBundle ? ".aab" : development ? "-dev.apk" : (debugSigned ? "-test.apk" : ".apk"));
        string path = Path.Combine(OutDir, name);
        // Unity refuses to write over an APK that is already there (after the whole build), so the old one goes first
        if (File.Exists(path)) File.Delete(path);

        bool customKeystore = PlayerSettings.Android.useCustomKeystore;
        bool bundle = EditorUserBuildSettings.buildAppBundle;
        EditorUserBuildSettings.buildAppBundle = appBundle;
        if (debugSigned) PlayerSettings.Android.useCustomKeystore = false;

        BuildReport report;
        try {
            var options = new BuildPlayerOptions {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = path,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.CompressWithLz4HC | (development ? BuildOptions.Development : BuildOptions.None),
            };
            Log("building " + path + (debugSigned ? " (debug signed)" : "") + (development ? " (development build, test ads)" : ""));
            report = BuildPipeline.BuildPlayer(options);
        } finally {
            PlayerSettings.Android.useCustomKeystore = customKeystore;
            EditorUserBuildSettings.buildAppBundle = bundle;
        }

        var summary = report.summary;
        long bytes = File.Exists(path) ? new FileInfo(path).Length : 0;
        Log("result " + summary.result + ", " + summary.totalErrors + " errors, " + (bytes / 1048576.0).ToString("0.0") + " MB, " +
            summary.totalTime.TotalMinutes.ToString("0.0") + " min");
        WriteReport(report, Path.Combine(OutDir, Path.GetFileNameWithoutExtension(name) + "-size.txt"), bytes);
        if (summary.result != BuildResult.Succeeded) {
            foreach (var step in report.steps)
                foreach (var message in step.messages)
                    if (message.type == LogType.Error || message.type == LogType.Exception) Log("  " + message.content);
        }
    }

    // =========================================================
    //  SIZE REPORT
    // =========================================================

    static void ReportLastBuild() {
        UnityEngine.Object[] objects = InternalEditorUtility.LoadSerializedFileAndForget("Library/LastBuild.buildreport");
        var report = objects.OfType<BuildReport>().FirstOrDefault();
        if (report == null) {
            Log("no last build report");
            return;
        }
        WriteReport(report, "Temp/last_build_size.txt", 0);
    }

    static void WriteReport(BuildReport report, string path, long outputBytes) {
        var sb = new StringBuilder();
        sb.AppendLine("Build " + report.summary.outputPath + "  result " + report.summary.result);
        sb.AppendLine("Output file " + (outputBytes / 1048576.0).ToString("0.0") + " MB, reported total " + (report.summary.totalSize / 1048576.0).ToString("0.0") + " MB");
        sb.AppendLine();

        var assets = new List<PackedAssetInfo>();
        foreach (PackedAssets packed in report.packedAssets) assets.AddRange(packed.contents);

        sb.AppendLine("== By type (MB)");
        foreach (var g in assets.GroupBy(a => a.type == null ? "?" : a.type.Name).OrderByDescending(g => g.Sum(a => (long)a.packedSize)).Take(20))
            sb.AppendLine((g.Sum(a => (long)a.packedSize) / 1048576.0).ToString("0.00").PadLeft(9) + "  " + g.Key);
        sb.AppendLine();

        sb.AppendLine("== By folder (MB)");
        foreach (var g in assets.GroupBy(a => Folder(a.sourceAssetPath)).OrderByDescending(g => g.Sum(a => (long)a.packedSize)).Take(40))
            sb.AppendLine((g.Sum(a => (long)a.packedSize) / 1048576.0).ToString("0.00").PadLeft(9) + "  " + g.Key);
        sb.AppendLine();

        sb.AppendLine("== Biggest assets (MB)");
        foreach (var g in assets.GroupBy(a => a.sourceAssetPath).OrderByDescending(g => g.Sum(a => (long)a.packedSize)).Take(200))
            sb.AppendLine((g.Sum(a => (long)a.packedSize) / 1048576.0).ToString("0.00").PadLeft(9) + "  " + g.Key + "  [" + g.First().type?.Name + "]");

        File.WriteAllText(path, sb.ToString());
        Log("size report written to " + path);
    }

    static string Folder(string path) {
        if (string.IsNullOrEmpty(path)) return "(none)";
        string[] parts = path.Replace('\\', '/').Split('/');
        int depth = parts.Length > 0 && parts[0] == "Packages" ? 2 : 3;
        return string.Join("/", parts.Take(Math.Min(depth, parts.Length - 1)));
    }
}

// The Game view's fixed resolution, for store screenshots at the exact size Play asks for (16:9). Unity has no public API
// for it, so this goes through the editor's internal GameViewSizes. Restore() puts back the size that was selected before.
public static class GameViewSize {
    const string KeyPrevious = "NetballShots.PreviousGameViewSize";
    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    static Type GameViewType { get { return typeof(Editor).Assembly.GetType("UnityEditor.GameView"); } }

    static object CurrentGroup() {
        Type sizes = typeof(Editor).Assembly.GetType("UnityEditor.GameViewSizes");
        object instance = typeof(ScriptableSingleton<>).MakeGenericType(sizes).GetProperty("instance").GetValue(null);
        return sizes.GetProperty("currentGroup", Any).GetValue(instance);
    }

    static EditorWindow GameView() {
        return EditorWindow.GetWindow(GameViewType, false, null, false);
    }

    static int SelectedIndex(EditorWindow view) {
        var prop = GameViewType.GetProperty("selectedSizeIndex", Any);
        return prop == null ? -1 : (int)prop.GetValue(view);
    }

    // The same call the Game view's size dropdown makes
    static void Select(EditorWindow view, int index) {
        var callback = GameViewType.GetMethod("SizeSelectionCallback", Any);
        if (callback != null) callback.Invoke(view, new object[] { index, null });
        else GameViewType.GetProperty("selectedSizeIndex", Any).SetValue(view, index);
        view.Repaint();
    }

    public static void Set(int width, int height) {
        object group = CurrentGroup();
        Type groupType = group.GetType();
        EditorWindow view = GameView();
        int previous = SelectedIndex(view);
        if (previous >= 0) EditorPrefs.SetInt(KeyPrevious, previous);

        int count = (int)groupType.GetMethod("GetTotalCount", Any).Invoke(group, null);
        int found = -1;
        for (int i = 0; i < count; i++) {
            object size = groupType.GetMethod("GetGameViewSize", Any).Invoke(group, new object[] { i });
            Type st = size.GetType();
            if ((int)st.GetProperty("width", Any).GetValue(size) == width && (int)st.GetProperty("height", Any).GetValue(size) == height &&
                st.GetProperty("sizeType", Any).GetValue(size).ToString() == "FixedResolution") {
                found = i;
                break;
            }
        }
        if (found < 0) {
            Type sizeType = typeof(Editor).Assembly.GetType("UnityEditor.GameViewSize");
            Type kindType = typeof(Editor).Assembly.GetType("UnityEditor.GameViewSizeType");
            object size = Activator.CreateInstance(sizeType, Enum.Parse(kindType, "FixedResolution"), width, height, "Store " + width + "x" + height);
            groupType.GetMethod("AddCustomSize", Any).Invoke(group, new[] { size });
            found = count;
        }
        Select(view, found);
        ReleaseBuilder.Log("game view: " + width + "x" + height + " (size " + found + ", was " + previous + "), now " + Handles.GetMainGameViewSize());
    }

    public static void List() {
        object group = CurrentGroup();
        Type groupType = group.GetType();
        EditorWindow view = GameView();
        int count = (int)groupType.GetMethod("GetTotalCount", Any).Invoke(group, null);
        var sb = new StringBuilder("game view sizes (selected " + SelectedIndex(view) + ", window " + view.position.size + "):");
        for (int i = 0; i < count; i++) {
            object size = groupType.GetMethod("GetGameViewSize", Any).Invoke(group, new object[] { i });
            Type st = size.GetType();
            sb.Append("\n   " + i + ": " + st.GetProperty("baseText", Any)?.GetValue(size) + " " + st.GetProperty("width", Any).GetValue(size) + "x" +
                st.GetProperty("height", Any).GetValue(size) + " " + st.GetProperty("sizeType", Any).GetValue(size));
        }
        foreach (string field in new[] { "m_LowResolutionForAspectRatios", "m_TargetClamped", "m_defaultScale" }) {
            var f = GameViewType.GetField(field, Any);
            if (f != null) sb.Append("\n   " + field + " = " + f.GetValue(view));
        }
        var target = GameViewType.GetProperty("targetRenderSize", Any) ?? GameViewType.GetProperty("targetSize", Any);
        if (target != null) sb.Append("\n   " + target.Name + " = " + target.GetValue(view));
        ReleaseBuilder.Log(sb.ToString());
    }

    public static void Restore() {
        int previous = EditorPrefs.GetInt(KeyPrevious, -1);
        if (previous < 0) {
            ReleaseBuilder.Log("game view: nothing to restore");
            return;
        }
        Select(GameView(), previous);
        ReleaseBuilder.Log("game view: restored size " + previous + ", now " + Handles.GetMainGameViewSize());
    }
}

// Store screenshots: plays the game in the editor and saves Game view captures to Store/Screenshots/Raw.
// Menu screens first, then a bots-only match. Runs from EditorApplication.update, so it survives the play mode domain reload.
public static class ScreenshotTour {
    const string KeyStep = "NetballShots.Step";
    const string KeyTime = "NetballShots.Time";
    const string KeyCount = "NetballShots.Count";
    const string KeyHuman = "NetballShots.Human";
    const string KeyMine = "NetballShots.Mine";
    const string KeyTheirs = "NetballShots.Theirs";
    const string KeyRestore = "NetballShots.Restore";
    const string KeyClean = "NetballShots.Clean";
    const string KeyMenuOnly = "NetballShots.MenuOnly";
    static readonly List<Canvas> hidden = new List<Canvas>();
    const string KeyOldCountry = "NetballShots.OldCountry";
    const string KeyOldKit = "NetballShots.OldKit";
    const string KeyOldBody = "NetballShots.OldBody";
    const string KeyBody = "NetballShots.Body";
    const string KeyShoesR = "NetballShots.ShoesR";
    const string KeyShoesG = "NetballShots.ShoesG";
    const string KeyCourt = "NetballShots.Court";
    const string KeyOut = "NetballShots.Out";
    const string KeyOldCourt = "NetballShots.OldCourt";
    const string DefaultOut = "Store/Screenshots/Raw";
    static string OutDir { get { return SessionState.GetString(KeyOut, DefaultOut); } }
    const int MatchShots = 24;

    // shots-vs red=ENGLAND green=JAMAICA [body=1] [shoesr=154] [shoesg=143] [court=4] [out=Raw_eng_jam]
    // A match with the touch controls on screen, the player's team as `red` against bots as `green` (_ for spaces), both in
    // country kits and court shoes. body 0 male, 1 female; court is the colour index. Shots go to Store/Screenshots/<out>
    public static void BeginVs(string cmd) {
        var args = new Dictionary<string, string>();
        foreach (string part in cmd.Split(' ')) {
            int eq = part.IndexOf('=');
            if (eq > 0) args[part.Substring(0, eq)] = part.Substring(eq + 1);
        }
        string Get(string key, string fallback) { string v; return args.TryGetValue(key, out v) ? v : fallback; }
        string red = Get("red", "england").Replace('_', ' ').ToUpperInvariant();
        string green = Get("green", "jamaica").Replace('_', ' ').ToUpperInvariant();
        Begin(true, red, green);   // resets the options below, so they are set after it (play mode starts on a later update)
        SessionState.SetInt(KeyBody, int.Parse(Get("body", BodyFemale.ToString())));
        SessionState.SetInt(KeyShoesR, int.Parse(Get("shoesr", red == "JAMAICA" ? ShoesMine.ToString() : "154")));
        SessionState.SetInt(KeyShoesG, int.Parse(Get("shoesg", green == "JAMAICA" ? ShoesMine.ToString() : ShoesTheirs.ToString())));
        SessionState.SetInt(KeyCourt, int.Parse(Get("court", "-1")));
        SessionState.SetString(KeyOut, "Store/Screenshots/" + Get("out", "Raw_vs"));
        Directory.CreateDirectory(OutDir);
    }

    // human: skip the menus and capture a match the player's team is in, so the touch controls show.
    // mine / theirs: the countries the two teams play as, both in their country kits. The player's team identity and
    // team kit are changed for the run only (in memory, nothing is saved) and put back before play mode ends.
    // The menu screens only (main, team, shop, inventory), no match
    public static void BeginMenus() {
        Begin(false);
        SessionState.SetBool(KeyMenuOnly, true);
    }

    // clean: the match shots hide every canvas (HUD) while they are taken, for store art
    public static void Begin(bool human, string mine = "", string theirs = "", bool clean = false) {
        SessionState.SetString(KeyOut, DefaultOut);
        SessionState.SetInt(KeyBody, BodyFemale);
        SessionState.SetInt(KeyShoesR, ShoesMine);
        SessionState.SetInt(KeyShoesG, ShoesTheirs);
        SessionState.SetInt(KeyCourt, -1);
        Directory.CreateDirectory(OutDir);
        SessionState.SetBool(KeyMenuOnly, false);
        SessionState.SetBool(KeyHuman, human);
        SessionState.SetBool(KeyClean, clean);
        SessionState.SetString(KeyMine, mine ?? "");
        SessionState.SetString(KeyTheirs, theirs ?? "");
        SessionState.SetBool(KeyRestore, false);
        SessionState.SetInt(KeyStep, 1);
        SessionState.SetFloat(KeyTime, (float)EditorApplication.timeSinceStartup);
        SessionState.SetInt(KeyCount, 0);
        ReleaseBuilder.Log("screenshot tour: entering play mode");
        EditorApplication.EnterPlaymode();
    }

    static float Since() {
        return (float)(EditorApplication.timeSinceStartup - SessionState.GetFloat(KeyTime, 0f));
    }

    static void Next(int step) {
        SessionState.SetInt(KeyStep, step);
        SessionState.SetFloat(KeyTime, (float)EditorApplication.timeSinceStartup);
    }

    static void Shot(string name) {
        string path = Path.Combine(OutDir, name + ".png");
        // The Game view renders at its window's size when the chosen resolution doesn't fit on screen, so the capture is
        // rendered at a multiple of it to get at least 2560 wide (Play's 16:9 store size)
        int factor = Mathf.Max(1, Mathf.CeilToInt(2560f / Mathf.Max(1, Screen.width)));
        ScreenCapture.CaptureScreenshot(path, factor);
        ReleaseBuilder.Log("shot " + path + " (" + Screen.width + "x" + Screen.height + " x" + factor + ")");
    }

    static bool Click(string buttonName) {
        foreach (Button b in UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Exclude)) {
            if (b.name != buttonName) continue;
            b.onClick.Invoke();
            return true;
        }
        ReleaseBuilder.Log("button not found: " + buttonName);
        return false;
    }

    // The player's team plays as `mine` in its country kit (worn as the team kit, so athletes' own kits don't show),
    // against bots playing as `theirs`: the match seed picks the bots' country, so a seed that draws it is chosen
    // Store shots: an all-female match, and every athlete in court shoes (no default trainers). Jamaica's own court shoes
    // for the player's team, yellow ones for the bots
    const int BodyFemale = 1;
    const int ShoesMine = 143;     // JAMAICA COURT SHOES
    const int ShoesTheirs = 142;   // YELLOW COURT SHOES

    internal static AthleteSnapshot WithShoes(AthleteSnapshot look, int shoes) {
        var ids = new List<int> { shoes };
        if (look.items != null) {
            foreach (int id in look.items) {
                ItemDef def;
                if (!ItemCatalog.TryFind(id, out def) || def.kind != CosmeticKind.Boots) ids.Add(id);
            }
        }
        look.items = ids.ToArray();
        look.boots = shoes;
        return look;
    }

    static void StartCountryMatch(GameSession session, string mine, string theirs) {
        EconomyState state = session.Economy.State;
        SessionState.SetInt(KeyOldBody, session.Settings.bodyIndex);
        session.Settings.bodyIndex = SessionState.GetInt(KeyBody, BodyFemale);   // set directly, not saved
        SessionState.SetInt(KeyOldCourt, session.Settings.courtColourIndex);
        int court = SessionState.GetInt(KeyCourt, -1);
        if (court >= 0) session.Settings.courtColourIndex = Mathf.Clamp(court, 0, NetballGame.CourtColours.Length - 1);
        int shoesR = SessionState.GetInt(KeyShoesR, ShoesMine), shoesG = SessionState.GetInt(KeyShoesG, ShoesTheirs);
        NetballGame.EditorLookOverride = (side, look) => WithShoes(look, side == TeamSide.Red ? shoesR : shoesG);
        int team = (int)session.Team;
        SessionState.SetString(KeyOldCountry, state.identity.country ?? "");
        SessionState.SetInt(KeyOldKit, state.teamKits[team]);
        SessionState.SetBool(KeyRestore, true);
        session.Economy.SetCountry(mine);
        state.teamKits[team] = ItemCatalog.BasicKit(mine);

        int seed = 1;
        List<string> others = ItemCatalog.Countries();
        others.Remove(mine);
        if (others.Contains(theirs)) {
            // Same pick as NetballGame.BotCountry(seed * 7 + 3, mine)
            for (int s = 1; s < 1000000; s++) {
                int botSeed = s * 7 + 3;
                if (others[new System.Random(botSeed * 131 + 17).Next(others.Count)] == theirs) {
                    seed = s;
                    break;
                }
            }
        }
        session.Settings.seed = seed;
        session.Settings.humanPlaysRed = true;
        ReleaseBuilder.Log("screenshot match: " + mine + " (kit " + state.teamKits[team] + ") vs " + theirs + ", seed " + seed);
        typeof(GameSession).GetMethod("StartMatchScene", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(session, new object[] { true });
    }

    static void RestoreTeam() {
        if (!SessionState.GetBool(KeyRestore, false)) return;
        SessionState.SetBool(KeyRestore, false);
        GameSession session = GameSession.Instance;
        if (session == null) return;
        session.Economy.SetCountry(SessionState.GetString(KeyOldCountry, ""));
        session.Economy.State.teamKits[(int)session.Team] = SessionState.GetInt(KeyOldKit, 0);
        session.Settings.bodyIndex = SessionState.GetInt(KeyOldBody, session.Settings.bodyIndex);
        session.Settings.courtColourIndex = SessionState.GetInt(KeyOldCourt, session.Settings.courtColourIndex);
        NetballGame.EditorLookOverride = null;
        ReleaseBuilder.Log("screenshot tour: team identity put back");
    }

    public static void Tick() {
        int step = SessionState.GetInt(KeyStep, 0);
        if (step == 0) return;
        if (!EditorApplication.isPlaying) {
            if (Since() > 120f && step < 100) {
                ReleaseBuilder.Log("screenshot tour: play mode never started");
                SessionState.SetInt(KeyStep, 0);
            }
            return;
        }

        float t = Since();
        switch (step) {
            case 1: // play mode is up: go to the menu
                if (t < 3f) return;
                GameSession.Ensure();
                if (SessionState.GetBool(KeyHuman, false)) {
                    Next(7);
                    break;
                }
                SceneManager.LoadScene(GameSession.MenuScene);
                Next(2);
                break;
            case 2:
                if (t < 8f) return;
                Shot("01_menu");
                Next(3);
                break;
            case 3:
                if (t < 2f) return;
                // The TEAM button's click didn't open the screen from here, so the menu's own method is called
                var menu = UnityEngine.Object.FindAnyObjectByType<MainMenu>();
                var showRoster = typeof(MainMenu).GetMethod("ShowRoster", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (menu != null && showRoster != null) showRoster.Invoke(menu, null);
                else ReleaseBuilder.Log("team screen: MainMenu.ShowRoster not found");
                Next(4);
                break;
            case 4: // the team screen builds its 3D stage of athletes first
                if (t < 10f) return;
                Shot("02_team");
                Next(15);
                break;
            case 15: // the capture is taken at the end of a frame, so the menu reloads a moment later
                if (t < 1f) return;
                SceneManager.LoadScene(GameSession.MenuScene);
                Next(5);
                break;
            case 5:
                if (t < 6f) return;
                Click("SHOP Button");
                Next(6);
                break;
            case 6:
                if (t < 4f) return;
                Shot("03_shop");
                Next(SessionState.GetBool(KeyMenuOnly, false) ? 13 : 7);
                break;
            case 13:
                if (t < 2f) return;
                Click("Inventory Button");
                Next(14);
                break;
            case 14:
                if (t < 5f) return;
                Shot("04_inventory");
                Next(10);
                break;
            case 7: // a bots-only match (play to capture without anyone on the controls), or the player's own
                bool human = SessionState.GetBool(KeyHuman, false);
                string mine = SessionState.GetString(KeyMine, "");
                if (human && mine != "") StartCountryMatch(GameSession.Ensure(), mine, SessionState.GetString(KeyTheirs, ""));
                else GameSession.Ensure().StartMatch(human);
                Next(8);
                break;
            case 8:
                if (SceneManager.GetActiveScene().name != GameSession.MatchScene || t < 15f) return;
                Next(9);
                break;
            case 9:
                if (SessionState.GetBool(KeyClean, false)) {
                    if (t < 4.5f) return;
                    foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude)) {
                        if (!c.enabled || !c.isRootCanvas) continue;
                        c.enabled = false;
                        hidden.Add(c);
                    }
                    Next(11);
                    break;
                }
                if (t < 5f) return;
                int n = SessionState.GetInt(KeyCount, 0) + 1;
                SessionState.SetInt(KeyCount, n);
                Shot((SessionState.GetBool(KeyHuman, false) ? "play_" : "match_") + n.ToString("00"));
                if (n >= MatchShots) Next(10);
                else Next(9);
                break;
            case 11: // HUD hidden: take the clean shot
                if (t < 0.4f) return;
                int c11 = SessionState.GetInt(KeyCount, 0) + 1;
                SessionState.SetInt(KeyCount, c11);
                Shot("clean_" + c11.ToString("00"));
                Next(12);
                break;
            case 12: // and bring the HUD back
                if (t < 0.4f) return;
                foreach (Canvas c in hidden) if (c != null) c.enabled = true;
                hidden.Clear();
                Next(SessionState.GetInt(KeyCount, 0) >= MatchShots ? 10 : 9);
                break;
            case 10:
                if (t < 2f) return;
                RestoreTeam();
                ReleaseBuilder.Log("screenshot tour: done");
                SessionState.SetInt(KeyStep, 0);
                EditorApplication.ExitPlaymode();
                break;
        }
    }
}

// The athlete prefabs (APS2 characters). Commands through the trigger file:
//   athlete-heads      puts the head back. The LOD1 change reset each prefab's Head to none (-1, mesh cleared) and nothing set
//                      it again, so athletes were built without heads. Head 0 is APS2's default head for both bodies. The change
//                      goes through SetElementByIndex, the call the game makes, so the head's mesh and active state are set too.
//   athlete-lod <0-3>  rebuilds both prefabs at one LOD level (0 is APS2's most detailed mesh, 3 the least): APS2's
//                      InitializeMeshes at that level, the outfit put back as it was (with the head on), the game's animator
//                      controller kept, and the LODGroup APS2 adds removed, so that one level always draws. The log gives the
//                      drawn vertex count before and after.
public static class AthleteBodies {
    static readonly string[] Prefabs = { "Assets/Netball/AthleteFemale.prefab", "Assets/Netball/AthleteMale.prefab" };

    public static void SetLod(int lod) {
        foreach (string path in Prefabs) {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try {
                var body = root.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>(true);
                if (body == null) {
                    ReleaseBuilder.Log("lod: no CharacterCustomization in " + path);
                    continue;
                }
                int levelBefore = body.MinLODLevels, verticesBefore = Vertices(root);
                // InitializeMeshes resets every element, so the outfit is noted first and put back after
                var picked = new List<KeyValuePair<AdvancedPeopleSystem.CharacterElementType, int>>();
                foreach (AdvancedPeopleSystem.CharacterElementType type in Enum.GetValues(typeof(AdvancedPeopleSystem.CharacterElementType))) {
                    int index = body.characterSelectedElements.GetSelectedIndex(type);
                    if (type == AdvancedPeopleSystem.CharacterElementType.Head && index < 0) index = 0;
                    picked.Add(new KeyValuePair<AdvancedPeopleSystem.CharacterElementType, int>(type, index));
                }
                // InitializeMeshes also puts APS2's own controller (Walk and Idle only) and avatar on the Animator, so the
                // game's controller (Assets/Animations/Animator.controller) is noted and put back after
                var animator = root.GetComponentInChildren<Animator>(true);
                var controller = animator != null ? animator.runtimeAnimatorController : null;
                var avatar = animator != null ? animator.avatar : null;
                var settings = body.selectedsettings != null ? body.selectedsettings : body.Settings;
                body.prefabPath = string.Empty;   // so APS2 doesn't save and reconnect the prefab itself mid-way
                body.MinLODLevels = lod;
                body.MaxLODLevels = lod;
                body.InitializeMeshes(settings, true);
                foreach (var pair in picked) body.SetElementByIndex(pair.Key, pair.Value);
                animator = root.GetComponentInChildren<Animator>(true);
                if (animator != null && controller != null) animator.runtimeAnimatorController = controller;
                if (animator != null && avatar != null) animator.avatar = avatar;
                var group = root.GetComponent<LODGroup>();
                if (group != null) UnityEngine.Object.DestroyImmediate(group);
                body.prefabPath = string.Empty;
                PrefabUtility.SaveAsPrefabAsset(root, path);
                ReleaseBuilder.Log("lod: " + path + " LOD" + levelBefore + " to LOD" + lod + ", vertices drawn " + verticesBefore +
                    " to " + Vertices(root) + ", head " + body.characterSelectedElements.GetSelectedIndex(AdvancedPeopleSystem.CharacterElementType.Head) + ", saved");
            } catch (Exception e) {
                ReleaseBuilder.Log("lod: " + path + " failed " + e);
            } finally {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    static int Vertices(GameObject root) {
        int count = 0;
        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            if (r.enabled && r.sharedMesh != null) count += r.sharedMesh.vertexCount;
        return count;
    }

    public static void FixHeads() {
        foreach (string path in Prefabs) {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try {
                var body = root.GetComponentInChildren<AdvancedPeopleSystem.CharacterCustomization>(true);
                if (body == null) {
                    ReleaseBuilder.Log("heads: no CharacterCustomization in " + path);
                    continue;
                }
                var type = AdvancedPeopleSystem.CharacterElementType.Head;
                int before = body.characterSelectedElements.GetSelectedIndex(type);
                body.SetElementByIndex(type, 0);
                int after = body.characterSelectedElements.GetSelectedIndex(type);
                if (after != 0) {
                    ReleaseBuilder.Log("heads: " + path + " not changed (Head " + before + " to " + after + "), not saved");
                    continue;
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
                ReleaseBuilder.Log("heads: " + path + " Head " + before + " to " + after + ", saved");
            } catch (Exception e) {
                ReleaseBuilder.Log("heads: " + path + " failed " + e);
            } finally {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}

// Feature video footage. Plays a bots-only match, Jamaica v Australia, both in their country kits, all-female and in court
// shoes, frame-locked at 60 fps (Time.captureFramerate), and records it from several cameras at once as numbered JPGs in
// Store/Video/Frames/<camera>/. The menu screens are recorded from the Game view as PNGs (overlay UI only shows there).
// Commands through the trigger file:
//   video-match [secs=150] [pick=1] [streams=game,low,high,goal,tight]   the match
//               [size=1080x1920] [suffix=_v]                             portrait frames into Frames/<camera>_v (TikTok)
//               cinematic streams: dolly (knee height), crane (overhead), orbit (circles the play), chase (behind the
//               play, facing the goal it attacks), ring (behind the ring, looking out at the shooter)
//               [red=SOUTH_AFRICA green=ENGLAND] other countries (_ for spaces); [shoesr=154 shoesg=142] court shoe
//               item ids; [body=1] 0 male, 1 female, 2 mixed; [court=0] court colour index; [diff=2] bot difficulty
//   video-menus                                                         the menu screens
//   video-hud [secs=20]                                                  a match with the touch controls on screen
//   video-test                                                           a 3 second match, to check the frames
// The player's settings, team and save are only changed for the run and are put back afterwards.
public static class VideoTour {
    const string OutRoot = "Store/Video/Frames";
    const int Fps = 60;
    const int W = 1920, H = 1080;
    const int BodyFemale = 1;
    const int ShoesRed = 143;     // JAMAICA COURT SHOES
    const int ShoesGreen = 142;   // YELLOW COURT SHOES
    const string Red = "JAMAICA", Green = "AUSTRALIA";

    const string KeyStep = "NetballVideo.Step";
    const string KeyTime = "NetballVideo.Time";
    const string KeyArgs = "NetballVideo.Args";
    const string KeySettings = "NetballVideo.Settings";
    const string KeyCountry = "NetballVideo.Country";
    const string KeyKit = "NetballVideo.Kit";
    const string KeyEconomy = "NetballVideo.EconomyBackup";

    enum Mode { Idle, WaitMatch, Match, Menus }

    class CamStream {
        public string name;
        public Camera cam;
        public RenderTexture rt;
        public string dir;
    }

    class MenuShot {
        public string name;
        public Action action;
        public int wait, frames;
        public bool gameView;
    }

    // Play mode state. Play mode is entered before any of it is set, so no domain reload clears it while it runs
    static Mode mode;
    static bool finished;
    static bool errorLogged;
    static string args = "";
    static readonly List<CamStream> streams = new List<CamStream>();
    static readonly List<System.Threading.Tasks.Task> tasks = new List<System.Threading.Tasks.Task>();
    static NetballMatch match;
    static NetballBall ball;
    static int frame, matchFrames, written, failed;
    static float zSide = -1f;
    static int vw = W, vh = H;     // frame size of this run (size=1080x1920 records portrait, for TikTok)
    static string suffix = "";     // added to each camera's folder and the CSVs (suffix=_v), so runs don't overwrite each other
    static bool Portrait => vh > vw;
    static StringBuilder frameLog, eventLog;
    static bool hudMode;
    static Scene startScene;   // the scene open when play mode began: its match (if any) is not the one recorded

    // Director state
    static Vector3 focus, focusVel, tightFocus, tightVel;
    static float lowX, lowXVel, lowFov = 40f, highX, highXVel;
    static float hoopSign = 1f;
    static float chaseAngle, chaseVel, ringFov = 50f;
    static Vector3 ringLook, ringLookVel, tightLook, tightLookVel;
    static NetballMatch.Cutscene lastCut;
    static int lastHolderId = -1, lastRed, lastGreen;

    // Menus
    static readonly List<MenuShot> menuPlan = new List<MenuShot>();
    static int menuIndex, menuFrame;

    // =========================================================
    //  COMMANDS
    // =========================================================

    public static void Command(string cmd) {
        if (EditorApplication.isPlaying) {
            ReleaseBuilder.Log("video: stop play mode first");
            return;
        }
        string first = cmd.Split(' ')[0];
        if (first == "video-test") {
            cmd = "video-match secs=3";
            first = "video-match";
        }
        else if (first != "video-match" && first != "video-menus" && first != "video-hud") {
            ReleaseBuilder.Log("video: unknown command " + cmd);
            return;
        }
        SessionState.SetString(KeyArgs, cmd);
        // The menus and the controls match change the team in memory, and the menu may save it. The save goes back afterwards
        string save = Path.Combine(Application.persistentDataPath, "economy.json");
        string backup = Path.Combine("Store/Video", "economy.backup.json");
        Directory.CreateDirectory("Store/Video");
        if (File.Exists(save)) {
            File.Copy(save, backup, true);
            SessionState.SetString(KeyEconomy, backup);
        }
        else SessionState.SetString(KeyEconomy, "");
        if (first != "video-match") GameViewSize.Set(W, H);   // the Game view is what the menus are captured from
        SessionState.SetInt(KeyStep, 1);
        SessionState.SetFloat(KeyTime, (float)EditorApplication.timeSinceStartup);
        ReleaseBuilder.Log("video: " + cmd + ", entering play mode");
        EditorApplication.EnterPlaymode();
    }

    static string Arg(string key, string fallback) {
        foreach (string part in args.Split(' ')) {
            int eq = part.IndexOf('=');
            if (eq > 0 && part.Substring(0, eq) == key) return part.Substring(eq + 1);
        }
        return fallback;
    }

    static float Since() {
        return (float)(EditorApplication.timeSinceStartup - SessionState.GetFloat(KeyTime, 0f));
    }

    static void Next(int step) {
        SessionState.SetInt(KeyStep, step);
        SessionState.SetFloat(KeyTime, (float)EditorApplication.timeSinceStartup);
    }

    public static void Tick() {
        int step = SessionState.GetInt(KeyStep, 0);
        if (step == 0) return;
        if (!EditorApplication.isPlaying) {
            if (step == 100) {
                RestoreSave();
                if (!SessionState.GetString(KeyArgs, "").StartsWith("video-match")) GameViewSize.Restore();
                SessionState.SetInt(KeyStep, 0);
                ReleaseBuilder.Log("video: done");
            }
            else if (Since() > 180f) {
                ReleaseBuilder.Log("video: play mode never started");
                SessionState.SetInt(KeyStep, 0);
            }
            return;
        }

        switch (step) {
            case 1: // play mode is up
                if (Since() < 3f) return;
                args = SessionState.GetString(KeyArgs, "");
                finished = false;
                errorLogged = false;
                GameSession session = GameSession.Ensure();
                SessionState.SetString(KeySettings, JsonUtility.ToJson(session.Settings));
                SessionState.SetString(KeyCountry, session.Economy.State.identity.country ?? "");
                SessionState.SetInt(KeyKit, session.Economy.State.teamKits[(int)session.Team]);
                Time.captureFramerate = Fps;
                startScene = SceneManager.GetActiveScene();
                InstallHook();
                if (args.StartsWith("video-menus")) {
                    StartMenus(session);
                }
                else {
                    hudMode = args.StartsWith("video-hud");
                    StartMatch(session, hudMode);
                    mode = Mode.WaitMatch;
                }
                Next(2);
                break;
            case 2: // the hook records; this only watches
                if (finished) {
                    Next(3);
                    break;
                }
                if (mode == Mode.WaitMatch && Since() > 240f) {
                    ReleaseBuilder.Log("video: the match never started");
                    finished = true;
                }
                break;
            case 3: // let the last frames finish writing, then put everything back
                tasks.RemoveAll(t => t.IsCompleted);
                if (tasks.Count > 0 && Since() < 120f) return;
                RemoveHook();
                Time.captureFramerate = 0;
                Restore();
                ReleaseBuilder.Log("video: " + written + " frames written, " + failed + " failed");
                Next(100);
                EditorApplication.ExitPlaymode();
                break;
        }
    }

    // =========================================================
    //  SET-UP
    // =========================================================

    // The player's team plays as Jamaica in its country kit (worn as the team kit), against bots the seed makes Australia.
    // A bots-only match can't be used: its seed picks both countries, and no seed draws Jamaica and Australia together.
    // Once the match is built the bots take over the player's side too (TakeOver), so nobody is needed on the controls
    // Country args use _ for spaces (red=SOUTH_AFRICA), since the args are split on spaces
    static string CountryArg(string key, string fallback) {
        return Arg(key, fallback).Replace('_', ' ').ToUpperInvariant();
    }

    // Optional args: red= green= (countries), shoesr= shoesg= (item ids), body= (0 male, 1 female, 2 mixed), court= (court
    // colour index), diff= (0-2). Without them it is Jamaica v Australia, female, as before
    static void StartMatch(GameSession session, bool hud) {
        EconomyState state = session.Economy.State;
        string red = CountryArg("red", Red), green = CountryArg("green", Green);
        if (ItemCatalog.BasicKit(red) == 0) ReleaseBuilder.Log("video: no basic kit for " + red);
        int shoesRed = int.Parse(Arg("shoesr", red == Red ? ShoesRed.ToString() : "154"));
        int shoesGreen = int.Parse(Arg("shoesg", ShoesGreen.ToString()));
        session.Settings.bodyIndex = int.Parse(Arg("body", BodyFemale.ToString()));   // set directly, not saved
        session.Settings.difficultyLevel = int.Parse(Arg("diff", "2"));             // the hard bots pass and move the most
        session.Settings.quarterMinutesIndex = MatchSettings.QuarterMinuteOptions.Length - 1;   // the longest quarters
        session.Settings.playerLabels = false;
        session.Settings.humanPlaysRed = true;
        int court = int.Parse(Arg("court", "-1"));
        if (court >= 0) session.Settings.courtColourIndex = Mathf.Clamp(court, 0, NetballGame.CourtColours.Length - 1);
        NetballGame.EditorLookOverride = (side, look) => ScreenshotTour.WithShoes(look, side == TeamSide.Red ? shoesRed : shoesGreen);

        int team = (int)session.Team;
        session.Economy.SetCountry(red);
        state.teamKits[team] = ItemCatalog.BasicKit(red);

        // Same pick as NetballGame.BotCountry(seed * 7 + 3, red)
        int pick = Mathf.Max(1, int.Parse(Arg("pick", "1")));
        int seed = 0, found = 0;
        List<string> others = ItemCatalog.Countries();
        others.Remove(red);
        for (int s = 1; s < 1000000 && seed == 0; s++) {
            if (others[new System.Random((s * 7 + 3) * 131 + 17).Next(others.Count)] != green) continue;
            if (++found >= pick) seed = s;
        }
        if (seed == 0) {
            ReleaseBuilder.Log("video: no seed draws " + green);
            seed = 17;
        }
        session.Settings.seed = seed;
        ReleaseBuilder.Log("video: " + red + " (kit " + state.teamKits[team] + ") v " + green + ", seed " + seed + ", body " +
            session.Settings.bodyIndex + ", court " + session.Settings.courtColourIndex + ", shoes " + shoesRed + "/" + shoesGreen +
            (hud ? ", controls on screen" : ""));
        typeof(GameSession).GetMethod("StartMatchScene", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(session, new object[] { true });
    }

    // The bots play the player's side as well: the seat is let go, and the game's camera follows the ball, not a player.
    // Every skinned mesh works out its bounds each frame, so a long lens doesn't cull a head whose bounds are stale
    static void TakeOver() {
        var game = UnityEngine.Object.FindAnyObjectByType<NetballGame>();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var brain = typeof(NetballGame).GetField("redBrain", flags)?.GetValue(game) as NetballTeamBrain;
        var controller = typeof(NetballGame).GetField("controller", flags)?.GetValue(game) as NetballController;
        if (brain != null) brain.HumanSeat = false;
        if (controller != null) {
            if (controller.Current != null) controller.Current.SetControlled(false);
            controller.enabled = false;
        }
        foreach (var p in match.Players) p.SetControlled(false);
        var rig = UnityEngine.Object.FindAnyObjectByType<NetballCamera>();
        if (rig != null) typeof(NetballCamera).GetField("controller", flags)?.SetValue(rig, null);
        int meshes = 0;
        foreach (var smr in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude)) {
            smr.updateWhenOffscreen = true;
            meshes++;
        }
        ReleaseBuilder.Log("video: bots take the player's side (brain " + (brain != null) + ", controller " + (controller != null) +
            ", camera " + (rig != null) + "), " + meshes + " skinned meshes keep their bounds up to date");
    }

    static void Restore() {
        GameSession session = GameSession.Instance;
        NetballGame.EditorLookOverride = null;
        if (session == null) return;
        string json = SessionState.GetString(KeySettings, "");
        if (json != "") JsonUtility.FromJsonOverwrite(json, session.Settings);
        session.Economy.SetCountry(SessionState.GetString(KeyCountry, ""));
        session.Economy.State.teamKits[(int)session.Team] = SessionState.GetInt(KeyKit, 0);
        ReleaseBuilder.Log("video: settings and team put back");
    }

    static void RestoreSave() {
        string backup = SessionState.GetString(KeyEconomy, "");
        if (backup == "" || !File.Exists(backup)) return;
        File.Copy(backup, Path.Combine(Application.persistentDataPath, "economy.json"), true);
        ReleaseBuilder.Log("video: save file put back from " + backup);
    }

    static void InstallHook() {
        var loop = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
        Strip(ref loop);
        for (int i = 0; i < loop.subSystemList.Length; i++) {
            if (loop.subSystemList[i].type != typeof(UnityEngine.PlayerLoop.PostLateUpdate)) continue;
            var sub = loop.subSystemList[i];
            var list = new List<UnityEngine.LowLevel.PlayerLoopSystem>(sub.subSystemList ?? new UnityEngine.LowLevel.PlayerLoopSystem[0]);
            // After every LateUpdate (the game's camera has moved) and before anything is rendered
            list.Insert(0, new UnityEngine.LowLevel.PlayerLoopSystem { type = typeof(VideoTour), updateDelegate = OnFrame });
            sub.subSystemList = list.ToArray();
            loop.subSystemList[i] = sub;
        }
        UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(loop);
    }

    static void RemoveHook() {
        var loop = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
        Strip(ref loop);
        UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(loop);
        mode = Mode.Idle;
    }

    static void Strip(ref UnityEngine.LowLevel.PlayerLoopSystem loop) {
        if (loop.subSystemList == null) return;
        var kept = new List<UnityEngine.LowLevel.PlayerLoopSystem>();
        foreach (var sys in loop.subSystemList) {
            if (sys.type == typeof(VideoTour)) continue;
            var copy = sys;
            Strip(ref copy);
            kept.Add(copy);
        }
        loop.subSystemList = kept.ToArray();
    }

    // =========================================================
    //  EVERY FRAME
    // =========================================================

    static void OnFrame() {
        if (!Application.isPlaying) return;
        try {
            if (mode == Mode.WaitMatch) {
                var m = UnityEngine.Object.FindAnyObjectByType<NetballMatch>();
                if (m == null || !m.enabled || m.Ball == null || m.Players.Count < 14 || m.gameObject.scene == startScene) return;
                if (hudMode) BeginHud(m);
                else BeginMatch(m);
            }
            if (mode == Mode.Match) {
                if (hudMode) HudFrame();
                else MatchFrame();
            }
            else if (mode == Mode.Menus) MenuFrame();
        } catch (Exception e) {
            if (!errorLogged) ReleaseBuilder.Log("video ERROR " + e);
            errorLogged = true;
        }
    }

    static void BeginMatch(NetballMatch m) {
        match = m;
        ball = m.Ball;
        TakeOver();
        zSide = Mathf.Sign(m.lineUpTowardZ == 0f ? -1f : m.lineUpTowardZ);
        matchFrames = Mathf.RoundToInt(float.Parse(Arg("secs", "150"), System.Globalization.CultureInfo.InvariantCulture) * Fps);
        vw = W;
        vh = H;
        string size = Arg("size", "");
        int xAt = size.IndexOf('x');
        if (xAt > 0) {
            vw = int.Parse(size.Substring(0, xAt));
            vh = int.Parse(size.Substring(xAt + 1));
        }
        suffix = Arg("suffix", "");
        frame = written = failed = 0;
        frameLog = new StringBuilder("frame,cutscene,cutTime,phase,quarter,timeLeft,holder,holderSide,ballX,ballY,ballZ,red,green\n");
        eventLog = new StringBuilder();
        lastCut = (NetballMatch.Cutscene)(-1);
        lastHolderId = -2;
        lastRed = lastGreen = 0;

        string wanted = Arg("streams", "game,low,high,goal,tight");
        Camera main = Camera.main;
        foreach (string name in wanted.Split(',')) MakeStream(name.Trim(), main);

        match.Sfx += sfx => eventLog.AppendLine(frame + ",sfx," + sfx);
        var audio = UnityEngine.Object.FindAnyObjectByType<NetballAudio>();
        if (audio != null) {
            foreach (var f in typeof(NetballAudio).GetFields()) {
                var clip = f.GetValue(audio) as AudioClip;
                if (clip != null) eventLog.AppendLine("-1,clip," + f.Name + "," + AssetDatabase.GetAssetPath(clip));
            }
        }
        foreach (var p in match.Players) eventLog.AppendLine("-1,player," + p.id + "," + p.side + "," + p.role);

        // The director starts on the play as it is
        focus = tightFocus = Focus();
        focusVel = tightVel = Vector3.zero;
        lowX = highX = focus.x;
        lowXVel = highXVel = 0f;
        chaseAngle = hoopSign > 0f ? ChaseSide : Mathf.PI - ChaseSide;
        chaseVel = 0f;
        ringFov = 50f;
        ringLook = tightLook = focus;
        ringLookVel = tightLookVel = Vector3.zero;
        ReleaseBuilder.Log("video: recording " + matchFrames + " frames from " + streams.Count + " cameras, camera side z " + zSide +
            ", main camera " + (main != null ? main.name + " fov " + main.fieldOfView : "none") + ", screen " + Screen.width + "x" + Screen.height);
        mode = Mode.Match;
    }

    static void MakeStream(string name, Camera like) {
        if (name == "") return;
        var go = new GameObject("Video Camera " + name);
        var cam = go.AddComponent<Camera>();
        if (like != null) cam.CopyFrom(like);
        cam.depth = (like != null ? like.depth : 0f) - 10f;
        cam.nearClipPlane = 0.05f;
        var data = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
        if (like != null) {
            var from = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(like);
            data.renderPostProcessing = from.renderPostProcessing;
            data.volumeLayerMask = from.volumeLayerMask;
            data.renderShadows = from.renderShadows;
            data.stopNaN = from.stopNaN;
        }
        data.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        data.antialiasingQuality = UnityEngine.Rendering.Universal.AntialiasingQuality.High;
        data.dithering = true;
        var rt = new RenderTexture(vw, vh, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Video " + name, antiAliasing = 1 };
        rt.Create();
        cam.targetTexture = rt;
        string dir = Path.Combine(OutRoot, name + suffix);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        streams.Add(new CamStream { name = name, cam = cam, rt = rt, dir = dir });
    }

    static void MatchFrame() {
        if (frame > 0) ReadBack(frame - 1);
        if (frame >= matchFrames || match.CurrentPhase == NetballMatch.Phase.FullTime) {
            EndMatch();
            return;
        }
        // The game's camera hides athletes away from the goal during a shot. Every camera here shows them all
        foreach (var p in match.Players) p.SetVisible(true);
        Direct();
        LogFrame();
        frame++;
        if (frame % 600 == 0) ReleaseBuilder.Log("video: frame " + frame + " / " + matchFrames + ", " + written + " written");
    }

    static void EndMatch() {
        foreach (var s in streams) {
            if (s.cam != null) UnityEngine.Object.Destroy(s.cam.gameObject);
            if (s.rt != null) s.rt.Release();
        }
        streams.Clear();
        Directory.CreateDirectory(OutRoot);
        File.WriteAllText(Path.Combine(OutRoot, "match_frames" + suffix + ".csv"), frameLog.ToString());
        File.WriteAllText(Path.Combine(OutRoot, "match_events" + suffix + ".csv"), eventLog.ToString());
        ReleaseBuilder.Log("video: match recorded, " + frame + " frames, score " + match.RedScore + "-" + match.GreenScore);
        mode = Mode.Idle;
        finished = true;
    }

    // What the last frame rendered, from every camera, saved on worker threads
    static void ReadBack(int index) {
        var requests = new UnityEngine.Rendering.AsyncGPUReadbackRequest[streams.Count];
        for (int i = 0; i < streams.Count; i++) requests[i] = UnityEngine.Rendering.AsyncGPUReadback.Request(streams[i].rt);
        UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
        for (int i = 0; i < streams.Count; i++) {
            if (requests[i].hasError) {
                failed++;
                continue;
            }
            byte[] data = requests[i].GetData<byte>().ToArray();
            // The bytes are already sRGB, so they are encoded as they are
            var format = streams[i].rt.graphicsFormat == UnityEngine.Experimental.Rendering.GraphicsFormat.B8G8R8A8_SRGB
                ? UnityEngine.Experimental.Rendering.GraphicsFormat.B8G8R8A8_UNorm
                : UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm;
            string path = Path.Combine(streams[i].dir, streams[i].name + "_" + index.ToString("00000") + ".jpg");
            tasks.Add(System.Threading.Tasks.Task.Run(() => {
                File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(data, format, (uint)vw, (uint)vh, 0, 93));
                System.Threading.Interlocked.Increment(ref written);
            }));
        }
        tasks.RemoveAll(t => {
            if (!t.IsCompleted) return false;
            if (t.IsFaulted) {
                failed++;
                if (!errorLogged) ReleaseBuilder.Log("video: write failed " + t.Exception);
                errorLogged = true;
            }
            return true;
        });
        while (tasks.Count > 40) {
            System.Threading.Tasks.Task.WaitAny(tasks.ToArray());
            tasks.RemoveAll(t => t.IsCompleted);
        }
    }

    static void LogFrame() {
        var holder = ball.Holder;
        Vector3 b = ball.Position;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        frameLog.Append(frame).Append(',').Append(match.CurrentCutscene).Append(',').Append(match.CutsceneTime.ToString("0.000", ci)).Append(',')
            .Append(match.CurrentPhase).Append(',').Append(match.Quarter).Append(',').Append(match.QuarterTimeLeft.ToString("0.00", ci)).Append(',')
            .Append(holder != null ? holder.id : -1).Append(',').Append(holder != null ? holder.side.ToString() : "").Append(',')
            .Append(b.x.ToString("0.00", ci)).Append(',').Append(b.y.ToString("0.00", ci)).Append(',').Append(b.z.ToString("0.00", ci)).Append(',')
            .Append(match.RedScore).Append(',').Append(match.GreenScore).Append('\n');
        if (match.CurrentCutscene != lastCut) {
            eventLog.AppendLine(frame + ",cutscene," + match.CurrentCutscene + (match.CutsceneSubject != null ? "," + match.CutsceneSubject.id : ""));
            lastCut = match.CurrentCutscene;
        }
        int holderId = holder != null ? holder.id : -1;
        if (holderId != lastHolderId) {
            eventLog.AppendLine(frame + ",holder," + holderId + "," + (holder != null ? holder.side + " " + holder.role : ball.CurrentState.ToString()));
            lastHolderId = holderId;
        }
        if (match.RedScore != lastRed || match.GreenScore != lastGreen) {
            eventLog.AppendLine(frame + ",score," + match.RedScore + "," + match.GreenScore);
            lastRed = match.RedScore;
            lastGreen = match.GreenScore;
        }
    }

    // =========================================================
    //  DIRECTOR
    //  One camera per stream, each with its own idea of the shot. They all follow the same smoothed focus on the play
    // =========================================================

    static Vector3 Focus() {
        var holder = ball.Holder;
        Vector3 f = holder != null ? holder.Position + Vector3.up * 1.15f : ball.Position;
        // A ball in the air is followed along its track over the floor at chest height: following a lob or a shot up
        // swung the long lens into the stand
        if (holder == null && ball.CurrentState == NetballBall.State.InFlight) f.y = 1.15f;
        f.y = Mathf.Clamp(f.y, 0.9f, 2.8f);
        return f;
    }

    static void Place(CamStream s, Vector3 position, Vector3 lookAt, float fov) {
        Place(s, position, lookAt, fov, Vector3.up);
    }

    static void Place(CamStream s, Vector3 position, Vector3 lookAt, float fov, Vector3 up) {
        Vector3 forward = lookAt - position;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        s.cam.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, up));
        s.cam.fieldOfView = fov;
    }

    static float FovFor(float frameHeight, float distance, float min, float max) {
        return Mathf.Clamp(2f * Mathf.Atan(frameHeight * 0.5f / Mathf.Max(0.5f, distance)) * Mathf.Rad2Deg, min, max);
    }

    static void Direct() {
        const float dt = 1f / Fps;
        float t = frame * dt;
        Vector3 raw = Focus();
        focus = Vector3.SmoothDamp(focus, raw, ref focusVel, 0.32f, Mathf.Infinity, dt);
        tightFocus = Vector3.SmoothDamp(tightFocus, raw, ref tightVel, 0.14f, Mathf.Infinity, dt);
        if (Mathf.Abs(focus.x) > 4f && Mathf.Sign(focus.x) != hoopSign) hoopSign = Mathf.Sign(focus.x);

        var cut = match.CurrentCutscene;
        float cutTime = match.CutsceneTime;
        NetballPlayer subject = match.CutsceneSubject;
        float side = NetballRules.HalfWidth;

        foreach (var s in streams) {
            switch (s.name) {
                case "game": { // the game's own camera, as a phone shows it
                    Camera main = Camera.main;
                    if (main == null) break;
                    s.cam.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
                    s.cam.fieldOfView = main.fieldOfView;
                    break;
                }
                case "low": { // the sideline: eye height for the line-up, a raised platform camera in play
                    if (cut == NetballMatch.Cutscene.LineUp) {
                        // Along the line-up, red's end to green's, past every kit
                        float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((cutTime - 0.2f) / (NetballMatch.LineUpSeconds - 0.6f)));
                        float x = Mathf.Lerp(-9.6f, 9.6f, u);
                        float lineZ = zSide * 2.2f;
                        Place(s, new Vector3(x, 1.45f, lineZ + zSide * 3.2f), new Vector3(x + 1.1f, 1.15f, lineZ), 40f);
                    }
                    else if (cut == NetballMatch.Cutscene.Goal && subject != null) {
                        // Round the scorer
                        Vector3 at = subject.Position;
                        float a = Mathf.Atan2(zSide, 0f) + cutTime * 0.45f;
                        Vector3 pos = at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 3.1f + Vector3.up * 1.5f;
                        Place(s, pos, at + Vector3.up * 1.15f, 40f);
                    }
                    else {
                        lowX = Mathf.SmoothDamp(lowX, focus.x * 0.92f, ref lowXVel, 0.55f, Mathf.Infinity, dt);
                        // Raised and set back like a platform camera: that sideline's umpire walks level with the ball
                        // 0.9 m off the line, and at eye height 2.4 m out they filled the frame
                        Vector3 pos = new Vector3(lowX, 3.2f, zSide * (side + 4.5f));
                        float fov = FovFor(6.8f, Vector3.Distance(pos, focus), 22f, 55f);
                        lowFov = Mathf.Lerp(lowFov, fov, 1f - Mathf.Exp(-3f * dt));
                        Place(s, pos, focus, lowFov);
                    }
                    break;
                }
                case "high": { // high and wide from the stand, drifting slowly
                    highX = Mathf.SmoothDamp(highX, focus.x * 0.75f, ref highXVel, 1.1f, Mathf.Infinity, dt);
                    Vector3 pos = new Vector3(highX + Mathf.Sin(t * 0.13f) * 2.5f, 11.5f, zSide * (side + 9.5f));
                    Place(s, pos, new Vector3(focus.x * 0.85f, 0.4f, focus.z * 0.4f), 42f);
                    break;
                }
                case "goal": { // behind and above the post the play is heading for, looking up the court
                    float hx = hoopSign * NetballRules.HoopDistance;
                    Vector3 pos = new Vector3(hx + hoopSign * 3.4f, 4.4f, -zSide * 1.6f);
                    Vector3 ring = new Vector3(hx, NetballRules.HoopHeight, 0f);
                    Vector3 look = Vector3.Lerp(ring, focus, 0.6f);
                    look.y = Mathf.Lerp(look.y, 1.4f, 0.5f);
                    Place(s, pos, look, 52f);
                    break;
                }
                case "tight": { // a long lens from the stand, close on the ball; during a shot, on the ring it goes for
                    Vector3 want = cut == NetballMatch.Cutscene.Goal && subject != null ? subject.Position + Vector3.up * 1.1f : tightFocus;
                    if (ball.ShotInFlight) want = new Vector3(Mathf.Sign(ball.LandingPoint.x) * NetballRules.HoopDistance, NetballRules.HoopHeight - 0.5f, 0f);
                    tightLook = Vector3.SmoothDamp(tightLook, want, ref tightLookVel, 0.16f, Mathf.Infinity, dt);
                    Vector3 target = tightLook;
                    Vector3 pos = new Vector3(target.x * 0.9f, 4.8f, zSide * (side + 11f));
                    Place(s, pos, target + Vector3.down * 0.1f, FovFor(3.6f, Vector3.Distance(pos, target), 6f, 35f));
                    break;
                }
                case "dolly": { // cinematic: knee-height wide lens, tracking the play along the far sideline
                    if (cut == NetballMatch.Cutscene.LineUp) {
                        // Low and close along the line-up, looking up at each player in kit
                        float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((cutTime - 0.2f) / (NetballMatch.LineUpSeconds - 0.6f)));
                        float lx = Mathf.Lerp(-9.6f, 9.6f, u);
                        float lineZ = zSide * 2.2f;
                        Place(s, new Vector3(lx, 0.55f, lineZ + zSide * 2.1f), new Vector3(lx + 0.8f, 1.3f, lineZ), Portrait ? 58f : 40f);
                        break;
                    }
                    float x = Mathf.Lerp(lowX, focus.x, 0.6f) * 0.8f;
                    Vector3 pos = new Vector3(x + Mathf.Sin(t * 0.21f) * 1.5f, 0.5f, zSide * (side - 0.6f));
                    Place(s, pos, new Vector3(focus.x, 1.0f, focus.z), 72f);
                    break;
                }
                case "crane": { // cinematic: steep crane shot from high above the play, drifting in
                    if (Portrait) {
                        // Nearly straight down with the court's length running up the screen. Kept under 15 m: higher,
                        // the arena roof edge comes into the frame
                        Vector3 c = new Vector3(Mathf.Clamp(focus.x * 0.8f, -4f, 4f), 0f, 0f);
                        Vector3 above = c + new Vector3(0f, 14.2f + Mathf.Sin(t * 0.17f) * 0.5f, zSide * 1.5f);
                        Place(s, above, c, 80f, Vector3.right);
                        break;
                    }
                    Vector3 pos = new Vector3(focus.x * 0.6f, 15.5f + Mathf.Sin(t * 0.17f) * 1.2f, focus.z + zSide * 4.5f);
                    Place(s, pos, new Vector3(focus.x, 0.6f, focus.z), 48f);
                    break;
                }
                case "orbit": { // cinematic: slow circle around the play at chest height
                    float a = t * 0.32f;
                    bool scorer = cut == NetballMatch.Cutscene.Goal && subject != null;
                    Vector3 at = scorer ? subject.Position + Vector3.up * 1.1f : focus + Vector3.up * 1.1f;
                    Vector3 pos = at + new Vector3(Mathf.Cos(a), 0.25f, Mathf.Sin(a)) * (scorer ? 2.8f : 3.4f);
                    Place(s, pos, at, 44f);
                    break;
                }
                case "chase": { // cinematic: behind the play at shoulder height, facing the goal it attacks. On a turnover it
                                // swings round through the camera's own sideline (side-on half way), never through the play
                    float want = hoopSign > 0f ? ChaseSide : Mathf.PI - ChaseSide;
                    chaseAngle = Mathf.SmoothDamp(chaseAngle, want, ref chaseVel, 0.9f, Mathf.Infinity, dt);
                    bool scorer = cut == NetballMatch.Cutscene.Goal && subject != null;
                    Vector3 at = scorer ? subject.Position + Vector3.up * 1.1f : tightFocus;
                    Vector3 ahead = new Vector3(Mathf.Cos(chaseAngle), 0f, -zSide * Mathf.Sin(chaseAngle));
                    Vector3 pos = at - ahead * (scorer ? 3.2f : 4.4f);
                    pos.y = 2.35f;
                    Vector3 look = at + ahead * 2.2f;
                    look.y = 1.05f;
                    Place(s, pos, look, Portrait ? 64f : 50f);
                    break;
                }
                case "ring": { // cinematic: behind and above the ring of the goal the play is heading for, looking out past
                               // the net at the shooter. During a shot at this ring it frames the ball and the ring together
                               // (a netball shot loops up to about 5.5 m, well over the ring)
                    float hx = hoopSign * NetballRules.HoopDistance;
                    Vector3 ring = new Vector3(hx, NetballRules.HoopHeight, 0f);
                    // Close behind the ring and off to one side: further back, the goal post stands in front of the lens
                    Vector3 pos = new Vector3(hx + hoopSign * 1.3f, NetballRules.HoopHeight + 0.22f, -zSide * 0.55f);
                    Vector3 target = cut == NetballMatch.Cutscene.Goal && subject != null ? subject.Position + Vector3.up * 1.1f : tightFocus;
                    Vector3 look;
                    float fov;
                    if (ball.ShotInFlight && Mathf.Sign(ball.LandingPoint.x) == hoopSign) {
                        Vector3 toRing = (ring - pos).normalized, toBall = (ball.Position - pos).normalized;
                        look = pos + (toRing + toBall).normalized * 5f;
                        fov = Mathf.Clamp(Vector3.Angle(toRing, toBall) * (Portrait ? 1.0f : 1.6f) + 22f, 44f, 80f);
                    }
                    else {
                        look = target;
                        look.y = Mathf.Lerp(target.y, 1.0f, 0.5f);
                        look = Vector3.Lerp(look, ring, 0.15f);   // the ring stays in the shot
                        fov = FovFor(Portrait ? 7.5f : 5.0f, Vector3.Distance(pos, target), 40f, 78f);
                    }
                    ringLook = Vector3.SmoothDamp(ringLook, look, ref ringLookVel, 0.12f, Mathf.Infinity, dt);
                    ringFov = Mathf.Lerp(ringFov, fov, 1f - Mathf.Exp(-6f * dt));
                    Place(s, pos, ringLook, ringFov);
                    break;
                }
            }
        }
    }

    const float ChaseSide = 0.42f;   // radians off straight-behind toward the camera's sideline, so the play has some depth

    // =========================================================
    //  THE CONTROLS: the player's team as Jamaica with the touch controls on screen. The bots play that side too, so it
    //  moves; the HUD is what a phone shows. Recorded from the Game view at 30 fps
    // =========================================================

    static void BeginHud(NetballMatch m) {
        match = m;
        ball = m.Ball;
        matchFrames = Mathf.RoundToInt(float.Parse(Arg("secs", "20"), System.Globalization.CultureInfo.InvariantCulture) * Fps);
        frame = written = failed = 0;
        TakeOver();
        string dir = Path.Combine(OutRoot, "hud");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        ReleaseBuilder.Log("video: controls match, screen " + Screen.width + "x" + Screen.height);
        mode = Mode.Match;
    }

    static void HudFrame() {
        if (match.CurrentCutscene == NetballMatch.Cutscene.LineUp) {
            match.SkipCutscene();
            return;
        }
        if (frame >= matchFrames) {
            ReleaseBuilder.Log("video: controls recorded");
            mode = Mode.Idle;
            finished = true;
            return;
        }
        if (frame % 2 == 0) {
            ScreenCapture.CaptureScreenshot(Path.Combine(OutRoot, "hud", "hud_" + (frame / 2).ToString("00000") + ".png"));
            written++;
        }
        frame++;
    }

    // =========================================================
    //  MENUS: each screen is opened, given a moment, then recorded from the Game view at 30 fps
    // =========================================================

    static void StartMenus(GameSession session) {
        session.Settings.bodyIndex = BodyFemale;
        session.Economy.SetCountry(Red);
        menuPlan.Clear();
        menuPlan.Add(new MenuShot { name = "menu", action = () => Menu("ShowMain"), wait = 420, frames = 300 });
        menuPlan.Add(new MenuShot { name = "team", action = () => Menu("ShowTeamSettings"), wait = 90, frames = 240 });
        menuPlan.Add(new MenuShot { name = "play", action = () => Menu("ShowPlay"), wait = 45, frames = 150 });
        menuPlan.Add(new MenuShot { name = "offline", action = () => Menu("ShowOffline"), wait = 45, frames = 180 });
        menuPlan.Add(new MenuShot { name = "rules", action = () => Menu("ShowMatchRules"), wait = 45, frames = 180 });
        menuPlan.Add(new MenuShot { name = "online", action = () => Menu("ShowOnline"), wait = 45, frames = 150 });
        menuPlan.Add(new MenuShot { name = "lan", action = () => Menu("ShowLan"), wait = 45, frames = 150 });
        menuPlan.Add(new MenuShot { name = "shop", action = () => Menu("ShowShop"), wait = 90, frames = 240 });
        menuPlan.Add(new MenuShot { name = "settings", action = () => Menu("ShowSettings"), wait = 45, frames = 150 });
        menuIndex = menuFrame = 0;
        written = failed = 0;
        string dir = Path.Combine(OutRoot, "menus");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        SceneManager.LoadScene(GameSession.MenuScene);
        mode = Mode.Menus;
    }

    static void Menu(string method) {
        var menu = UnityEngine.Object.FindAnyObjectByType<MainMenu>();
        var m = typeof(MainMenu).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (menu == null || m == null) {
            ReleaseBuilder.Log("video: menu " + method + " not found");
            return;
        }
        m.Invoke(menu, null);
    }

    static void MenuFrame() {
        if (menuIndex >= menuPlan.Count) {
            ReleaseBuilder.Log("video: menus recorded, " + written + " frames");
            mode = Mode.Idle;
            finished = true;
            return;
        }
        MenuShot shot = menuPlan[menuIndex];
        // The screen is opened part way through its wait, so the first screen's action runs once the menu has loaded
        if (menuFrame == shot.wait / 2 && shot.action != null) shot.action();
        if (menuFrame >= shot.wait && (menuFrame - shot.wait) % 2 == 0) {
            int n = (menuFrame - shot.wait) / 2;
            ScreenCapture.CaptureScreenshot(Path.Combine(OutRoot, "menus", shot.name + "_" + n.ToString("00000") + ".png"));
            written++;
        }
        menuFrame++;
        if (menuFrame >= shot.wait + shot.frames) {
            menuIndex++;
            menuFrame = 0;
        }
    }
}
