#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;

public class GameCenterPostProcess {

    // First pass: Configure project settings
    [PostProcessBuild(1)]
    public static void OnPostProcessBuildEarly(BuildTarget target, string pathToBuiltProject) {
        if (target != BuildTarget.iOS) return;

        Debug.Log("🔧 [Early] Configuring iOS project for Game Center...");

        string pbxProjectPath = PBXProject.GetPBXProjectPath(pathToBuiltProject);
        PBXProject pbxProject = new PBXProject();
        pbxProject.ReadFromFile(pbxProjectPath);

#if UNITY_2019_3_OR_NEWER
        string targetGUID = pbxProject.GetUnityMainTargetGuid();
        string frameworkGUID = pbxProject.GetUnityFrameworkTargetGuid();
#else
        string targetGUID = pbxProject.TargetGuidByName("Unity-iPhone");
        string frameworkGUID = targetGUID;
#endif

        // ✅ YOUR ORIGINAL CODE: Add GameKit framework for Game Center
        pbxProject.AddFrameworkToProject(targetGUID, "GameKit.framework", false);

        // ✅ YOUR ORIGINAL CODE: Configure Swift settings
        // CRITICAL FIX: Set to NO to prevent nested Frameworks folder
        pbxProject.SetBuildProperty(targetGUID, "SWIFT_VERSION", "5.0");
        pbxProject.SetBuildProperty(targetGUID, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");

        // Also set on framework target to prevent nesting
        pbxProject.SetBuildProperty(frameworkGUID, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");

        // ✅ YOUR ORIGINAL CODE: Disable bitcode
        pbxProject.SetBuildProperty(targetGUID, "ENABLE_BITCODE", "NO");
        pbxProject.SetBuildProperty(frameworkGUID, "ENABLE_BITCODE", "NO");

        pbxProject.WriteToFile(pbxProjectPath);

        // ✅ YOUR ORIGINAL CODE: Add Game Center capability (entitlement)
        string projectPath = Path.Combine(pathToBuiltProject, "Unity-iPhone.xcodeproj/project.pbxproj");
        string entitlementsFileName = "Unity-iPhone.entitlements";

        var capManager = new ProjectCapabilityManager(projectPath, entitlementsFileName, null, targetGUID);
        capManager.AddGameCenter();
#if !PREMIUM_BUILD
        // Game Center Saved Games stores data in the player's iCloud account. The
        // corresponding iCloud container must also be enabled for the App ID in Apple Developer.
        string bundleIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.iOS);
        if (!string.IsNullOrEmpty(bundleIdentifier)) {
            string iCloudContainer = "iCloud." + bundleIdentifier;
            capManager.AddiCloud(false, true, new[] { iCloudContainer });
            Debug.Log("☁️ iCloud Documents capability enabled for Game Center Saved Games: " + iCloudContainer);
        }
        else {
            Debug.LogWarning("Could not determine the iOS bundle identifier; Game Center cloud saves need an iCloud container entitlement.");
        }
#endif
        capManager.WriteToFile();

        Debug.Log("✅ [Early] Game Center configuration complete.");
        Debug.Log("✅ GameKit.framework added for Game Center");
        Debug.Log("✅ Game Center entitlements added");
    }

    // Second pass: Clean up nested frameworks
    [PostProcessBuild(999)]
    public static void OnPostProcessBuildLate(BuildTarget target, string pathToBuiltProject) {
        if (target != BuildTarget.iOS) return;

        Debug.Log("🧹 [Late] Cleaning up nested Frameworks...");

        CleanupNestedFrameworks(pathToBuiltProject);

        Debug.Log("🎮 iOS Game Center post-build process completed!");
    }

    private static void CleanupNestedFrameworks(string buildPath) {
        // Check multiple possible locations for nested Frameworks
        string[] possiblePaths = new string[] {
            Path.Combine(buildPath, "Frameworks/UnityFramework.framework/Frameworks"),
            Path.Combine(buildPath, "UnityFramework.framework/Frameworks"),
            Path.Combine(buildPath, "AthleticGames.app/Frameworks/UnityFramework.framework/Frameworks")
        };

        bool foundNested = false;

        foreach (string nestedPath in possiblePaths) {
            if (Directory.Exists(nestedPath)) {
                foundNested = true;
                Debug.LogWarning($"⚠️ Found nested Frameworks at: {nestedPath}");

                try {
                    // First, try to move any .framework files to the parent Frameworks folder
                    string parentFrameworks = Path.Combine(buildPath, "Frameworks");
                    if (Directory.Exists(parentFrameworks)) {
                        var frameworkDirs = Directory.GetDirectories(nestedPath, "*.framework");
                        foreach (var framework in frameworkDirs) {
                            string frameworkName = Path.GetFileName(framework);
                            string destPath = Path.Combine(parentFrameworks, frameworkName);

                            if (!Directory.Exists(destPath)) {
                                Debug.Log($"📦 Moving {frameworkName} to correct location...");
                                Directory.Move(framework, destPath);
                            }
                        }
                    }

                    // Now delete the nested Frameworks folder
                    Directory.Delete(nestedPath, true);
                    Debug.Log($"✅ Removed nested Frameworks folder: {nestedPath}");
                }
                catch (System.Exception e) {
                    Debug.LogError($"❌ Failed to clean nested Frameworks: {e.Message}");
                }
            }
        }

        if (!foundNested) {
            Debug.Log("✅ No nested Frameworks folder found.");
        }
    }
}

// Additional cleanup hook for Unity Cloud Build or automated builds
public class FrameworkCleanupPreExport {
    [PostProcessBuild(1000)]
    public static void OnPostProcessScene(BuildTarget target, string path) {
        if (target != BuildTarget.iOS) return;

        // One final cleanup right before export
        Debug.Log("🧹 [Final] Pre-export framework cleanup...");

        string nestedFrameworksPath = Path.Combine(path, "Frameworks/UnityFramework.framework/Frameworks");
        if (Directory.Exists(nestedFrameworksPath)) {
            try {
                Directory.Delete(nestedFrameworksPath, true);
                Debug.Log("✅ [Final] Removed nested Frameworks folder before export.");
            }
            catch (System.Exception e) {
                Debug.LogError($"❌ [Final] Cleanup failed: {e.Message}");
            }
        }
    }
}
#endif
