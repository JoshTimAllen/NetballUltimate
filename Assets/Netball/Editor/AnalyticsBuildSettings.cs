#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

// Firebase Analytics' starting state on iOS: off until FirebaseService turns it on after the privacy questions, and never
// used for ads. Android's copy is Assets/Plugins/Android/NetballAnalytics.androidlib/AndroidManifest.xml. Keep them matching.
public static class AnalyticsBuildSettings {
    [PostProcessBuild(101)]
    public static void OnPostProcessBuild(BuildTarget target, string path) {
        if (target != BuildTarget.iOS) return;
        string plistPath = Path.Combine(path, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        foreach (string key in new[] {
            "FIREBASE_ANALYTICS_COLLECTION_ENABLED",
            "GOOGLE_ANALYTICS_IDFV_COLLECTION_ENABLED",
            "GOOGLE_ANALYTICS_DEFAULT_ALLOW_AD_STORAGE",
            "GOOGLE_ANALYTICS_DEFAULT_ALLOW_AD_USER_DATA",
            "GOOGLE_ANALYTICS_DEFAULT_ALLOW_AD_PERSONALIZATION_SIGNALS",
            "FirebaseAutomaticScreenReportingEnabled",
        }) plist.root.SetBoolean(key, false);
        plist.WriteToFile(plistPath);
    }
}
#endif
