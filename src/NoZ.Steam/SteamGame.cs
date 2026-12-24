//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What every game on Steam does with SteamApi: whether to start it (--steam on|off, no app id, an agent's
//  run), starting it where its steam_appid.txt is, how it stands for a screen to say, and now and then a
//  log line a peer. A game never needs Steam: whatever is wrong is one log line and a SteamState, and
//  everything else goes on.
//
//      SteamGame.Start(args, options, "MyGame.slnx" or null);    // before Application.Init
//      SteamApi.RunCallbacks(); ...; SteamGame.LogPeers();       // each frame, before the server
//      SteamApi.Shutdown();                                      // at quit
//

namespace NoZ.Platform.Steam;

// How it stands with Steam, for the screens (the words are the game's).
public enum SteamState : byte
{
    On,
    Starting,           // on, the relay not ready yet: a few seconds after the start
    NoAnswer,           // on, but its servers can't be reached now; it goes on trying
    NoAppId,            // the game isn't on Steam yet
    SwitchedOff,        // --steam off, or an agent's run
    NotRunning,
    NotSignedIn,
    TooOld,             // the Steam client
    NoLibrary,          // this copy of the game lacks Valve's library, or has a wrong one
    Refused,            // Steam won't start the game: the account doesn't have it, most often
}

public static class SteamGame
{
    public const string AppIdFile = "steam_appid.txt";
    private const int PeersEveryMs = 30_000;

    private static int _notable;
    private static long _nextPeersTicks;

    public static SteamState State => SteamApi.IsOn
        ? SteamApi.IsStandIn ? SteamState.On : SteamApi.RelayAvail switch
        {
            SteamRelayAvail.Current => SteamState.On,
            SteamRelayAvail.CannotTry or SteamRelayAvail.Failed or SteamRelayAvail.Previously or SteamRelayAvail.Retrying => SteamState.NoAnswer,
            _ => SteamState.Starting,
        }
        : SteamApi.OffKind switch
        {
            SteamOffKind.NoAppId => SteamState.NoAppId,
            SteamOffKind.NoSteamClient => SteamState.NotRunning,
            SteamOffKind.NotSignedIn => SteamState.NotSignedIn,
            SteamOffKind.VersionMismatch => SteamState.TooOld,
            SteamOffKind.NoLibrary or SteamOffKind.Incompatible => SteamState.NoLibrary,
            SteamOffKind.InitFailed => SteamState.Refused,
            _ => SteamState.SwitchedOff,
        };

    // Whether to start Steam, and if not, why. appId: the game's, 0 while it has none. An
    // agent's run doesn't by itself: its game would show on the player's account.
    public static bool Wanted(ReadOnlySpan<string> args, uint appId, out SteamOffKind kind, out string reason)
    {
        string? choice = null;
        string? agent = null;
        for (var i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--steam":
                    choice = i + 1 < args.Length ? args[i + 1] : "";
                    break;
                case "--diag" or "--background":
                    agent ??= args[i];
                    break;
            }
        if (choice is not (null or "on" or "off"))
            Log.Error($"--steam needs on or off, not '{choice}'");

        kind = SteamOffKind.Switch;
        reason = "";
        if (choice == "off")
            reason = "--steam off";
        else if (agent != null && choice != "on")
            reason = $"an agent's run ({agent}): --steam on starts it";
        else if (appId == 0)
        {
            kind = SteamOffKind.NoAppId;
            reason = "the game has no app id yet";
        }
        return reason.Length == 0;
    }

    // Before Application.Init: Steam's overlay hooks the graphics device made there. checkoutFile: a file only
    // a checkout of the game has beside it (its solution), in whose runs steam_appid.txt is written; null: a
    // shipping build.
    public static void Start(string[] args, in SteamStartOptions options, string? checkoutFile = null)
    {
        if (!Wanted(args, options.AppId, out var kind, out var reason))
        {
            SteamApi.StayOff(kind, reason);
            return;
        }
        if (checkoutFile != null)
            WriteAppIdFile(options.AppId, checkoutFile);
        var folder = Directory.GetCurrentDirectory();
        var beside = AppIdBeside(folder);
        try
        {
            if (beside) Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            SteamApi.Start(options);
        }
        finally
        {
            if (beside) Directory.SetCurrentDirectory(folder);
        }
    }

    // A zip handed to a friend has its steam_appid.txt beside the program, and Steam
    // looks for it in the working folder: a shortcut may have started the game from another. Not when
    // Steam started it (SteamAppId), nor when the folder has one.
    public static bool AppIdBeside(string workingFolder) =>
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"))
        && !File.Exists(Path.Combine(workingFolder, AppIdFile))
        && File.Exists(Path.Combine(AppContext.BaseDirectory, AppIdFile));

    // A game Steam didn't start finds its app id in steam_appid.txt in its working folder. A run from a
    // checkout gets one, for git to ignore; a shipping build never writes it.
    private static void WriteAppIdFile(uint appId, string checkoutFile)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"))) return;
        var folder = Directory.GetCurrentDirectory();
        if (!File.Exists(Path.Combine(folder, checkoutFile))) return;
        var path = Path.Combine(folder, AppIdFile);
        var text = appId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).Trim() == text) return;
            File.WriteAllText(path, text);
            Log.Info($"Steam: wrote {path} ({text}), for a run from this checkout");
        }
        catch (Exception e)
        {
            Log.Warning($"Steam: couldn't write {path}: {e.Message}");
        }
    }

    // Once a frame, after RunCallbacks: a line a connected peer every 30 s. The frame that wrote one, or in
    // which a connection's change wrote its own, is left out of the allocation check.
    public static void LogPeers()
    {
        if (!SteamApi.IsOn) return;
        var logged = SteamApi.Notable != _notable;
        _notable = SteamApi.Notable;
        var now = Environment.TickCount64;
        if (now >= _nextPeersTicks)
        {
            _nextPeersTicks = now + PeersEveryMs;
            logged |= WritePeers();
        }
        if (logged) AllocCheck.SkipFrame();
    }

    // A line a connected Steam peer: ping, quality, relayed, split. True when it wrote one.
    private static bool WritePeers()
    {
        var any = false;
        foreach (var t in SteamApi.Transports)
            foreach (ref readonly var p in t.Peers)
            {
                if (p.State != SteamTransport.PeerState.Connected || !t.Api.GetQuality(p.Conn, out var q)) continue;
                any = true;
                Log.Info($"Steam: {p.SteamId}: ping {q.PingMs} ms, quality here {q.QualityLocal:0.000} there {q.QualityRemote:0.000}, " +
                    $"{(q.Relayed ? "relayed" : "NOT relayed")}, out {q.OutPacketsPerSec:0} packets/s {q.OutBytesPerSec / 1024:0.0} KB/s, " +
                    $"in {q.InPacketsPerSec:0} packets/s {q.InBytesPerSec / 1024:0.0} KB/s, {p.MessagesSent} messages sent, " +
                    $"largest {p.LargestMessage} of {p.MtuDataSize} whole, {p.MessagesOverMtu} split");
            }
        return any;
    }
}
