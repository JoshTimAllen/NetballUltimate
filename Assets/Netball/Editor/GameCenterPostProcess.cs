#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;

// Copied from Athletic Games. Sign-in uses Game Center on iOS (GameCenterAuthenticator in StarAuthenticators.cs).
// Netball has no Game Center saved games, so the iCloud container from Athletic Games is left out:
// adding it would need iCloud turned on for the App ID or signing fails.
public class GameCenterPostProcess {

    // First pass: GameKit, Swift settings, bitcode off, Game Center entitlement
    [PostProcessBuild(1)]
    public static void OnPostProcessBuildEarly(BuildTarget target, string pathToBuiltProject) {
        if (target != BuildTarget.iOS) return;

        string pbxProjectPath = PBXProject.GetPBXProjectPath(pathToBuiltProject);
        var pbxProject = new PBXProject();
        pbxProject.ReadFromFile(pbxProjectPath);

        string targetGUID = pbxProject.GetUnityMainTargetGuid();
        string frameworkGUID = pbxProject.GetUnityFrameworkTargetGuid();

        pbxProject.AddFrameworkToProject(targetGUID, "GameKit.framework", false);

        // NO on both targets stops the nested Frameworks folder inside UnityFramework (App Store rejects it)
        pbxProject.SetBuildProperty(targetGUID, "SWIFT_VERSION", "5.0");
        pbxProject.SetBuildProperty(targetGUID, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");
        pbxProject.SetBuildProperty(frameworkGUID, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");

        pbxProject.SetBuildProperty(targetGUID, "ENABLE_BITCODE", "NO");
        pbxProject.SetBuildProperty(frameworkGUID, "ENABLE_BITCODE", "NO");

        pbxProject.WriteToFile(pbxProjectPath);

        var capManager = new ProjectCapabilityManager(pbxProjectPath, "Unity-iPhone.entitlements", null, targetGUID);
        capManager.AddGameCenter();
        capManager.WriteToFile();

        Debug.Log("[iOS] GameKit.framework and Game Center entitlement added");
    }

    // Last pass: remove a nested Frameworks folder inside UnityFramework.framework if one was made
    [PostProcessBuild(999)]
    public static void OnPostProcessBuildLate(BuildTarget target, string pathToBuiltProject) {
        if (target != BuildTarget.iOS) return;
        CleanupNestedFrameworks(pathToBuiltProject);
    }

    static void CleanupNestedFrameworks(string buildPath) {
        string[] possiblePaths = {
            Path.Combine(buildPath, "Frameworks/UnityFramework.framework/Frameworks"),
            Path.Combine(buildPath, "UnityFramework.framework/Frameworks"),
        };

        bool foundNested = false;
        foreach (string nestedPath in possiblePaths) {
            if (!Directory.Exists(nestedPath)) continue;
            foundNested = true;
            Debug.LogWarning($"[iOS] Found nested Frameworks at: {nestedPath}");
            try {
                // Move any .framework up to the top Frameworks folder, then delete the nested one
                string parentFrameworks = Path.Combine(buildPath, "Frameworks");
                if (Directory.Exists(parentFrameworks)) {
                    foreach (string framework in Directory.GetDirectories(nestedPath, "*.framework")) {
                        string destPath = Path.Combine(parentFrameworks, Path.GetFileName(framework));
                        if (!Directory.Exists(destPath)) Directory.Move(framework, destPath);
                    }
                }
                Directory.Delete(nestedPath, true);
                Debug.Log($"[iOS] Removed nested Frameworks folder: {nestedPath}");
            }
            catch (System.Exception e) {
                Debug.LogError($"[iOS] Failed to clean nested Frameworks: {e.Message}. Delete it by hand before upload.");
            }
        }
        if (!foundNested) Debug.Log("[iOS] No nested Frameworks folder found.");
    }
}
#endif
