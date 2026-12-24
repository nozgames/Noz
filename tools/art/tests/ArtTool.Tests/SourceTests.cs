//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What every source shares, on one made here: a card that goes up and comes down again.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class SourceTests(TestGame game) : IClassFixture<TestGame>
{
    private sealed class Card(float length, float top) : ISource
    {
        public readonly List<float> Drawn = [];
        public string Name => "card";
        public float Yaw => 0f;
        public Course Course { get; } = new()
        {
            Length = length, Rate = 1000f, Marks = [(top, "top")], Picks = [new(0f, "start", Pick.Always), new(top, "highest", 80f), new(length, "end", Pick.Always)],
            Tracks = [new("height", new Rgba32(255, 200, 0), [0f, 1f, 0f], "m")], Bars = [new("up", new Rgba32(0, 200, 255), [new(0f, top), new(top, length, "3 cm")])],
        };

        public Moment At(float time, string label)
        {
            var y = time < top ? time / top : 1f - (time - top) / (length - top);
            var vertices = new[] { (-0.5f, 0f), (0.5f, 0f), (0.5f, 0.5f), (-0.5f, 0.5f) }.Select(p => new MeshVertex3D(new Vector3(p.Item1, p.Item2 + y, 0f), Vector3.UnitZ, Vector4.Zero, default, Vector4.One)).ToArray();
            return new Moment(label, [new Surface("card", vertices, [0, 1, 2, 0, 2, 3], "", null)], [.. vertices.Select(v => v.Position)]) { Also = _ => Drawn.Add(time) };
        }
    }

    [Fact]
    public void The_moments_are_the_picks_and_then_the_widest_gaps()
    {
        var course = new Card(1f, 0.25f).Course;
        Assert.Equal([0f, 0.25f, 1f], Moments.Choose(course, 3).Select(p => p.Time));
        var six = Moments.Choose(course, 6);
        Assert.Equal(6, six.Length);
        Assert.Equal(six.OrderBy(p => p.Time), six);
        Assert.Contains(six, p => p.Label == "highest");
        // A pick close to a heavier one is left out; a loop's end is its start.
        course.Picks.Add(new Pick(0.26f, "near", 10f));
        Assert.DoesNotContain(Moments.Choose(course, 6), p => p.Label == "near");
        Assert.DoesNotContain(Moments.Choose(new Course { Length = 1f, Loop = true, Picks = [new(0f, "start", Pick.Always), new(0.98f, "last", 10f)] }, 4), p => p.Label == "last");
        Assert.Single(Moments.Choose(new Course(), 6));
    }

    [Fact]
    public void Two_are_in_step_by_what_both_have()
    {
        var (a, b) = (new Card(1f, 0.5f).Course, new Card(2f, 1.2f).Course);
        Assert.Equal(1.2f, Moments.InStep(a, b, 0.5f), 4);
        Assert.Equal(0.6f, Moments.InStep(a, b, 0.25f), 4);
        Assert.Equal(2f, Moments.InStep(a, b, 1f), 4);
        Assert.Equal(1f, Moments.InStep(new Course { Length = 1f }, b, 0.5f), 4);
    }

    [PictureFact]
    public void A_source_becomes_a_sheet_with_its_course_under_it()
    {
        var card = new Card(1f, 0.5f);
        var moments = Moments.Choose(card.Course, 3);
        var stage = new Stage { Lanes = [Stage.LaneOf(card, "", moments)], Views = [View.Parse("front")], Height = 200 };
        var rows = stage.Rows();
        Assert.Equal(["front 0 start", "500 highest", "1000 end"], rows.Single().Select(c => c.Label));
        var path = game.Studio.Sheet(rows, "card", new Args([], game.Root), width => Timeline.Draw([("card", card.Course, [.. moments.Select(m => m.Time)])], width));
        using var sheet = Image.Load<Rgba32>(path);
        Assert.True(sheet.Height > 300);
        Assert.Equal([0f, 0.5f, 1f], card.Drawn);
        int First(int cell)
        {
            var wide = rows[0][0].Shot.Width + 4;
            for (var y = 30; y < 200; y++) if (sheet[4 + wide * cell + wide / 2, y] is var p && Math.Abs(p.R - 0x8C) + Math.Abs(p.B - 0x94) > 40) return y;
            return 999;
        }
        // The camera stands still: what goes up is higher in its picture.
        Assert.True(First(1) < First(0) - 30, $"{First(0)}, {First(1)}, {First(2)}");
        Assert.Equal(First(0), First(2));
    }
}
