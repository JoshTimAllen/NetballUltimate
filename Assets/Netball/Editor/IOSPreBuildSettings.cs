using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Before an iOS build:
// - Bundle ID: the project had none for iOS (it fell back to com.DefaultCompany.Netball), so it's set to match Android.
// - Team ID: Josh's Apple team, same as Athletic Games, if none is set.
// Athletic Games' DisableLightmapping.cs isn't copied: Unity 6 has no auto lightmap bake (giWorkflowMode is obsolete).
public class IOSPreBuildSettings : IPreprocessBuildWithReport {
    const string BundleId = "com.JoshTimAllen.NetballUltimate";
    const string TeamId = "JQ8ZF3V63Z";

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report) {
        if (report.summary.platform != BuildTarget.iOS) return;

        string current = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS);
        if (string.IsNullOrEmpty(current) || current.Contains("DefaultCompany")) {
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, BundleId);
            Debug.Log($"[iOS] Bundle ID {current} -> {BundleId}");
        }

        if (string.IsNullOrEmpty(PlayerSettings.iOS.appleDeveloperTeamID)) {
            PlayerSettings.iOS.appleDeveloperTeamID = TeamId;
            Debug.Log($"[iOS] Team ID set to {TeamId}");
        }
    }
}
