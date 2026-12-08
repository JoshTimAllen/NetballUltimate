#if UNITY_IOS
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;
using System.Diagnostics;
using System.IO;

public class PostBuildCleanup {

    [PostProcessBuild(1001)] // Run last
    public static void OnPostProcessBuild(BuildTarget target, string pathToBuiltProject) {
        if (target != BuildTarget.iOS) return;

        // ✅ ADD IAP Capability
        AddIAPCapability(pathToBuiltProject);

        UnityEngine.Debug.Log("🔍 Checking for nested Frameworks issue...");

        // Use shell command to find and remove nested Frameworks
        string frameworkPath = Path.Combine(pathToBuiltProject, "Frameworks/UnityFramework.framework");
        string nestedPath = Path.Combine(frameworkPath, "Frameworks");

        if (Directory.Exists(nestedPath)) {
            UnityEngine.Debug.LogWarning($"⚠️ FOUND NESTED FRAMEWORKS AT: {nestedPath}");

            // Try C# deletion first
            try {
                Directory.Delete(nestedPath, true);
                UnityEngine.Debug.Log("✅ Successfully removed nested Frameworks using C#");
                return;
            }
            catch (System.Exception e) {
                UnityEngine.Debug.LogWarning($"⚠️ C# deletion failed: {e.Message}. Trying shell command...");
            }

            // Fallback to shell command
            try {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "/bin/bash";
                psi.Arguments = $"-c \"rm -rf '{nestedPath}'\"";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                Process process = Process.Start(psi);
                process.WaitForExit();

                if (process.ExitCode == 0) {
                    UnityEngine.Debug.Log("✅ Successfully removed nested Frameworks using shell command");
                }
                else {
                    string error = process.StandardError.ReadToEnd();
                    UnityEngine.Debug.LogError($"❌ Shell command failed: {error}");
                }
            }
            catch (System.Exception e) {
                UnityEngine.Debug.LogError($"❌ Shell cleanup failed: {e.Message}");
                UnityEngine.Debug.LogError("⚠️ MANUAL CLEANUP REQUIRED BEFORE UPLOAD!");
            }
        }
        else {
            UnityEngine.Debug.Log("✅ No nested Frameworks detected - build is clean!");
        }

        // Also check the .app bundle if it exists
        string appPath = Path.Combine(pathToBuiltProject, "AthleticGames.app/Frameworks/UnityFramework.framework/Frameworks");
        if (Directory.Exists(appPath)) {
            UnityEngine.Debug.LogWarning($"⚠️ FOUND NESTED FRAMEWORKS IN APP: {appPath}");
            try {
                Directory.Delete(appPath, true);
                UnityEngine.Debug.Log("✅ Cleaned nested Frameworks from .app bundle");
            }
            catch (System.Exception e) {
                UnityEngine.Debug.LogError($"❌ Failed to clean .app bundle: {e.Message}");
            }
        }
    }

    // ✅ NEW METHOD - Add IAP Capability
    private static void AddIAPCapability(string pathToBuiltProject) {
        string projectPath = pathToBuiltProject + "/Unity-iPhone.xcodeproj/project.pbxproj";
        PBXProject project = new PBXProject();
        project.ReadFromFile(projectPath);

        string targetGuid = project.GetUnityMainTargetGuid();
        
        // Add In-App Purchase capability
        project.AddCapability(targetGuid, PBXCapabilityType.InAppPurchase);
        
        project.WriteToFile(projectPath);
        project.AddFrameworkToProject(targetGuid, "StoreKit.framework", false);
        
        UnityEngine.Debug.Log("✅ Added In-App Purchase capability");
    }
}
#endif

