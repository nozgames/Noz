using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace NoZ.Design;

// The site on the user's home network, for their phone: off unless `design.cmd --lan` turned it on, and only the
// main checkout's. Whoever is on that network can then read the site and answer as the user: they chose that.
// The addresses are looked up as it runs: the router may give the PC another one any day.
public sealed class Lan(IPAddress listen, Func<IReadOnlyList<(IPAddress Address, int Prefix)>> addresses)
{
    public IPAddress Listen => listen;
    public IReadOnlyList<(IPAddress Address, int Prefix)> Addresses => addresses();

    // The switch, in the site's appsettings.json. A worktree's site is never on the network.
    const string Setting = "HomeNetwork";
    // Until 0.8.0 it was a file of its own, there or not.
    static string OldSwitch(SitePaths paths) => Path.Combine(paths.Home, "artifacts", "design", "lan");
    static bool IsOn(SitePaths paths)
    {
        try { return bool.TryParse(new ConfigurationBuilder().AddJsonFile(paths.Settings, optional: true).Build()[Setting], out var on) ? on : paths.Own == null && File.Exists(OldSwitch(paths)); }
        catch (InvalidDataException e) { Console.Error.WriteLine($"{e.Message} So the site is not on the home network."); return false; }
    }
    static void Set(SitePaths paths, bool on)
    {
        var all = File.Exists(paths.Settings) ? JsonNode.Parse(File.ReadAllText(paths.Settings), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject() : [];
        all[Setting] = on;
        ItemStore.WriteText(paths.Settings, all.ToJsonString(new() { WriteIndented = true, NewLine = "\n" }) + "\n");
        if (paths.Own == null && File.Exists(OldSwitch(paths))) File.Delete(OldSwitch(paths));
    }
    static bool IsMain(SitePaths paths) => paths.Root.Equals(paths.Home, StringComparison.OrdinalIgnoreCase);
    public static Lan? Of(SitePaths paths) => IsMain(paths) && IsOn(paths) ? new(IPAddress.Any, Current) : null;

    // What a caller may call the site, by the address they reached; null: they are not of this network.
    public IReadOnlyList<string>? NamesFor(IPAddress? reached, IPAddress? caller) =>
        reached != null && caller != null && Addresses.Any(a => a.Address.Equals(reached) && Within(caller, a.Address, a.Prefix))
            ? [reached.ToString(), Environment.MachineName, Environment.MachineName + ".local"] : null;

    public static bool Within(IPAddress one, IPAddress other, int prefix)
    {
        if (one.AddressFamily != AddressFamily.InterNetwork || other.AddressFamily != AddressFamily.InterNetwork || prefix is < 1 or > 32) return false;
        static uint Bits(IPAddress a) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());
        return (Bits(one) ^ Bits(other)) >> (32 - prefix) == 0;
    }

    // 10.x, 172.16-31.x, 192.168.x: never an address of the internet's.
    public static bool IsPrivate(IPAddress a) => Within(a, new([10, 0, 0, 0]), 8) || Within(a, new([172, 16, 0, 0]), 12) || Within(a, new([192, 168, 0, 0]), 16);

    static (long At, IReadOnlyList<(IPAddress, int)> What) _current = (long.MinValue, []);

    // The PC's private addresses on a network with a router: not a virtual machine's, nor a VPN's. Looked up every few seconds at most.
    public static IReadOnlyList<(IPAddress Address, int Prefix)> Current()
    {
        var had = _current;
        if (had.At != long.MinValue && Environment.TickCount64 - had.At < 5000) return had.What;
        var now = new List<(IPAddress, int)>();
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211)) continue;
            var ip = card.GetIPProperties();
            if (!ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
            now.AddRange(ip.UnicastAddresses.Where(a => IsPrivate(a.Address)).Select(a => (a.Address, a.PrefixLength)));
        }
        _current = (Environment.TickCount64, now);
        return now;
    }

    // Where to open it on the phone.
    public string Say(int port) => Addresses is { Count: > 0 } all
        ? $"On the phone: {string.Join(" or ", all.Select(a => $"http://{a.Address}:{port}/"))} (when the router gives the PC another number: http://{Environment.MachineName.ToLowerInvariant()}.local:{port}/)"
        : "On the phone: not now, the PC is on no home network.";

    // --- design.cmd --lan, --no-lan: the launcher runs this, then starts the site again ---

    public static int Turn(bool on, SitePaths paths, int port, TextWriter say, Func<int, string?>? shut = null)
    {
        if (!IsMain(paths)) { say.WriteLine($"Only the site the user reads goes on their network, the main checkout's: {Path.Combine(paths.Home, "design.cmd")} {(on ? "--lan" : "--no-lan")}"); return 1; }
        if (!on)
        {
            if (IsOn(paths)) Set(paths, false);
            say.WriteLine("Off the network: only this PC opens the site.");
            return 0;
        }
        if ((shut ?? Shut)(port) is { } why) { say.WriteLine("Nothing changed. " + why); return 1; }
        if (!IsOn(paths)) Set(paths, true);
        return 0;
    }

    // Why Windows' firewall keeps the phone out, and what the user does about it; null: it lets it in. Only read here:
    // to open it takes an administrator.
    static string? Shut(int port)
    {
        const int isPrivate = 2, inbound = 1, allow = 1, tcp = 6;
        try
        {
            dynamic wall = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!;
            if (((int)wall.CurrentProfileTypes & isPrivate) == 0) return "Windows takes this network for a public one. The user sets it to Private (Settings, Network & internet, its properties), then again: design.cmd --lan";
            if (!(bool)wall.FirewallEnabled[isPrivate]) return null;
            // One that names the port: those for every port are the Store apps' own.
            foreach (dynamic rule in wall.Rules)
                if ((int)rule.Direction == inbound && (bool)rule.Enabled && (int)rule.Action == allow && (int)rule.Protocol == tcp && ((int)rule.Profiles & isPrivate) != 0
                    && string.IsNullOrEmpty((string?)rule.ApplicationName) && string.IsNullOrEmpty((string?)rule.serviceName) && Has((string?)rule.LocalPorts, port)) return null;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or ArgumentNullException)
        {
            return $"Windows' firewall could not be asked: {e.Message}";
        }
        return $"""
            Windows' firewall keeps the phone out. The user runs this once, in Terminal (Admin); several games' ports go with commas:
              New-NetFirewallRule -DisplayName "Design site {Game.Current.Name}" -Direction Inbound -Action Allow -Protocol TCP -LocalPort {port} -Profile Private -RemoteAddress LocalSubnet
            Then again: design.cmd --lan
            """;
    }

    // "32100,32500", "32000-32999".
    public static bool Has(string? ports, int port) => (ports ?? "").Split(',').Any(p =>
        p.Split('-') is var ends && int.TryParse(ends[0], out var from) && int.TryParse(ends[^1], out var to) && from <= port && port <= to);
}
