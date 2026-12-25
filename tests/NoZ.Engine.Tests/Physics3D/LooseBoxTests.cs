//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Boxes that come and go while playing (CollisionWorld.Loose.cs) answer every query as the same
//  boxes in the level would, whatever order they came in.
//

using System.Numerics;
using Xunit;

namespace NoZ.Engine.Tests;

[Collection("Alone")]
public unsafe class LooseBoxTests : IDisposable
{
    private const uint Solid = 1;
    private const int Boxes = 300;

    public LooseBoxTests() => CollisionWorld.Init(Boxes + 8);

    public void Dispose() => CollisionWorld.Shutdown();

    private static float Next(Random r, float from, float to) => from + (to - from) * (float)r.NextDouble();

    private static CollisionShape[] Make(Random r)
    {
        var made = new CollisionShape[Boxes];
        for (var i = 0; i < Boxes; i++)
        {
            var at = new Vector3(Next(r, -26f, 26f), Next(r, 0f, 12f), Next(r, -26f, 26f));     // some beyond the grid
            made[i] = CollisionShape.Box(at, at + new Vector3(Next(r, 0.2f, 3.2f), Next(r, 0.2f, 3f), Next(r, 0.2f, 3.2f)), i, Solid);
        }
        return made;
    }

    private static void InitLoose() => CollisionWorld.InitLoose(new Vector2(-24f, -24f), 3f, 16, 16, 1000, 200);

    private struct Asked
    {
        public Vector3 From, To, Half;
    }

    private static Asked[] Ask(Random r)
    {
        var asked = new Asked[2000];
        for (var i = 0; i < asked.Length; i++)
        {
            var from = new Vector3(Next(r, -30f, 30f), Next(r, 0f, 12f), Next(r, -30f, 30f));
            var far = i % 3 == 0 ? 60f : 3f;
            asked[i] = new Asked
            {
                From = from,
                To = from + new Vector3(Next(r, -far, far), Next(r, -3f, 3f), Next(r, -far, far)),
                Half = i % 2 == 0 ? Vector3.Zero : new Vector3(0.4f, 0.9f, 0.4f),
            };
        }
        return asked;
    }

    [Fact]
    public void TheyAnswerAsTheLevelsBoxesDo()
    {
        var r = new Random(7);
        var boxes = Make(r);
        var asked = Ask(r);
        for (var i = 0; i < Boxes; i++) CollisionWorld.AddBox(boxes[i].Min, boxes[i].Max, i, Solid);
        var level = new (float Fraction, bool StartSolid, bool Line, uint Inside, int Near)[asked.Length];
        var near = stackalloc CollisionShape[Boxes];
        for (var i = 0; i < asked.Length; i++)
        {
            ref var a = ref asked[i];
            CollisionWorld.Trace(out var tr, a.From, a.To, -a.Half, a.Half, Solid);
            level[i] = (tr.Fraction, tr.StartSolid, CollisionWorld.LineHits(a.From, a.To, Solid), CollisionWorld.PointContents(a.From),
                CollisionWorld.Gather(Vector3.Min(a.From, a.To), Vector3.Max(a.From, a.To), near, Boxes));
        }

        CollisionWorld.Clear();
        InitLoose();
        // Put in from last to first, some twice, some taken out and put back.
        for (var i = Boxes - 1; i >= 0; i--) Assert.True(CollisionWorld.SetLoose(i, boxes[i].Min, boxes[i].Max, i, Solid));
        for (var i = 0; i < Boxes; i += 3) CollisionWorld.RemoveLoose(i);
        for (var i = 0; i < Boxes; i += 3) Assert.True(CollisionWorld.SetLoose(i, boxes[i].Min, boxes[i].Max, i, Solid));
        Assert.Equal(Boxes, CollisionWorld.LooseCount);

        var hits = 0;
        for (var i = 0; i < asked.Length; i++)
        {
            ref var a = ref asked[i];
            CollisionWorld.Trace(out var tr, a.From, a.To, -a.Half, a.Half, Solid);
            Assert.Equal(level[i].Fraction, tr.Fraction, 5);
            Assert.Equal(level[i].StartSolid, tr.StartSolid);
            Assert.Equal(level[i].Line, CollisionWorld.LineHits(a.From, a.To, Solid));
            Assert.Equal(level[i].Inside, CollisionWorld.PointContents(a.From));
            Assert.Equal(level[i].Near, CollisionWorld.Gather(Vector3.Min(a.From, a.To), Vector3.Max(a.From, a.To), near, Boxes));
            if (tr.Hit) hits++;
        }
        Assert.InRange(hits, 200, 1900);
    }

    [Fact]
    public void ABoxTakenOutIsGone()
    {
        InitLoose();
        var version = CollisionWorld.Version;
        CollisionWorld.SetLoose(5, new Vector3(-0.15f, 0f, -3f), new Vector3(0.15f, 3f, 3f), 9, Solid);
        Assert.NotEqual(version, CollisionWorld.Version);
        CollisionWorld.Trace(out var tr, new Vector3(-2f, 1f, 0f), new Vector3(2f, 1f, 0f), Vector3.Zero, Vector3.Zero, Solid);
        Assert.Equal(9, tr.HitId);
        CollisionWorld.RemoveLoose(5);
        Assert.False(CollisionWorld.LineHits(new Vector3(-2f, 1f, 0f), new Vector3(2f, 1f, 0f), Solid));
        Assert.Equal(0, CollisionWorld.LooseCount);
        CollisionWorld.SetLoose(5, new Vector3(-0.15f, 0f, -3f), new Vector3(0.15f, 3f, 3f), 9, Solid);
        CollisionWorld.Clear();
        Assert.False(CollisionWorld.LineHits(new Vector3(-2f, 1f, 0f), new Vector3(2f, 1f, 0f), Solid));
    }
}
