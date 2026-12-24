//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game's `net` query says of Steam: whether it is on and why not, this machine's Steam number, the
//  relay network, and per transport its peers with Steam's own numbers (relayed, ping, quality, rates) and
//  ours (messages sent, split, ended).
//

using System.Text.Json.Nodes;
using NoZ.Platform.Steam;

namespace NoZ.Diagnostics;

public static class SteamDiag
{
    public static string TransportName(INetTransport? transport) => transport switch
    {
        null => "none",
        NetSim sim => TransportName(sim.Inner) + "+netsim",
        SteamTransport => "steam",
        LoopbackTransport => "loopback",
        _ => "udp",
    };

    // options: what the game starts Steam with, also when it is off. join: how another machine joins this one,
    // in the game's words.
    public static JsonObject Json(in SteamStartOptions options, string join)
    {
        var steam = new JsonObject
        {
            ["on"] = SteamApi.IsOn,
            ["appId"] = options.AppId,
            ["alwaysRelay"] = options.AlwaysRelay,
        };
        if (!SteamApi.IsOn)
        {
            steam["off"] = SteamApi.OffKind.ToString();
            steam["why"] = SteamApi.OffReason;
            return steam;
        }

        steam["steamId"] = SteamApi.SteamId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        steam["name"] = SteamApi.PersonaName;
        steam["joinCommand"] = join;
        steam["relay"] = new JsonObject
        {
            ["ready"] = SteamApi.RelayReady,
            ["readyMs"] = SteamApi.RelayReadyMs >= 0 ? SteamApi.RelayReadyMs : null,
            ["avail"] = SteamApi.RelayAvail.ToString(),
            ["networkConfig"] = SteamApi.RelayAvailNetworkConfig.ToString(),
            ["anyRelay"] = SteamApi.RelayAvailAnyRelay.ToString(),
            ["measuringPings"] = SteamApi.RelayPingInProgress,
            ["debug"] = SteamApi.RelayDebug,
        };

        var transports = new JsonArray();
        foreach (var t in SteamApi.Transports)
        {
            var peers = new JsonArray();
            foreach (var p in t.Peers)
            {
                if (p.State == SteamTransport.PeerState.Free) continue;
                var peer = new JsonObject
                {
                    ["steamId"] = p.SteamId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["state"] = p.State.ToString(),
                    ["inbound"] = p.Inbound,
                    ["relayed"] = p.Relayed,
                    ["mtuDataSize"] = p.MtuDataSize,
                    ["messagesSent"] = p.MessagesSent,
                    ["largestMessage"] = p.LargestMessage,
                    ["messagesSplit"] = p.MessagesOverMtu,
                    ["connectedSeconds"] = p.EverConnected ? (Environment.TickCount64 - p.ConnectedAtTicks) / 1000 : null,
                };
                if (t.Api.GetQuality(p.Conn, out var q))
                {
                    peer["steamState"] = q.State.ToString();
                    peer["relayedNow"] = q.Relayed;
                    peer["pingMs"] = q.PingMs;
                    peer["qualityLocal"] = Math.Round(q.QualityLocal, 4);
                    peer["qualityRemote"] = Math.Round(q.QualityRemote, 4);
                    peer["outPacketsPerSec"] = Math.Round(q.OutPacketsPerSec, 1);
                    peer["outBytesPerSec"] = Math.Round(q.OutBytesPerSec);
                    peer["inPacketsPerSec"] = Math.Round(q.InPacketsPerSec, 1);
                    peer["inBytesPerSec"] = Math.Round(q.InBytesPerSec);
                    peer["sendRate"] = q.SendRateBytesPerSec;
                    peer["pendingUnreliable"] = q.PendingUnreliable;
                    peer["queueTimeUs"] = q.QueueTimeUs;
                }
                peers.Add((JsonNode)peer);
            }
            var e = t.LastEnd;
            transports.Add((JsonNode)new JsonObject
            {
                ["role"] = t.IsListening ? "listening" : "connecting",
                ["requests"] = t.Requests,
                ["accepted"] = t.Accepted,
                ["refused"] = t.Refused,
                ["ended"] = t.Ended,
                ["lastEnd"] = t.Ended == 0 ? null : new JsonObject
                {
                    ["steamId"] = e.RemoteSteamId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["state"] = e.State.ToString(),
                    ["steamReason"] = e.EndReason,
                    ["steamWords"] = SteamTransport.EndDebugText(e),
                    ["ours"] = SteamTransport.ReasonFor(e, true).ToString(),
                },
                ["sendFailures"] = t.SendFailures,
                ["lastSendResult"] = t.LastSendResult,
                ["receivedTooLarge"] = t.ReceivedTooLarge,
                ["peers"] = peers,
            });
        }
        steam["transports"] = transports;
        return steam;
    }
}
