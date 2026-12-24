//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's bones (MeshBoneOverlay.cs, MeshBoneInstances), joint to joint: a dot at
//  every bone's head, a line from every bone's head to each child's head (a hand with five
//  fingers: five lines), a chain end's own line head to tail and its tail dot; a child on its
//  parent's head (the fixture's gun/body on weapon, as arms.mesh's rifle/weapon on weapon) gets no
//  line and leaves the holder a chain end. A line from a parent to a child is the parent's: it
//  takes the parent's look (plain, keyed orange, selected blue and thicker, in the parent's pass)
//  and goes with a hidden parent or a hidden child. Picking: the nearest dot first, then the
//  nearest line, which picks its owner; a tie keeps the bone first in the rig.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshBoneOverlayTests
{
    private const int Pixel = 2;

    // The props fixture: root, arm, weapon, gun/body, shotgun/body, gun/mag, shotgun/shell.
    private static Rig Rig()
    {
        var folder = MeshPropTests.NewFolder();
        var mesh = MeshFile.LoadResolved(MeshPropTests.WriteFixture(folder));
        return RigImporter.BuildRig(mesh, []);
    }

    // A hand whose five fingers are rooted at the knuckles, off the hand bone's tail; f0 has a tip.
    private const string HandMesh = """
        version 1
        bones {
            bone hand { head 0 0 0; length 0.06 }
            bone f0 parent=hand { head -0.04 0.1 0; length 0.03 }
            bone f1 parent=hand { head -0.02 0.11 0; length 0.03 }
            bone f2 parent=hand { head 0 0.115 0; length 0.03 }
            bone f3 parent=hand { head 0.02 0.11 0; length 0.03 }
            bone f4 parent=hand { head 0.04 0.1 0; length 0.03 }
            bone tip parent=f0 { head -0.04 0.13 0; length 0.02 }
        }
        vertices {
            v 0 0 0 { w hand 1 }
            v 0.1 0 0 { w hand 1 }
            v 0 0.1 0 { w hand 1 }
        }
        faces {
            f 0 1 2
        }

        """;

    private static Rig Hand() => RigImporter.BuildRig(MeshFile.Parse(HandMesh.Replace("\r\n", "\n"), "hand.mesh"), []);

    private static int[] Fingers(Rig rig) => [.. Enumerable.Range(0, 5).Select(f => rig.FindJoint($"f{f}"))];

    private static Vector3 Head(Rig rig, int joint) => rig.RestModel[joint].Translation;
    private static Vector3 Tail(Rig rig, int joint) => Vector3.Transform(new Vector3(0f, rig.Lengths[joint], 0f), rig.RestModel[joint]);

    private static bool Near(Vector3 a, Vector4 b) => Vector3.Distance(a, new Vector3(b.X, b.Y, b.Z)) < 1e-5f;

    private static LineInstance3D Link(MeshBonePass pass, int joint) => pass.Lines[MeshBonePass.LinkIndex(joint)];
    private static LineInstance3D Own(MeshBonePass pass, int joint) => pass.Lines[MeshBonePass.LineIndex(joint)];

    private static int LinksShown(MeshBonePass pass, int count) => Enumerable.Range(0, count).Count(pass.LinkShown);

    [Fact]
    public void EachLookIsFlatAndSolid()
    {
        Assert.Equal(MeshBoneLook.Plain, MeshBoneInstances.LookOf(false, false));
        Assert.Equal(MeshBoneLook.Keyed, MeshBoneInstances.LookOf(false, true));
        Assert.Equal(MeshBoneLook.Selected, MeshBoneInstances.LookOf(true, false));
        Assert.Equal(MeshBoneLook.SelectedKeyed, MeshBoneInstances.LookOf(true, true));

        // Plain: Cascadeur's deep green, opaque, lines and dots alike.
        var plain = MeshBoneInstances.ColorsOf(MeshBoneLook.Plain);
        Assert.Equal((MeshBoneInstances.BoneColor, MeshBoneInstances.BoneColor), plain);
        Assert.Equal(1f, plain.Line.A);
        Assert.True(plain.Line.G > plain.Line.R && plain.Line.G > plain.Line.B && plain.Line.G < 0.5f);

        // Keyed: orange; selected: Blender's selected pose blue; selected + keyed: blue lines, an orange dot.
        Assert.Equal((Color.FromRgb(0xFFBE33), Color.FromRgb(0xFFBE33)), MeshBoneInstances.ColorsOf(MeshBoneLook.Keyed));
        Assert.Equal((Color.FromRgb(0x50C8FF), Color.FromRgb(0x50C8FF)), MeshBoneInstances.ColorsOf(MeshBoneLook.Selected));
        Assert.Equal((Color.FromRgb(0x50C8FF), Color.FromRgb(0xFFBE33)), MeshBoneInstances.ColorsOf(MeshBoneLook.SelectedKeyed));

        // Sizes: tail < joint < root or branch point; selected: thicker lines, every dot a size up.
        var small = MeshBoneInstances.PixelsOf(MeshBoneLook.Plain);
        var big = MeshBoneInstances.PixelsOf(MeshBoneLook.Selected);
        Assert.Equal(small, MeshBoneInstances.PixelsOf(MeshBoneLook.Keyed));
        Assert.Equal(big, MeshBoneInstances.PixelsOf(MeshBoneLook.SelectedKeyed));
        Assert.True(small.TailDot < small.Dot && small.Dot < small.MajorDot);
        Assert.True(big.Line >= small.Line * 2f && big.Dot > small.Dot && big.MajorDot > small.MajorDot && big.TailDot > small.TailDot);
        Assert.InRange(small.Line, 1f, 2f);
        Assert.InRange(small.Dot, 7f, 9f);
        Assert.InRange(small.MajorDot, 13f, 15f);
    }

    [Fact]
    public void RootsAndBranchPointsGetTheLargeDot()
    {
        var rig = Hand();
        var hand = rig.FindJoint("hand");
        var fingers = Fingers(rig);
        var i = new MeshBoneInstances(rig.JointCount);
        i.Write(rig, rig.RestModel, -1, default, default, Pixel);

        // The hand: the root, and five lines leave it.
        Assert.True(i.IsMajor(hand));
        Assert.Equal(MeshBoneInstances.MajorDotPixels * Pixel, i.Plain.Dots[hand * 2].Position.W);
        // f0 leads on to one tip: small; the others, chain ends: small, and a smaller tail dot.
        foreach (var f in fingers)
        {
            Assert.False(i.IsMajor(f));
            Assert.Equal(MeshBoneInstances.DotPixels * Pixel, i.Plain.Dots[f * 2].Position.W);
        }
        Assert.Equal(MeshBoneInstances.TailDotPixels * Pixel, i.Plain.Dots[fingers[1] * 2 + 1].Position.W);

        // Selected: a size up, the large dot too.
        i.Write(rig, rig.RestModel, hand, default, default, Pixel);
        Assert.Equal(MeshBoneInstances.SelectedMajorDotPixels * Pixel, i.Selected.Dots[hand * 2].Position.W);
        i.Write(rig, rig.RestModel, fingers[1], default, default, Pixel);
        Assert.Equal(MeshBoneInstances.SelectedDotPixels * Pixel, i.Selected.Dots[fingers[1] * 2].Position.W);

        // The fixture: the root is major; weapon, whose two children sit on its head, is not a
        // branch point (no line leaves it to them).
        var arms = Rig();
        var a = new MeshBoneInstances(arms.JointCount);
        a.Write(arms, arms.RestModel, -1, default, default, Pixel);
        Assert.True(a.IsMajor(arms.FindJoint("root")));
        Assert.False(a.IsMajor(arms.FindJoint("weapon")));
        Assert.False(a.IsMajor(arms.FindJoint("arm")));
    }

    [Fact]
    public void AParentGetsALineToEachChildsHead()
    {
        var rig = Hand();
        var hand = rig.FindJoint("hand");
        var tip = rig.FindJoint("tip");
        var fingers = Fingers(rig);
        var i = new MeshBoneInstances(rig.JointCount);
        i.Write(rig, rig.RestModel, -1, default, default, Pixel);

        // Five lines from the hand's joint to each finger's root, the hand's look (plain).
        foreach (var f in fingers)
        {
            Assert.True(i.IsLinked(f));
            Assert.True(i.Plain.LinkShown(f));
            Assert.True(Near(Head(rig, hand), Link(i.Plain, f).A));
            Assert.True(Near(Head(rig, f), Link(i.Plain, f).B));
            Assert.Equal(LineInstance3D.Pack(MeshBoneInstances.BoneColor), Link(i.Plain, f).ColorA);
            Assert.Equal(MeshBoneInstances.LinePixels * Pixel, Link(i.Plain, f).A.W);
        }
        Assert.Equal(6, LinksShown(i.Plain, rig.JointCount));           // the five, and f0 to its tip

        // The hand: a root (no line into it), not a chain end (no own line, no tail dot), its dot.
        Assert.False(i.IsLinked(hand) || i.Plain.LinkShown(hand));
        Assert.False(i.IsLeaf(hand) || i.Plain.LineShown(hand) || i.Plain.TailShown(hand));
        Assert.True(i.Plain.HeadShown(hand));
        Assert.True(Near(Head(rig, hand), i.Plain.Dots[hand * 2].Position));
        Assert.Equal(MeshBoneInstances.MajorDotPixels * Pixel, i.Plain.Dots[hand * 2].Position.W);

        // f0 leads on to its tip: a line to it, no line of its own.
        Assert.False(i.IsLeaf(fingers[0]) || i.Plain.LineShown(fingers[0]));
        Assert.True(Near(Head(rig, fingers[0]), Link(i.Plain, tip).A) && Near(Head(rig, tip), Link(i.Plain, tip).B));

        // Leaves (f1..f4, the tip): head to tail, and the small tail dot.
        foreach (var leaf in fingers.Skip(1).Append(tip))
        {
            Assert.True(i.IsLeaf(leaf));
            Assert.True(i.Plain.LineShown(leaf) && i.Plain.TailShown(leaf));
            Assert.True(Near(Head(rig, leaf), Own(i.Plain, leaf).A));
            Assert.True(Near(Tail(rig, leaf), Own(i.Plain, leaf).B));
            Assert.True(Near(Tail(rig, leaf), i.Plain.Dots[leaf * 2 + 1].Position));
            Assert.Equal(MeshBoneInstances.TailDotPixels * Pixel, i.Plain.Dots[leaf * 2 + 1].Position.W);
        }

        // Nothing keyed or selected: the other passes empty.
        for (var j = 0; j < rig.JointCount; j++)
        {
            Assert.False(i.Keyed.Shown(j) || i.Keyed.LinkShown(j));
            Assert.False(i.Selected.Shown(j) || i.Selected.LinkShown(j));
        }
        Assert.Equal(-1, i.SelectedShown);
    }

    [Fact]
    public void AChildOnItsParentsHeadGetsNoLineAndTheHolderShowsItsLength()
    {
        var rig = Rig();
        var root = rig.FindJoint("root");
        var arm = rig.FindJoint("arm");
        var weapon = rig.FindJoint("weapon");
        var gun = rig.FindJoint("gun/body");
        var shotgun = rig.FindJoint("shotgun/body");
        var mag = rig.FindJoint("gun/mag");
        Assert.Equal(weapon, rig.Parents[gun]);                         // a prop binds by parenting
        var i = new MeshBoneInstances(rig.JointCount);
        i.Write(rig, rig.RestModel, -1, default, default, Pixel);

        // root -> arm -> weapon joined; the props' roots on weapon's head not.
        Assert.True(i.Plain.LinkShown(arm) && i.Plain.LinkShown(weapon));
        Assert.True(Near(Head(rig, root), Link(i.Plain, arm).A) && Near(Head(rig, arm), Link(i.Plain, arm).B));
        Assert.False(i.IsLinked(root) || i.IsLinked(gun) || i.IsLinked(shotgun));
        Assert.False(i.Plain.LinkShown(gun) || i.Plain.LinkShown(shotgun));
        Assert.True(i.Plain.LinkShown(mag));

        // weapon, whose children all sit on its head, is a chain end: its own line and tail dot.
        Assert.True(i.IsLeaf(weapon));
        Assert.True(i.Plain.LineShown(weapon) && i.Plain.TailShown(weapon));
        Assert.True(Near(Tail(rig, weapon), Own(i.Plain, weapon).B));
        // The root and the arm lead on: dots only.
        Assert.False(i.Plain.LineShown(root) || i.Plain.LineShown(arm));
        Assert.True(i.Plain.HeadShown(root) && i.Plain.HeadShown(gun));
    }

    [Fact]
    public void TheSelectedBonesOutgoingLinesTakeTheSelectedLook()
    {
        var rig = Hand();
        var hand = rig.FindJoint("hand");
        var tip = rig.FindJoint("tip");
        var fingers = Fingers(rig);
        var i = new MeshBoneInstances(rig.JointCount);

        // The hand selected: its dot and its five lines blue and thick, in the selected pass; the
        // fingers' dots and f0's line to its tip stay plain.
        i.Write(rig, rig.RestModel, hand, default, default, Pixel);
        Assert.Equal(hand, i.SelectedShown);
        Assert.True(i.Selected.HeadShown(hand) && !i.Plain.Shown(hand));
        Assert.Equal(MeshBoneInstances.SelectedColor.ToVector4(), i.Selected.Dots[hand * 2].Color);
        Assert.Equal(MeshBoneInstances.SelectedMajorDotPixels * Pixel, i.Selected.Dots[hand * 2].Position.W);
        foreach (var f in fingers)
        {
            Assert.True(i.Selected.LinkShown(f));
            Assert.False(i.Plain.LinkShown(f));
            Assert.Equal(LineInstance3D.Pack(MeshBoneInstances.SelectedColor), Link(i.Selected, f).ColorA);
            Assert.Equal(MeshBoneInstances.SelectedLinePixels * Pixel, Link(i.Selected, f).A.W);
            Assert.True(i.Plain.HeadShown(f) && !i.Selected.HeadShown(f));
        }
        Assert.Equal(5, LinksShown(i.Selected, rig.JointCount));
        Assert.True(i.Plain.LinkShown(tip));

        // A leaf selected: its own line and tail dot; the line into it is still its parent's.
        var f2 = fingers[2];
        i.Write(rig, rig.RestModel, f2, default, default, Pixel);
        Assert.True(i.Selected.LineShown(f2) && i.Selected.TailShown(f2));
        Assert.Equal(LineInstance3D.Pack(MeshBoneInstances.SelectedColor), Own(i.Selected, f2).ColorA);
        Assert.Equal(MeshBoneInstances.SelectedTailDotPixels * Pixel, i.Selected.Dots[f2 * 2 + 1].Position.W);
        Assert.False(i.Selected.LinkShown(f2));
        Assert.True(i.Plain.LinkShown(f2));
        Assert.Equal(0, LinksShown(i.Selected, rig.JointCount));
        Assert.False(i.Plain.Shown(f2));
    }

    [Fact]
    public void KeyedBonesColourTheirOutgoingLinesAndSelectedWins()
    {
        var rig = Hand();
        var hand = rig.FindJoint("hand");
        var tip = rig.FindJoint("tip");
        var fingers = Fingers(rig);
        var keyed = new bool[rig.JointCount];
        keyed[hand] = keyed[fingers[0]] = true;
        var i = new MeshBoneInstances(rig.JointCount);

        // Keyed, nothing selected: the hand's dot and five lines orange, in the keyed pass, thin;
        // f0's line to its tip orange too; the tip's own line plain.
        i.Write(rig, rig.RestModel, -1, keyed, default, Pixel);
        Assert.True(i.Keyed.HeadShown(hand));
        Assert.Equal(MeshBoneInstances.KeyedColor.ToVector4(), i.Keyed.Dots[hand * 2].Color);
        foreach (var f in fingers)
        {
            Assert.True(i.Keyed.LinkShown(f) && !i.Plain.LinkShown(f));
            Assert.Equal(LineInstance3D.Pack(MeshBoneInstances.KeyedColor), Link(i.Keyed, f).ColorA);
            Assert.Equal(MeshBoneInstances.LinePixels * Pixel, Link(i.Keyed, f).A.W);
        }
        Assert.True(i.Keyed.LinkShown(tip));
        Assert.True(i.Plain.LineShown(tip));

        // The hand selected and keyed: the selected lines, an orange dot, in the selected pass.
        i.Write(rig, rig.RestModel, hand, keyed, default, Pixel);
        Assert.Equal(hand, i.SelectedShown);
        Assert.False(i.Keyed.Shown(hand));
        Assert.Equal(MeshBoneInstances.KeyedColor.ToVector4(), i.Selected.Dots[hand * 2].Color);
        Assert.Equal(MeshBoneInstances.SelectedMajorDotPixels * Pixel, i.Selected.Dots[hand * 2].Position.W);
        foreach (var f in fingers)
        {
            Assert.True(i.Selected.LinkShown(f) && !i.Keyed.LinkShown(f));
            Assert.Equal(LineInstance3D.Pack(MeshBoneInstances.SelectedColor), Link(i.Selected, f).ColorA);
        }
        Assert.True(i.Keyed.LinkShown(tip));                           // f0, keyed, not selected
    }

    [Fact]
    public void HiddenBonesTakeTheirDotsAndLinesWithThem()
    {
        var rig = Hand();
        var hand = rig.FindJoint("hand");
        var tip = rig.FindJoint("tip");
        var fingers = Fingers(rig);
        var i = new MeshBoneInstances(rig.JointCount);

        // A hidden child: its dot, its own line and the line into it, in every pass, selected or not.
        var hidden = new bool[rig.JointCount];
        hidden[fingers[2]] = true;
        foreach (var selected in new[] { -1, hand, fingers[2] })
        {
            i.Write(rig, rig.RestModel, selected, default, hidden, Pixel);
            foreach (var pass in new[] { i.Plain, i.Keyed, i.Selected })
                Assert.False(pass.Shown(fingers[2]) || pass.LinkShown(fingers[2]) || pass.TailShown(fingers[2]));
            Assert.True(i.Plain.Lines[MeshBonePass.LinkIndex(fingers[2])].A.W < 0 && i.Plain.Dots[fingers[2] * 2].Position.W < 0);
        }
        Assert.Equal(-1, i.SelectedShown);
        Assert.Equal(5, LinksShown(i.Plain, rig.JointCount));

        // A hidden parent: its dot and its outgoing lines; the children's dots stay.
        hidden = new bool[rig.JointCount];
        hidden[hand] = true;
        i.Write(rig, rig.RestModel, -1, default, hidden, Pixel);
        Assert.False(i.Plain.Shown(hand));
        foreach (var f in fingers)
            Assert.True(!i.Plain.LinkShown(f) && i.Plain.HeadShown(f));
        Assert.True(i.Plain.LinkShown(tip));
    }

    [Fact]
    public void AZeroLengthChainEndIsOnlyItsDot()
    {
        var rig = Rig();
        var mag = rig.FindJoint("gun/mag");
        var i = new MeshBoneInstances(rig.JointCount);

        // A prop bone selected: the selected look, its line as long as the bone.
        i.Write(rig, rig.RestModel, mag, default, default, Pixel);
        Assert.Equal(mag, i.SelectedShown);
        var line = Own(i.Selected, mag);
        Assert.True(MathF.Abs(Vector3.Distance(new Vector3(line.A.X, line.A.Y, line.A.Z), new Vector3(line.B.X, line.B.Y, line.B.Z)) - rig.Lengths[mag]) < 1e-5f);

        // Without length: only its head dot, larger and blue; no own line, no tail dot; the line
        // into it (gun/body's) still drawn.
        rig.Lengths[mag] = 0f;
        i.Write(rig, rig.RestModel, mag, default, default, Pixel);
        Assert.False(i.Selected.LineShown(mag) || i.Selected.TailShown(mag));
        Assert.True(i.Selected.HeadShown(mag));
        Assert.Equal(MeshBoneInstances.SelectedDotPixels * Pixel, i.Selected.Dots[mag * 2].Position.W);
        Assert.True(i.Plain.LinkShown(mag));
    }

    // ---- picking ----

    // The rig seen from the front: 1 m is `scale` px, y up the screen.
    private static Vector2 Screen(Vector3 p, float scale) => new(500f + p.X * scale, 800f - p.Y * scale);

    // As the editor fills them (MeshEditor.PickBone): hidden bones left out, and links into
    // them or from a hidden parent.
    private static MeshBoneInstances.Screen[] Screens(Rig rig, MeshBoneInstances instances, float scale, ReadOnlySpan<bool> hidden = default)
    {
        var screens = new MeshBoneInstances.Screen[rig.JointCount];
        bool Hidden(ReadOnlySpan<bool> h, int j) => (uint)j < (uint)h.Length && h[j];
        for (var j = 0; j < rig.JointCount; j++)
        {
            screens[j].Parent = -1;
            if (Hidden(hidden, j)) continue;
            var head = Screen(Head(rig, j), scale);
            var tail = Screen(Tail(rig, j), scale);
            var line = rig.Lengths[j] > 0f && instances.IsLeaf(j);
            screens[j] = new MeshBoneInstances.Screen
            {
                Shown = true, HeadShown = true, Head = head, Parent = -1,
                LineShown = line, A = head, B = tail, TailShown = line, Tail = tail,
            };
            var parent = rig.Parents[j];
            if (!instances.IsLinked(j) || Hidden(hidden, parent)) continue;
            screens[j].Parent = parent;
            screens[j].LinkShown = true;
            screens[j].LinkA = Screen(Head(rig, parent), scale);
            screens[j].LinkB = head;
        }
        return screens;
    }

    private const float DotReach = MeshBoneInstances.DotPickPixels;
    private const float LineReach = MeshBoneInstances.LinePickPixels;
    private const float HandScale = 4000f;

    [Fact]
    public void ALineFromAParentToAChildPicksTheParent()
    {
        var rig = Hand();
        var hand = rig.FindJoint("hand");
        var tip = rig.FindJoint("tip");
        var fingers = Fingers(rig);
        var i = new MeshBoneInstances(rig.JointCount);
        i.Write(rig, rig.RestModel, -1, default, default, 1);
        var screens = Screens(rig, i, HandScale);
        var handHead = Screen(Head(rig, hand), HandScale);

        // Along each finger's line, away from the dots: the hand.
        foreach (var f in fingers)
        {
            var mid = (handHead + Screen(Head(rig, f), HandScale)) * 0.5f;
            Assert.Equal(hand, MeshBoneInstances.Pick(screens, mid + new Vector2(2f, 0f), DotReach, LineReach));
        }
        // f0's line to its tip: f0.
        var tipMid = (Screen(Head(rig, fingers[0]), HandScale) + Screen(Head(rig, tip), HandScale)) * 0.5f;
        Assert.Equal(fingers[0], MeshBoneInstances.Pick(screens, tipMid, DotReach, LineReach));
        // A leaf's own line and its tail dot: the leaf.
        var f3 = fingers[3];
        var f3Mid = (Screen(Head(rig, f3), HandScale) + Screen(Tail(rig, f3), HandScale)) * 0.5f;
        Assert.Equal(f3, MeshBoneInstances.Pick(screens, f3Mid + new Vector2(2f, 0f), DotReach, LineReach));
        Assert.Equal(f3, MeshBoneInstances.Pick(screens, Screen(Tail(rig, f3), HandScale) + new Vector2(1f, 1f), DotReach, LineReach));
        // A finger's dot: the finger, though the hand's line ends there.
        Assert.Equal(fingers[2], MeshBoneInstances.Pick(screens, Screen(Head(rig, fingers[2]), HandScale) + new Vector2(3f, -2f), DotReach, LineReach));
        // The hand leads on: no line or tail dot of its own to pick.
        Assert.False(screens[hand].LineShown || screens[hand].TailShown);

        // A hidden child: no line into it, nothing to pick there; a hidden parent: neither.
        var hidden = new bool[rig.JointCount];
        hidden[fingers[2]] = true;
        var f2Mid = (handHead + Screen(Head(rig, fingers[2]), HandScale)) * 0.5f;
        Assert.Equal(-1, MeshBoneInstances.Pick(Screens(rig, i, HandScale, hidden), f2Mid, DotReach, LineReach));
        hidden = new bool[rig.JointCount];
        hidden[hand] = true;
        Assert.Equal(-1, MeshBoneInstances.Pick(Screens(rig, i, HandScale, hidden), f2Mid, DotReach, LineReach));
    }

    [Fact]
    public void ADotPicksBeforeALine()
    {
        // A dot within its reach wins over a line nearer the click, a link's too.
        var probe = new[]
        {
            new MeshBoneInstances.Screen { Shown = true, Parent = -1, LineShown = true, A = new(0, 0), B = new(100, 0) },
            new MeshBoneInstances.Screen { Shown = true, Parent = -1, HeadShown = true, Head = new(50, 6) },
            new MeshBoneInstances.Screen { Shown = true, Parent = 1, LinkShown = true, LinkA = new(0, 20), LinkB = new(100, 20) },
        };
        Assert.Equal(1, MeshBoneInstances.Pick(probe, new Vector2(50, 1), DotReach, LineReach));
        Assert.Equal(0, MeshBoneInstances.Pick(probe, new Vector2(20, 1), DotReach, LineReach));
        Assert.Equal(1, MeshBoneInstances.Pick(probe, new Vector2(20, 19), DotReach, LineReach));   // the link: its parent
        Assert.Equal(-1, MeshBoneInstances.Pick(probe, new Vector2(20, 10), DotReach, LineReach));
        // The nearer of two dots.
        probe[0] = new MeshBoneInstances.Screen { Shown = true, Parent = -1, HeadShown = true, Head = new(50, -4) };
        Assert.Equal(0, MeshBoneInstances.Pick(probe, new Vector2(50, 0), DotReach, LineReach));
        Assert.Equal(1, MeshBoneInstances.Pick(probe, new Vector2(50, 2), DotReach, LineReach));
    }

    [Fact]
    public void ABoneLyingOnAnotherPicksTheHolder()
    {
        var rig = Rig();
        var arm = rig.FindJoint("arm");
        var weapon = rig.FindJoint("weapon");
        var gun = rig.FindJoint("gun/body");
        var i = new MeshBoneInstances(rig.JointCount);
        i.Write(rig, rig.RestModel, -1, default, default, 1);
        const float scale = 400f;
        var screens = Screens(rig, i, scale);
        var head = Screen(Head(rig, weapon), scale);
        var mid = (head + Screen(Tail(rig, weapon), scale)) * 0.5f;
        // gun/body sits on weapon's head.
        Assert.True(Vector2.Distance(head, screens[gun].Head) < 0.01f);

        // Its dot and weapon's own line pick weapon, the bone first in the rig; the arm's line
        // into weapon picks the arm.
        Assert.Equal(weapon, MeshBoneInstances.Pick(screens, head, DotReach, LineReach));
        Assert.Equal(weapon, MeshBoneInstances.Pick(screens, head + new Vector2(2f, 2f), DotReach, LineReach));
        Assert.Equal(weapon, MeshBoneInstances.Pick(screens, mid, DotReach, LineReach));
        var armMid = (Screen(Head(rig, arm), scale) + head) * 0.5f;
        Assert.Equal(arm, MeshBoneInstances.Pick(screens, armMid + new Vector2(0f, 3f), DotReach, LineReach));

        // With weapon hidden (left out), the prop's root at that dot.
        var hidden = new bool[rig.JointCount];
        hidden[weapon] = true;
        screens = Screens(rig, i, scale, hidden);
        Assert.Equal(gun, MeshBoneInstances.Pick(screens, head, DotReach, LineReach));
        Assert.Equal(-1, MeshBoneInstances.Pick(screens, armMid, DotReach, LineReach));
    }
}
