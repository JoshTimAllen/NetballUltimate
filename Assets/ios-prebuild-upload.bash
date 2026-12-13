#!/bin/bash
# TEMPORARY Cloud Build pre-build script: uploads an iOS build that Cloud Build already made to App Store Connect
# (TestFlight), then stops this build before Unity starts, so no build time goes on rebuilding it.
# It only acts when the target has UPLOAD_EXISTING_BUILD set. Without it, the build carries on as normal.
#
# Build target environment variables:
#   UPLOAD_EXISTING_BUILD   the build number to upload, e.g. 2. Remove it afterwards so builds run normally again.
#   UCB_API_KEY             Build Automation API key (cloud.unity.com > DevOps > Build Automation > Settings)
#   ITUNES_USERNAME, ITUNES_PASSWORD   Apple ID and app-specific password (already set, used by ios-publish-bash.bash)
#   UCB_ORG_ID, UCB_PROJECT_ID, UCB_TARGET_ID   optional: default to this project's "ios" target
# The upload itself is done by ios-publish-bash.bash, the post-build script.

if [ -z "$UPLOAD_EXISTING_BUILD" ]; then
    echo "UPLOAD_EXISTING_BUILD not set: building normally"
    exit 0
fi

host="https://build-api.cloud.unity3d.com"
org="${UCB_ORG_ID:-3799430}"
project="${UCB_PROJECT_ID:-b18d810e-2037-42be-87ea-fd8e503d04cd}"
target="${UCB_TARGET_ID:-ios}"
work="${TMPDIR:-/tmp}/existing-build-upload"

# Ends this build on purpose: a failing pre-build script stops it before Unity runs
stop() {
    echo "$1"
    echo "Stopping this build on purpose so nothing is rebuilt. Remove UPLOAD_EXISTING_BUILD from the target to build normally."
    exit 1
}

[ -n "$UCB_API_KEY" ] || stop "UCB_API_KEY is not set on the build target"
rm -rf "$work"; mkdir -p "$work"

echo "Looking up build $UPLOAD_EXISTING_BUILD of $org/$project/$target..."
code=$(curl -sS -L -o "$work/build.json" -w "%{http_code}" -H "Authorization: Basic $UCB_API_KEY" \
    "$host/api/v1/orgs/$org/projects/$project/buildtargets/$target/builds/$UPLOAD_EXISTING_BUILD?include=links.artifacts")
[ "$code" = "200" ] || stop "Build Automation API answered HTTP $code: $(head -c 400 "$work/build.json")"

# Prints the build's status, then the .ipa's link: an .ipa among the artifacts, else the primary download
info=$(python3 - "$work/build.json" <<'EOF'
import json, sys
b = json.load(open(sys.argv[1]))
links = b.get("links") or {}
def is_ipa(f):
    name = str(f.get("filename") or "") or str(f.get("href") or "").split("?")[0]
    return name.lower().endswith(".ipa")
href = ""
for a in links.get("artifacts") or []:
    for f in a.get("files") or []:
        if not href and f.get("href") and is_ipa(f):
            href = f["href"]
if not href:
    href = (links.get("download_primary") or {}).get("href", "")
print(b.get("buildStatus", "unknown"))
print(href)
EOF
)
status=$(echo "$info" | sed -n 1p)
href=$(echo "$info" | sed -n 2p)
echo "Build $UPLOAD_EXISTING_BUILD status: $status"
[ "$status" = "success" ] || stop "Build $UPLOAD_EXISTING_BUILD didn't succeed, so there's no .ipa to upload"
[ -n "$href" ] || stop "Build $UPLOAD_EXISTING_BUILD has no download link (its artifacts may have expired)"

# A relative link points back at the API, which answers 303 with the signed storage URL as a JSON string in the body
# (no Location header, so curl -L can't follow it)
if [[ "$href" == /* ]]; then
    curl -sS -o "$work/link.json" -H "Authorization: Basic $UCB_API_KEY" "$host$href"
    href=$(python3 -c 'import json, sys; print(json.load(open(sys.argv[1])))' "$work/link.json") \
        || stop "Couldn't read the download link: $(head -c 400 "$work/link.json")"
fi

echo "Downloading the .ipa..."
curl -sS -L --fail -o "$work/build.ipa" "$href" || stop "Download failed"
[ "$(head -c 2 "$work/build.ipa")" = "PK" ] || stop "The download isn't an .ipa (not a zip file)"
echo "Downloaded $(du -h "$work/build.ipa" | cut -f1)"

if UNITY_PLAYER_PATH="$work/build.ipa" bash "$(dirname "$0")/ios-publish-bash.bash" "" "$work" ios; then
    stop "Build $UPLOAD_EXISTING_BUILD uploaded to App Store Connect. It appears in TestFlight once Apple has processed it."
else
    stop "Upload of build $UPLOAD_EXISTING_BUILD failed (see above)"
fi
