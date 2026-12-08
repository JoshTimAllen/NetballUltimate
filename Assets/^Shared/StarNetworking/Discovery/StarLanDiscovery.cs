using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

// A host you can find on the local network without typing its address. A host broadcasts its name and game port about once
// a second. A searching device listens and keeps a list of the hosts it hears from, and a host that stops broadcasting drops
// off the list after a few seconds. Discovery only finds hosts on the same local network. Across the internet, join by address.
public struct StarLanHost {
    public string Address;
    public string Name;
    public ushort Port;
}

public class StarLanDiscovery : MonoBehaviour {
    public const ushort DiscoveryPort = 7780;   // UDP, for the broadcasts. The game port is separate
    const string Tag = "STAR-LAN";
    const float BroadcastInterval = 1f;
    const float ExpireAfter = 3f;
    const int MaxNameLength = 24;

    // The hosts heard from right now. Changes raise HostsChanged
    public readonly List<StarLanHost> Hosts = new List<StarLanHost>();
    public event Action HostsChanged;

    UdpClient sender;             // set while advertising
    UdpClient listener;           // set while searching
    float broadcastTimer;
    string advertisedName = "";
    ushort advertisedPort;
    bool warnedAboutSend;

    class Entry {
        public StarLanHost Host;
        public float LastHeard;
    }
    readonly List<Entry> entries = new List<Entry>();

    // Starts broadcasting this host. The name is shown to searching devices, and the port is the game port they connect to
    public void Advertise(string name, ushort gamePort) {
        StopAdvertising();
        advertisedName = CleanName(name);
        advertisedPort = gamePort;
        try {
            sender = new UdpClient { EnableBroadcast = true };
            broadcastTimer = BroadcastInterval;   // send at once, not after the first interval
        }
        catch (SocketException e) {
            Debug.LogWarning("StarNet: couldn't open LAN discovery to advertise: " + e.Message, this);
        }
    }

    public void StopAdvertising() {
        if (sender != null) {
            sender.Close();
            sender = null;
        }
    }

    // Starts listening for hosts. Call StopSearching to close the listener again
    public void StartSearching() {
        if (listener != null) return;
        try {
            listener = new UdpClient(DiscoveryPort);
        }
        catch (SocketException e) {
            Debug.LogWarning("StarNet: couldn't listen for LAN games on port " + DiscoveryPort + ": " + e.Message, this);
        }
    }

    public void StopSearching() {
        if (listener != null) {
            listener.Close();
            listener = null;
        }
        entries.Clear();
        RefreshHosts();
    }

    void Update() {
        // Unscaled time, so the broadcasts and the list keep working while the game is paused
        float dt = Time.unscaledDeltaTime;

        if (sender != null) {
            broadcastTimer += dt;
            if (broadcastTimer >= BroadcastInterval) {
                broadcastTimer = 0f;
                SendBroadcast();
            }
        }

        if (listener != null) ReadBroadcasts();
        ExpireHosts();
    }

    void SendBroadcast() {
        byte[] data = Encoding.UTF8.GetBytes(Tag + "|" + advertisedName + "|" + advertisedPort);
        try {
            sender.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }
        catch (SocketException e) {
            // A device with no network connection can't send. Say so once, not every second
            if (!warnedAboutSend) {
                warnedAboutSend = true;
                Debug.LogWarning("StarNet: LAN broadcast failed: " + e.Message, this);
            }
        }
    }

    void ReadBroadcasts() {
        while (listener.Available > 0) {
            var from = new IPEndPoint(IPAddress.Any, 0);
            byte[] data = listener.Receive(ref from);

            string[] parts = Encoding.UTF8.GetString(data).Split('|');
            if (parts.Length != 3 || parts[0] != Tag) continue;
            if (!ushort.TryParse(parts[2], out ushort port)) continue;

            Hear(from.Address.ToString(), parts[1], port);
        }
    }

    // A broadcast from a host: add it to the list, or refresh its entry
    void Hear(string address, string name, ushort port) {
        float now = Time.unscaledTime;
        Entry entry = entries.Find(e => e.Host.Address == address && e.Host.Port == port);
        if (entry != null) {
            entry.LastHeard = now;
            if (entry.Host.Name == name) return;
            entry.Host.Name = name;
        }
        else {
            entries.Add(new Entry { Host = new StarLanHost { Address = address, Name = name, Port = port }, LastHeard = now });
        }
        RefreshHosts();
    }

    void ExpireHosts() {
        if (entries.Count == 0) return;
        float now = Time.unscaledTime;
        bool removed = entries.RemoveAll(e => now - e.LastHeard > ExpireAfter) > 0;
        if (removed) RefreshHosts();
    }

    void RefreshHosts() {
        Hosts.Clear();
        foreach (var entry in entries) Hosts.Add(entry.Host);
        HostsChanged?.Invoke();
    }

    // Removes characters that would break the broadcast, and keeps the name short enough to show in a list
    static string CleanName(string name) {
        if (string.IsNullOrWhiteSpace(name)) name = "MATCH";
        var clean = new StringBuilder();
        foreach (char c in name) {
            if (c == '|' || char.IsControl(c)) continue;
            clean.Append(c);
            if (clean.Length >= MaxNameLength) break;
        }
        return clean.Length == 0 ? "MATCH" : clean.ToString().Trim();
    }

    void OnDestroy() {
        StopAdvertising();
        StopSearching();
    }
}
