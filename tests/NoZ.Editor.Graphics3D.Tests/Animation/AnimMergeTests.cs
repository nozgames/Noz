//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  AnimMerge: three texts of one .anim into one. The document that uses it: AnimMergeDocumentTests.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class AnimMergeTests
{
    private const string Clip = """
        version 1
        anim fps=24 end=12 root_speed=0.5
        markers {
            marker start 0
            marker step 3
            marker step 9
        }
        bone arm {
            r 0 0 0 0
            r 12 0 0 30
        }
        bone spine {
            t 0 0 0 0
            s 0 1
        }
        edits {
            bone arm {
                r 2 0 0 10
                r 6 0 0 20
                t 6 0 0.1 0
            }
        }

        """;

    private static readonly string B = Clip.ReplaceLineEndings("\n");

    private static MeshMerge.Result Merge(string mine, string theirs, string? from = null) => AnimMerge.Merge(from ?? B, mine, theirs, "clip.anim");
    private static string Edit(string text, Func<AnimEdits, AnimEdits> change) => AnimFile.WithEdits(text, change(AnimFile.Parse(text, "").Edits));
    private static Vector3 V(float z) => new(0, 0, z);
    private static AnimEdits Key(AnimEdits e, string bone, int frame, float z) => e.WithKey(bone, AnimChannel.Rotation, frame, V(z));

    [Fact]
    public void DifferentKeysBothStay()
    {
        var mine = Edit(B, e => Key(Key(e, "arm", 4, 40), "arm", 2, 11));
        var theirs = Edit(B, e => Key(Key(e, "arm", 8, 80), "spine", 4, 5).WithKey("arm", AnimChannel.Translation, 6, V(1)));
        var result = Merge(mine, theirs);
        Assert.Empty(result.Clashes);
        var expected = Edit(theirs, e => Key(Key(e, "arm", 4, 40), "arm", 2, 11));
        Assert.Equal(expected, result.Text);
        Assert.Equal(theirs, Merge(B, theirs).Text);
        Assert.Equal(mine, Merge(mine, B).Text);
    }

    [Fact]
    public void AKeyBothChangedIsMineAndNamed()
    {
        var mine = Edit(B, e => Key(Key(e, "arm", 6, 25), "arm", 9, 1));
        var result = Merge(mine, Edit(B, e => Key(Key(e, "arm", 6, 50), "arm", 9, 2)));
        Assert.Equal(mine, result.Text);
        Assert.Equal(["arm edited rotation key at frame 6: 0 0 25 is mine, 0 0 50 theirs", "arm edited rotation key at frame 9: 0 0 1 is mine, 0 0 2 theirs"], result.Clashes);
        // The same change on both sides is none.
        Assert.Empty(Merge(mine, Edit(mine, e => Key(e, "spine", 1, 1))).Clashes);
    }

    [Fact]
    public void WhatOneSideTookAwayGoesUnlessMineChangedIt()
    {
        var without = Edit(B, e => e.WithoutKey("arm", 6, AnimChannel.Rotation));
        var other = Edit(B, e => Key(e, "arm", 2, 12));
        var both = Edit(without, e => Key(e, "arm", 2, 12));
        Assert.Equal(both, Merge(without, other).Text);
        Assert.Equal(both, Merge(other, without).Text);

        var changed = Edit(B, e => Key(e, "arm", 6, 21));
        var kept = Merge(changed, without);
        Assert.Equal(21, AnimFile.Parse(kept.Text!, "").Edits.Key("arm", AnimChannel.Rotation, 6)!.Value.Value.Z);
        Assert.Contains("theirs took it away", Assert.Single(kept.Clashes));
        var gone = Merge(without, changed);
        Assert.Equal(without, gone.Text);
        Assert.Contains("mine took it away", Assert.Single(gone.Clashes));
        // Every edit gone on one side, one key made on the other.
        var alone = AnimFile.Parse(Merge(Edit(B, _ => AnimEdits.Empty), Edit(B, e => Key(e, "spine", 1, 3))).Text!, "").Edits;
        Assert.Equal(1, alone.KeyCount);
    }

    [Fact]
    public void TheRestOfTheFileIsMergedByNameToo()
    {
        var mine = B.Replace("end=12", "end=20").Replace("marker start 0", "marker start 1").Replace("r 12 0 0 30", "r 12 0 0 30\n    r 20 0 0 0");
        var theirs = B.Replace("root_speed=0.5", "root_speed=0.75 loop=#true").Replace("marker step 9", "marker step 9\n    marker hit 10").Replace("    s 0 1\n", "");
        var result = Merge(mine, theirs);
        Assert.Empty(result.Clashes);
        Assert.Equal(theirs.Replace("end=12", "end=20").Replace("marker start 0", "marker start 1").Replace("r 12 0 0 30", "r 12 0 0 30\n    r 20 0 0 0"), result.Text);

        var clash = Merge(B.Replace("fps=24", "fps=30").Replace("marker start 0", "marker start 1"), B.Replace("fps=24", "fps=60").Replace("marker start 0", "marker start 2"));
        Assert.Equal(B.Replace("fps=24", "fps=30").Replace("marker start 0", "marker start 1"), clash.Text);
        Assert.Equal(["fps: 30 is mine, 60 theirs", "marker start: 1 is mine, 2 theirs"], clash.Clashes);
    }

    [Fact]
    public void AClipMadeShorterSaysWhatLiesPastItsEnd()
    {
        var result = Merge(Edit(B, e => Key(e, "arm", 11, 5)), B.Replace("end=12", "end=8").Replace("    r 12 0 0 30\n", ""));
        Assert.True(result.Merged);
        Assert.Contains("1 edit key now past the clip's end (frame 8)", Assert.Single(result.Clashes));
        Assert.NotNull(AnimFile.Parse(result.Text!, "").Edits.Key("arm", AnimChannel.Rotation, 11));
    }

    [Fact]
    public void WhatMakesNoClipIsRefused()
    {
        var from = "version 1\nanim fps=24 end=12\n";
        var refused = Merge("version 1\nanim fps=24 end=12 additive=idle\n", from + "bone arm {\n    r 0 0 0 0\n}\n", from);
        Assert.False(refused.Merged);
        Assert.NotEqual("", refused.Why);
        Assert.False(Merge(B, "version 1\nanim fps=").Merged);
    }

    // Any two sets of changes: every key is what the rules say of it alone, the clashes count what
    // both changed, and swapping the sides changes only those.
    [Fact]
    public void EveryKeyFollowsTheRules()
    {
        string[] bones = ["a", "b", "c"];
        for (var seed = 0; seed < 500; seed++)
        {
            var random = new Random(seed);
            var b = Change(AnimEdits.Empty, 12);
            var (m, t) = (Change(b, 6), Change(b, 6));
            var (from, mine, theirs) = (new AnimFile { Edits = b, End = 8 }, new AnimFile { Edits = m, End = 8 }, new AnimFile { Edits = t, End = 8 });
            var (merged, clashes, _) = AnimMerge.Merge(from, mine, theirs);
            var both = 0;
            foreach (var bone in bones)
                foreach (var channel in (AnimChannel[])[AnimChannel.Rotation, AnimChannel.Translation])
                    for (var frame = 0; frame < 8; frame++)
                    {
                        var (kb, km, kt) = (b.Key(bone, channel, frame), m.Key(bone, channel, frame), t.Key(bone, channel, frame));
                        Assert.Equal(km == kb ? kt : km, merged!.Edits.Key(bone, channel, frame));
                        if (km != kb && kt != kb && km != kt) both++;
                    }
            Assert.Equal(both > 8 ? 9 : both, clashes.Count);
            Assert.True(AnimFile.Parse(merged!.Write(), "").Edits.SameAs(merged.Edits));

            AnimEdits Change(AnimEdits edits, int times)
            {
                for (var i = 0; i < times; i++)
                {
                    var (bone, channel, frame) = (bones[random.Next(3)], (AnimChannel)random.Next(2), random.Next(8));
                    edits = random.Next(3) == 0 ? edits.WithoutKey(bone, frame, channel) : edits.WithKey(bone, channel, frame, V(random.Next(1, 4)));
                }
                return edits;
            }
        }
    }
}
