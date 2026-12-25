//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The example of docs/NetGame.md played, two clients and a server in one process, on a good line and a bad one.
//

using Xunit;

namespace NoZ.NetGame.Tests.TinyGame;

public class TinyGameTests
{
    private const int FrameMs = 8;

    private sealed class Match
    {
        private readonly LoopbackNetwork _network = new(4, 512);
        private readonly NetSim[] _lines = new NetSim[2];
        private readonly NetSimSettings _line;
        private NetRandom _random = new(3);

        public readonly TinyServer Server;
        public readonly TinyClient[] Clients = new TinyClient[2];
        public readonly TinyInput[] Input = new TinyInput[2];
        public readonly List<(int Who, TinyEvent Event, int Parm)>[] Told = [new(4096), new(4096)];
        public int Now = 1000;

        public Match(int latency, float loss)
        {
            _line = new NetSimSettings { LatencyMs = latency, JitterMs = latency / 3, Loss = loss, Outgoing = true, Incoming = true };
            Server = new TinyServer(_network.Open(0), Now, seed: 1);
        }

        public void Join(int i, string name)
        {
            _lines[i] = new NetSim(_network.Open((ushort)(i + 1)), (uint)(i + 5)) { Settings = _line, NowMs = Now };
            Clients[i] = new TinyClient(_lines[i], NetAddress.Loopback(0), name, Now, seed: (uint)(i + 9));
            var told = Told[i];
            Clients[i].Told = (who, ev, parm) => told.Add((who, ev, parm));
            for (var until = Now + 8000; !Clients[i].IsPlaying && Now < until;) Frame();
            Assert.True(Clients[i].IsPlaying);
        }

        public void Frame()
        {
            Now += FrameMs;
            Server.Frame(Now);
            for (var i = 0; i < 2; i++)
            {
                if (Clients[i] == null) continue;
                _lines[i].NowMs = Now;
                Clients[i].Frame(Now, Input[i]);
                Input[i].Throw = false;
            }
        }

        public void Run(int ms)
        {
            for (var until = Now + ms; Now < until;) Frame();
        }

        // Runs about, and throws at where the other one is drawn.
        public void Play(int ms)
        {
            for (var until = Now + ms; Now < until; Frame())
                for (var i = 0; i < 2; i++)
                {
                    if (_random.Range(0, 40) == 0) Input[i] = new TinyInput { Right = (sbyte)_random.Range(-127, 127), Forward = (sbyte)_random.Range(-127, 127) };
                    if (_random.Range(0, 60) == 0) Aim(i);
                }
        }

        public void Aim(int i)
        {
            if (Other(i) is not { } other) return;
            var me = Clients[i].Player.Me;
            Input[i].Yaw = (ushort)(int)(MathF.Atan2(other.X - me.X, other.Z - me.Z) * (65536f / MathF.Tau));
            Input[i].Throw = true;
        }

        public TinyEntity? Other(int i)
        {
            for (var n = 0; n < Clients[i].DrawnCount; n++)
                if (Clients[i].Drawn[n].Kind == TinyKind.Player) return Clients[i].Drawn[n];
            return null;
        }
    }

    public static TheoryData<int, float> Lines => new() { { 0, 0f }, { 40, 0.02f }, { 90, 0.2f } };

    [Theory]
    [MemberData(nameof(Lines))]
    public void BothSidesSeeTheSameGame(int latency, float loss)
    {
        var match = new Match(latency, loss);
        match.Join(0, "Ada");
        match.Join(1, "Bo");
        match.Play(40_000);
        Assert.True(match.Server.Players[0].Score + match.Server.Players[1].Score > 5);

        match.Input[0] = match.Input[1] = default;
        match.Run(4000);
        for (var i = 0; i < 2; i++)
        {
            var client = match.Clients[i];
            Assert.Equal(i, client.Slot);
            Assert.Equal("Ada", client.Names[0].ToString());
            Assert.Equal("Bo", client.Names[1].ToString());
            var (mine, theirs) = (match.Server.Players[i], match.Server.Players[1 - i]);
            Assert.Equal((mine.Me.X, mine.Me.Z, mine.Score), (client.Player.Me.X, client.Player.Me.Z, client.Player.Score));
            Assert.Equal(theirs.Me, match.Other(i));
            Assert.Contains(client.Drawn.Take(client.DrawnCount), e => e.Kind == TinyKind.Post && e.X == 4f);

            // Each throw and each hit once, whoever it happened to.
            var told = match.Told[i];
            Assert.Equal(match.Server.Players[0].Score, told.Count(t => t is { Who: 1, Event: TinyEvent.Hit, Parm: 0 }));
            Assert.Equal(match.Server.Players[1].Score, told.Count(t => t is { Who: 0, Event: TinyEvent.Hit, Parm: 1 }));
            Assert.Equal(match.Told[0].Count, told.Count);
        }
    }

    // Our own player is where the keys put it at once, and the server comes to the same place.
    [Fact]
    public void TheOwnPlayerDoesNotWaitForTheServer()
    {
        var match = new Match(latency: 100, loss: 0f);
        match.Join(0, "Ada");
        match.Run(1000);
        var from = match.Clients[0].Player.Me;
        match.Input[0].Right = 127;
        match.Run(80);
        Assert.InRange(match.Clients[0].Player.Me.X - from.X, 0.3f, 0.6f);
        Assert.Equal(from.X, match.Server.Players[0].Me.X);
        match.Input[0].Right = 0;
        var predicted = match.Clients[0].Player.Me.X;
        match.Run(500);
        Assert.InRange(match.Server.Ping(0), 190, 300);
        Assert.Equal(match.Server.Players[0].Me.X, match.Clients[0].Player.Me.X);
        Assert.Equal(predicted, match.Clients[0].Player.Me.X, 0.06f);       // the frame after Run ran the key once more
    }

    // The server puts our own player somewhere else: the eye is there in one frame, and doesn't fly.
    [Theory]
    [MemberData(nameof(Lines))]
    public void TheOwnEyeJumpsWithItsPlayer(int latency, float loss)
    {
        var match = new Match(latency, loss);
        match.Join(0, "Ada");
        match.Input[0].Right = 127;             // and runs on meanwhile
        match.Run(1500);
        Assert.True(match.Clients[0].EyeX > 6f);
        match.Server.Place(0);
        Assert.Equal(1, FramesOver(match, 0.5f));
        Assert.Equal(match.Clients[0].Player.Me.X, match.Clients[0].EyeX);
    }

    // The other side of it: put right without a jump, it goes there softly.
    [Theory]
    [MemberData(nameof(Lines))]
    public void AWrongGuessIsDrawnAway(int latency, float loss)
    {
        var match = new Match(latency, loss);
        match.Join(0, "Ada");
        match.Run(1000);
        match.Server.Players[0].Me.X += 3f;
        Assert.Equal(0, FramesOver(match, 0.5f));
        Assert.Equal(3f, match.Clients[0].EyeX);
    }

    // In how many frames of the next second and a half the eye goes further than this.
    private static int FramesOver(Match match, float metres)
    {
        var frames = 0;
        for (var until = match.Now + 1500; match.Now < until;)
        {
            var (x, z) = (match.Clients[0].EyeX, match.Clients[0].EyeZ);
            match.Frame();
            if (MathF.Abs(match.Clients[0].EyeX - x) + MathF.Abs(match.Clients[0].EyeZ - z) > metres) frames++;
        }
        return frames;
    }

    [Fact]
    public void TwoJumpsNeverHaveTheSameTime()
    {
        var match = new Match(latency: 0, loss: 0f);
        match.Join(0, "Ada");
        match.Server.Place(0);
        var first = match.Server.Players[0].Me;
        match.Server.Place(0);
        Assert.True(TinyNet.Jumped(first, match.Server.Players[0].Me));
    }

    // Who is hit is put back to their place, and is never drawn on the way there.
    [Theory]
    [MemberData(nameof(Lines))]
    public void NobodyIsDrawnThroughTheField(int latency, float loss)
    {
        var match = new Match(latency, loss);
        match.Join(0, "Ada");
        match.Join(1, "Bo");
        match.Run(2000);
        match.Input[1].Forward = -127;
        match.Run(1200);                        // Bo comes nearer
        match.Input[1] = default;
        match.Run(1000);
        Assert.True(match.Other(0)!.Value.Z < 2f);

        match.Aim(0);
        var jumps = 0;
        for (var last = match.Other(0)!.Value; match.Now < 60_000 && jumps == 0; last = match.Other(0)!.Value)
        {
            match.Frame();
            var now = match.Other(0)!.Value;
            if (now.Z == last.Z) continue;
            Assert.Equal((0f, 8f), (now.X, now.Z));
            jumps++;
        }
        Assert.Equal(1, jumps);
        Assert.Equal(1, match.Server.Players[0].Score);
    }

    [Fact]
    public void PlayingAllocatesNothing()
    {
        var match = new Match(latency: 40, loss: 0.05f);
        match.Join(0, "Ada");
        match.Join(1, "Bo");
        match.Play(5000);
        var before = GC.GetAllocatedBytesForCurrentThread();
        match.Play(20_000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
