using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

// Saves the economy as one JSON file in the app's data folder. The file carries a check (an HMAC of its own state), so a
// casual edit is caught. The key ships in the build, so this stops casual edits, not a determined hacker, and an older
// save can still be put back. Anything online needs the server to hold the numbers.
public static class EconomySave {
    const string FileName = "economy.json";
    const string Key = "netball-walker-economy-v1";   // ships in the build: a tamper check, not a secret

    [Serializable]
    class SaveFile {
        public string state;    // the EconomyState as JSON
        public string check;    // HMAC-SHA256 of state, base64
    }

    static string FilePath { get { return Path.Combine(Application.persistentDataPath, FileName); } }

    public static EconomyService Load(DateTime now) {
        string path = FilePath;
        EconomyState state = null;
        try {
            if (File.Exists(path)) state = Read(File.ReadAllText(path));
        }
        catch (Exception e) {
            Debug.LogWarning("[Economy] Could not read " + path + ": " + e.Message);
        }
        if (state == null && File.Exists(path)) {
            // Unreadable or edited: keep the file beside the new one rather than overwriting it
            Debug.LogWarning("[Economy] The save failed its check, so the economy starts fresh. The old file is kept as " + FileName + ".bad");
            try { File.Copy(path, path + ".bad", true); } catch (Exception) { }
        }
        return new EconomyService(state, now);
    }

    public static void Save(EconomyService economy) {
        try {
            string json = JsonUtility.ToJson(economy.State, false);
            var file = new SaveFile { state = json, check = Check(json) };
            // Write beside the save, then swap it in. If the app is killed mid-write, the old save is still whole
            // (a half-written file would fail its check and the player would start again from nothing)
            string path = FilePath, temp = path + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(file, true));
            try {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception) {
                // A platform without an atomic swap: write the save straight over the old one
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
        }
        catch (Exception e) {
            Debug.LogWarning("[Economy] Could not save: " + e.Message);
        }
    }

    // The state, if the file's check matches. Otherwise null.
    static EconomyState Read(string text) {
        SaveFile file = JsonUtility.FromJson<SaveFile>(text);
        if (file == null || string.IsNullOrEmpty(file.state) || file.check != Check(file.state)) return null;
        return JsonUtility.FromJson<EconomyState>(file.state);
    }

    static string Check(string json) {
        using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Key))) {
            return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(json)));
        }
    }
}
