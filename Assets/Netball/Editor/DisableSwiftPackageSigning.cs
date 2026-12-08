#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;

// Copied from Athletic Games. Swift packages pulled in by plugins fail to archive when Xcode tries to sign them,
// so signing is turned off at project level and set only on the two Unity targets.
// Athletic Games hard-coded its own provisioning profile. Netball reads its profile from
// Player Settings > iOS > Signing (Manual: the App Store profile for com.JoshTimAllen.NetballUltimate).
// With no profile set there, the Unity targets use Automatic signing with the team below.
public class DisableSwiftPackageSigning {
    const string TeamId = "JQ8ZF3V63Z";
    const string CodeSignIdentity = "iPhone Distribution";

    [PostProcessBuild(999)]
    public static void OnPostProcessBuild(BuildTarget target, string buildPath) {
        if (target != BuildTarget.iOS) return;

        string teamId = string.IsNullOrEmpty(PlayerSettings.iOS.appleDeveloperTeamID) ? TeamId : PlayerSettings.iOS.appleDeveloperTeamID;
        string provisioningProfile = PlayerSettings.iOS.iOSManualProvisioningProfileID;
        bool manual = !string.IsNullOrEmpty(provisioningProfile);

        string xcconfigPath = Path.Combine(buildPath, "SPMCodeSigning.xcconfig");
        File.WriteAllText(xcconfigPath,
            "CODE_SIGNING_ALLOWED = NO\n" +
            "CODE_SIGNING_REQUIRED = NO\n" +
            "CODE_SIGN_IDENTITY =\n"
        );

        string pbxPath = PBXProject.GetPBXProjectPath(buildPath);
        var project = new PBXProject();
        project.ReadFromFile(pbxPath);

        string mainTarget = project.GetUnityMainTargetGuid();
        string frameworkTarget = project.GetUnityFrameworkTargetGuid();

        // Project level (covers the Swift package targets)
        string projectGuid = project.ProjectGuid();
        project.AddFile("SPMCodeSigning.xcconfig", "SPMCodeSigning.xcconfig");
        project.SetBuildProperty(projectGuid, "CODE_SIGNING_ALLOWED", "NO");
        project.SetBuildProperty(projectGuid, "CODE_SIGNING_REQUIRED", "NO");

        foreach (string t in new[] { mainTarget, frameworkTarget }) {
            project.SetBuildProperty(t, "DEVELOPMENT_TEAM", teamId);
            project.SetBuildProperty(t, "CODE_SIGNING_ALLOWED", "YES");
            project.SetBuildProperty(t, "CODE_SIGNING_REQUIRED", "YES");
            if (manual) {
                project.SetBuildProperty(t, "CODE_SIGN_STYLE", "Manual");
                project.SetBuildProperty(t, "CODE_SIGN_IDENTITY", CodeSignIdentity);
                project.SetBuildProperty(t, "PROVISIONING_PROFILE", provisioningProfile);
            }
            else {
                project.SetBuildProperty(t, "CODE_SIGN_STYLE", "Automatic");
            }
        }

        project.WriteToFile(pbxPath);
        Debug.Log(manual
            ? $"[iOS] Manual signing, team {teamId}, profile {provisioningProfile}"
            : $"[iOS] No provisioning profile in Player Settings: Automatic signing, team {teamId}");
    }
}
#endif
