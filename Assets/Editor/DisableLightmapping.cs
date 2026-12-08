#if UNITY_EDITOR && UNITY_IOS
using UnityEngine;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public class DisableLightmapping : IPreprocessBuildWithReport {
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report) {
        Debug.Log("Disabling all lightmapping for build...");

        // Disable auto-generate globally
        Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;

        // Clear all baked data
        Lightmapping.Clear();
        Lightmapping.ClearDiskCache();
    }

    [InitializeOnLoadMethod]
    static void DisableAutoLightmapping() {
        // Disable auto-generate for all scenes
        Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;

        Debug.Log("✅ Auto lightmapping disabled for Cloud Build");
    }
}
#endif