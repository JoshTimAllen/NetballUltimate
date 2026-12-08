using System;
using UnityEngine;

// Guest sign-in. The device id is the token. Anyone can send any device id, so use this for testing and casual play.
[Serializable]
public class DeviceAuthenticator : StarAuthenticator {
    public override StarAuthMethod Method => StarAuthMethod.Guest;

    public override void SignIn(Action<bool, string> done) {
        done?.Invoke(true, SystemInfo.deviceUniqueIdentifier);
    }

    public override void Validate(string token, Action<StarAuthResult> done) {
        bool ok = !string.IsNullOrEmpty(token);
        done?.Invoke(new StarAuthResult {
            Success = ok,
            Name = ok ? "Guest " + token.Substring(0, Mathf.Min(4, token.Length)) : "",
            Reason = ok ? "" : "Missing device id"
        });
    }
}

// Email and password. The client sends both. The server checks them with CheckCredentials, which your server code sets.
// This class stores no accounts. Connect it to your own database or auth service. Passwords travel inside the message,
// so use wss:// in production.
[Serializable]
public class EmailPasswordAuthenticator : StarAuthenticator {
    // Server hook: check(email, password, done(success, displayName)). Left null, every sign-in is refused.
    [NonSerialized] public Action<string, string, Action<bool, string>> CheckCredentials;

    [NonSerialized] string email;
    [NonSerialized] string password;

    public override StarAuthMethod Method => StarAuthMethod.EmailPassword;

    // Client: set the login from your sign-in screen before StarNet.Connect.
    public void SetCredentials(string email, string password) {
        this.email = email;
        this.password = password;
    }

    public override void SignIn(Action<bool, string> done) {
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) {
            done?.Invoke(false, "");
            return;
        }
        done?.Invoke(true, JsonUtility.ToJson(new StarEmailCredentials { email = email, password = password }));
    }

    public override void Validate(string token, Action<StarAuthResult> done) {
        if (CheckCredentials == null) {
            done?.Invoke(new StarAuthResult { Success = false, Reason = "Email sign-in isn't set up on this server" });
            return;
        }
        StarEmailCredentials credentials;
        try {
            credentials = JsonUtility.FromJson<StarEmailCredentials>(token);
        }
        catch (Exception) {
            done?.Invoke(new StarAuthResult { Success = false, Reason = "Bad email sign-in" });
            return;
        }
        CheckCredentials(credentials.email, credentials.password, (ok, displayName) => {
            done?.Invoke(new StarAuthResult {
                Success = ok,
                Name = string.IsNullOrEmpty(displayName) ? credentials.email : displayName,
                Reason = ok ? "" : "Wrong email or password"
            });
        });
    }
}

[Serializable]
public class StarEmailCredentials {
    public string email;
    public string password;
}

#pragma warning disable CS0618 // Social is marked obsolete in Unity 6, but it still drives these two platforms.
// Game Center (iOS) and Google Play Games (Android), through Unity's Social API.
// Game Center is built into iOS. Google Play Games needs its plugin, and PlayGamesPlatform.Activate() must run first.
// The token is the platform user id and display name. The server does not verify it yet. Before going live, add the
// Game Center signature check or the Play Games server auth code check inside Validate.
[Serializable]
public abstract class StarSocialAuthenticator : StarAuthenticator {
    public override void SignIn(Action<bool, string> done) {
        Social.localUser.Authenticate(ok => {
            if (!ok) {
                done?.Invoke(false, "");
                return;
            }
            done?.Invoke(true, Social.localUser.id + "\n" + Social.localUser.userName);
        });
    }

    public override void Validate(string token, Action<StarAuthResult> done) {
        int split = string.IsNullOrEmpty(token) ? -1 : token.IndexOf('\n');
        bool ok = split > 0;
        done?.Invoke(new StarAuthResult {
            Success = ok,
            Name = ok ? token.Substring(split + 1) : "",
            Reason = ok ? "" : "Bad platform sign-in"
        });
    }
}

[Serializable]
public class GameCenterAuthenticator : StarSocialAuthenticator {
    public override StarAuthMethod Method => StarAuthMethod.GameCenter;
}

[Serializable]
public class GooglePlayGamesAuthenticator : StarSocialAuthenticator {
    public override StarAuthMethod Method => StarAuthMethod.GooglePlayGames;
}

#pragma warning restore CS0618
