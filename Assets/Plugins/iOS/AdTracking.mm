// iOS App Tracking Transparency, called from Assets/Netball/Ads/AdTracking.cs.
// The prompt's text is NSUserTrackingUsageDescription in Info.plist (added by AdBuildSettings).
#import <Foundation/Foundation.h>
#import <AppTrackingTransparency/AppTrackingTransparency.h>

extern void UnitySendMessage(const char* obj, const char* method, const char* msg);

extern "C" {

int NetballTrackingStatus() {
    if (@available(iOS 14, *)) {
        return (int)[ATTrackingManager trackingAuthorizationStatus];
    }
    return 3; // before iOS 14 there was no prompt: tracking was allowed by default
}

void NetballRequestTracking(const char* gameObject, const char* method) {
    NSString* obj = [NSString stringWithUTF8String:gameObject];
    NSString* meth = [NSString stringWithUTF8String:method];
    if (@available(iOS 14, *)) {
        [ATTrackingManager requestTrackingAuthorizationWithCompletionHandler:^(ATTrackingManagerAuthorizationStatus status) {
            dispatch_async(dispatch_get_main_queue(), ^{
                NSString* value = [NSString stringWithFormat:@"%d", (int)status];
                UnitySendMessage([obj UTF8String], [meth UTF8String], [value UTF8String]);
            });
        }];
    } else {
        UnitySendMessage([obj UTF8String], [meth UTF8String], "3");
    }
}

}
