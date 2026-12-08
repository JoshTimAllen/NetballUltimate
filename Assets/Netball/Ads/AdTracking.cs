using System;
using System.Runtime.InteropServices;
using UnityEngine;

// iOS App Tracking Transparency: the "Allow Netball Ultimate to track your activity..." prompt. Apple requires it before
// the advertising ID (IDFA) is read, and ads earn noticeably more for players who allow it. The native half is
// Assets/Plugins/iOS/AdTracking.mm; the prompt's text is NSUserTrackingUsageDescription, set by AdBuildSettings.
// On Android and in the Editor this does nothing and reports NotDetermined.
public static class AdTracking {
    public enum Status { NotDetermined = 0, Restricted = 1, Denied = 2, Authorized = 3 }

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")] static extern int NetballTrackingStatus();
    [DllImport("__Internal")] static extern void NetballRequestTracking(string gameObject, string method);
#endif

    static Action<Status> pending;

    public static Status CurrentStatus {
        get {
#if UNITY_IOS && !UNITY_EDITOR
            return (Status)NetballTrackingStatus();
#else
            return Status.NotDetermined;
#endif
        }
    }

    // True when the prompt can still be shown (iOS only, and only once: iOS never shows it a second time)
    public static bool CanAsk {
        get {
#if UNITY_IOS && !UNITY_EDITOR
            return CurrentStatus == Status.NotDetermined;
#else
            return false;
#endif
        }
    }

    public static void Request(Action<Status> done) {
        if (!CanAsk) {
            done?.Invoke(CurrentStatus);
            return;
        }
#if UNITY_IOS && !UNITY_EDITOR
        pending = done;
        // The answer comes back through UnitySendMessage to the AdService object
        NetballRequestTracking(AdService.Ensure().gameObject.name, "OnTrackingAnswer");
#endif
    }

    // Called by AdService.OnTrackingAnswer
    public static void Answered(string status) {
        var done = pending;
        pending = null;
        int.TryParse(status, out int value);
        done?.Invoke((Status)value);
    }
}
