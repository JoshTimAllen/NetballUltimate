using System;

// Which sign-in method a player used. It travels as one byte in the auth request.
public enum StarAuthMethod : byte {
    Guest = 0,
    EmailPassword = 1,
    GooglePlayGames = 2,
    GameCenter = 3
}

public struct StarAuthResult {
    public bool Success;
    public string Name;
    public string Reason;
}

// One sign-in option, the same idea as a transport. Clients call SignIn to get a token and send it to the server.
// The server calls Validate to check that token. To add an option, subclass this and list the new class on StarNet:
// clientAuthenticator for the client, allowedAuthenticators for the server.
[Serializable]
public abstract class StarAuthenticator {
    public abstract StarAuthMethod Method { get; }

    // Client: produce the token to send. done(success, token). Platform SDKs may call back later.
    public abstract void SignIn(Action<bool, string> done);

    // Server: check a token. Call done exactly once. It may be called later.
    public abstract void Validate(string token, Action<StarAuthResult> done);

    public virtual void SignOut() { }
}
