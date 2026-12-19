#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

// What an iOS build needs for ads, written into the Xcode project after Unity builds it:
// - NSUserTrackingUsageDescription: the text of the tracking prompt (AdTracking). The app crashes on asking without it, and with it
//   App Store Connect expects the App Privacy answers to say the app tracks (Docs/Ads.md).
// - SKAdNetworkItems: the ad networks allowed to measure installs. Paste the full list from the chosen network's docs
//   (Google's list has ~50 IDs); a missing ID means that network's ads earn less.
// - AppTrackingTransparency and AdSupport frameworks, weak-linked.
// The ad network's app ID (e.g. GADApplicationIdentifier) is added by its SDK's own settings, not here.
public static class AdBuildSettings {
    const string TrackingText =
        "Google uses this to show you ads closer to your interests. The game plays the same if you say no.";

    static readonly string[] SkAdNetworkIds = {
        "cstr6suwn9.skadnetwork",   // Google
        // TODO SDK: the rest of the chosen network's (and mediation partners') SKAdNetwork IDs
    };

    [PostProcessBuild(100)]
    public static void OnPostProcessBuild(BuildTarget target, string path) {
        if (target != BuildTarget.iOS) return;

        string plistPath = Path.Combine(path, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        PlistElementDict root = plist.root;
        root.SetString("NSUserTrackingUsageDescription", TrackingText);
        PlistElementArray networks = root["SKAdNetworkItems"] as PlistElementArray ?? root.CreateArray("SKAdNetworkItems");
        foreach (string id in SkAdNetworkIds) {
            networks.AddDict().SetString("SKAdNetworkIdentifier", id);
        }
        plist.WriteToFile(plistPath);

        string projPath = PBXProject.GetPBXProjectPath(path);
        var proj = new PBXProject();
        proj.ReadFromFile(projPath);
        string framework = proj.GetUnityFrameworkTargetGuid();
        proj.AddFrameworkToProject(framework, "AppTrackingTransparency.framework", true);
        proj.AddFrameworkToProject(framework, "AdSupport.framework", true);
        proj.WriteToFile(projPath);
    }
}
#endif
