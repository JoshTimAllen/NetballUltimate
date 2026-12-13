#!/bin/bash
# Unity Cloud Build post-build script for the iOS target (target setting: Post-build script = Assets/ios-publish-bash.bash).
# Uploads the signed .ipa to App Store Connect; it shows up in TestFlight once Apple has processed it.
# ITUNES_USERNAME (Apple ID) and ITUNES_PASSWORD (an app-specific password) come from the target's environment variables.
# Cloud Build calls it as: ios-publish-bash.bash <Xcode project dir> <output dir, .build/last/<target>> <platform>

echo "Uploading IPA to App Store Connect..."

ipa=""
for candidate in "$UNITY_PLAYER_PATH" "$2/build.ipa" "$WORKSPACE/.build/last/$TARGET_NAME/build.ipa"; do
    if [ -n "$candidate" ] && [ -f "$candidate" ]; then ipa="$candidate"; break; fi
done
if [ -z "$ipa" ] && [ -d "$2" ]; then
    ipa=$(find "$2" -maxdepth 2 -name "*.ipa" | head -n 1)
fi

if [ -z "$ipa" ]; then
    # The archive failed. The build log filters out Xcode's own error lines, so print them from the raw log.
    echo "No IPA found (output dir: $2): the Xcode archive failed. Errors from the raw xcodebuild log:"
    for log in "$HOME"/Library/Logs/gym/*.log; do
        [ -f "$log" ] || continue
        echo "---- $log"
        grep -nE "error:|Undefined symbols|referenced from|rovisioning profile|requires a development team|doesn't (include|support|match)|No (profiles|signing certificate)|entitlement" "$log" | cut -c1-600 | head -80
        echo "---- last lines"
        tail -n 40 "$log" | cut -c1-600
    done
    exit 0
fi

if [ -z "$ITUNES_USERNAME" ] || [ -z "$ITUNES_PASSWORD" ]; then
    echo "Upload skipped: set ITUNES_USERNAME and ITUNES_PASSWORD in the build target's environment variables"
    exit 1
fi

echo "IPA: $ipa"
output=$(xcrun altool --upload-app -t ios -f "$ipa" -u "$ITUNES_USERNAME" -p "$ITUNES_PASSWORD" 2>&1)
status=$?
echo "$output"
# altool can print an ERROR and still exit 0, so check its output as well as the exit code
if [ $status -ne 0 ] || echo "$output" | grep -q -E "ERROR|error:"; then
    echo "Upload to App Store Connect failed"
    exit 1
fi
echo "Upload to App Store Connect finished. The build appears in TestFlight once Apple has processed it."
