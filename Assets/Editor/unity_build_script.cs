using UnityEditor;
using System.Linq;

public class BuildScript {
    public static void BuildIos() {
        Build("iOS", BuildTarget.iOS);
    }

    /// <summary>
    /// Builds a release app bundle. Signing comes from the environment so it works on any machine:
    /// ANDROID_KEYSTORE_PATH, ANDROID_KEYSTORE_PASS, ANDROID_KEYALIAS_NAME and ANDROID_KEYALIAS_PASS.
    /// Without them it uses the keystore already set in Player Settings.
    /// </summary>
    public static void BuildAndroid() {
        string originalKeystore = PlayerSettings.Android.keystoreName;
        string originalAlias = PlayerSettings.Android.keyaliasName;
        string keystorePath = System.Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PATH");
        if (!string.IsNullOrEmpty(keystorePath)) {
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = keystorePath;
            PlayerSettings.Android.keystorePass = System.Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PASS");
            PlayerSettings.Android.keyaliasName = System.Environment.GetEnvironmentVariable("ANDROID_KEYALIAS_NAME");
            PlayerSettings.Android.keyaliasPass = System.Environment.GetEnvironmentVariable("ANDROID_KEYALIAS_PASS");
        }
        EditorUserBuildSettings.buildAppBundle = true;
        try {
            Build("Builds/Android/AthleticGames.aab", BuildTarget.Android);
        }
        finally {
            // Keeps this machine's path out of ProjectSettings.
            PlayerSettings.Android.keystoreName = originalKeystore;
            PlayerSettings.Android.keyaliasName = originalAlias;
        }
    }

    static void Build(string location, BuildTarget target) {
        string[] scenes = EditorBuildSettings.scenes
            .Where(scene => scene.enabled)
            .Select(scene => scene.path)
            .ToArray();

        BuildPlayerOptions buildPlayerOptions = new BuildPlayerOptions {
            scenes = scenes,
            locationPathName = location,
            target = target,
            options = BuildOptions.None
        };

        var report = BuildPipeline.BuildPlayer(buildPlayerOptions);

        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) {
            throw new System.Exception("Build failed");
        }
    }
}
#if UNITY_IOS
// In an Editor script
[InitializeOnLoad]
public class PreBuildLightingSetup {
    static PreBuildLightingSetup() {
        BuildPlayerWindow.RegisterBuildPlayerHandler(BuildPlayerHandler);
    }

    static void BuildPlayerHandler(BuildPlayerOptions options) {
        // Ensure CPU lightmapper is set
        Lightmapping.TryGetLightingSettings(out var settings);
        if (settings != null) {
            // Settings adjustments here if needed
        }
    }

}
#endif