//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `rig zebra drag=LeftArm`: how far an arm and its collar bone reach into the trunk: their shares on chest, blade, top and flank by the
//  distance from the arm's joint, and how far that moves the skin with the arm up. A table to work by, beside an older version or another
//  mesh; what of it is a fault `rig` names by itself (Shoulders.cs, Drags.cs).
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Reach
{
    private const int Rows = 12;                        // of 2 cm
    private const float Lifted = 30f, Raised = 60f;     // degrees: the collar bone, and the arm on top of it
    private const float Inner = 0.85f;                  // of the joint's distance from the middle: from here inward it is trunk
    private const float Above = 0.02f, Below = 0.045f, Side = 0.03f;    // of the height: over the joint is its top, under it and as thin as this its flank
    private const float Other = 0.3f;                   // of a head or a hand, and it is no trunk
    private static readonly string[] Zones = ["chest", "blade", "top", "flank"];

    private readonly record struct Cell(float Arm, float Collar, float Moves);

    public static Answer Shown(Studio studio, Model model, Args args)
    {
        var bone = args.Text("drag")!;
        var others = args.List("beside").Select(n => studio.Model(n, args.From)).ToList();
        if (args.Text("since") is { Length: > 0 } since) others.Insert(0, Since.Of(studio, model, since, args.From));
        var (now, than) = (Table(model, bone), others.Select(o => Table(o, bone)).ToArray());
        var text = new StringBuilder(FormattableString.Invariant($"{model.Name}: what {bone} and its collar bone hold of the trunk, by cm from the joint; each: % on the arm / % on the collar bone / cm it moves with that {Lifted:0} degrees up and the arm {Raised:0} more"));
        if (others.Count > 0) text.Append($"; under it {string.Join(", then ", others.Select((o, i) => i == 0 && args.Has("since") ? $"as of {args.Text("since")}" : o.Name))}");
        text.Append('\n').Append("cm".PadRight(8));
        for (var r = 0; r < Rows; r++) text.Append($"{r * 2}".PadLeft(11));
        text.Append('\n');
        for (var z = 0; z < Zones.Length; z++)
        {
            Line(Zones[z], now);
            foreach (var one in than) Line("", one);

            void Line(string name, Cell?[,] of)
            {
                text.Append(name.PadRight(8));
                for (var r = 0; r < Rows; r++) text.Append((of[z, r] is { } c ? FormattableString.Invariant($"{c.Arm * 100f:0}/{c.Collar * 100f:0}/{c.Moves * 100f:0.0}") : "-").PadLeft(11));
                text.Append('\n');
            }
        }
        return new Answer { Text = text.ToString().TrimEnd() };
    }

    // The mean of the skin that lies there; null: none does.
    private static Cell?[,] Table(Model model, string bone)
    {
        var skin = Skin.Of(model.Skeleton);
        var arm = Array.FindIndex(skin.Names, n => MeshWhole.LastOf(n).Equals(bone, StringComparison.OrdinalIgnoreCase));
        var side = arm < 0 ? "" : skin.Canonical[arm] switch { "leftarm" => "left", "rightarm" => "right", _ => "" };
        var collar = Array.IndexOf(skin.Canonical, side + "shoulder");
        if (side.Length == 0 || collar < 0) throw new ArtException($"drag= takes an upper arm that hangs on a collar bone, as LeftArm: `{model.Name}` has no such `{bone}`");
        var (its, both) = (Corner.Share(skin, Corner.Under(skin.Mesh, arm)), Corner.Share(skin, Corner.Under(skin.Mesh, collar)));
        var apart = new bool[skin.Mesh.JointCount];
        foreach (var name in new[] { "head", "neck", "leftupleg", "rightupleg", side + "forearm" })
            if (Array.IndexOf(skin.Canonical, name) is >= 0 and var j) foreach (var (k, below) in Corner.Under(skin.Mesh, j).Index()) apart[k] |= below;
        var other = Corner.Share(skin, apart);

        var (head, root, high) = (skin.Heads[arm], skin.Heads[collar], skin.Height);
        var way = MathF.Sign(head.X);
        var lift = Matrix4x4.CreateRotationZ(way * Lifted * MathF.PI / 180f, root);
        var raise = Matrix4x4.CreateRotationZ(way * Raised * MathF.PI / 180f, head) * lift;
        var sums = new (float Arm, float Collar, float Moves, int Count)[Zones.Length, Rows];
        var seen = new HashSet<Vector3>();
        for (var v = 0; v < skin.Rest.Length; v++)
        {
            var p = skin.Rest[v];
            if (p.X * way < 0f || p.X * way > head.X * way * Inner || other[v] > Other || !seen.Add(p)) continue;
            var row = (int)(Vector3.Distance(p, head) * 50f);
            if (row >= Rows) continue;
            var zone = p.Y > head.Y + Above * high ? 2 : p.Y < head.Y - Below * high && MathF.Abs(p.Z - head.Z) < Side * high ? 3 : p.Z > head.Z ? 0 : 1;
            var (a, c) = (its[v], MathF.Max(both[v] - its[v], 0f));
            // The arm's own inner side lies there too.
            if (zone == 3 && a > 0.6f) continue;
            var moves = Vector3.Distance(p, Vector3.Transform(p, raise) * a + Vector3.Transform(p, lift) * c + p * (1f - a - c));
            var s = sums[zone, row];
            sums[zone, row] = (s.Arm + a, s.Collar + c, s.Moves + moves, s.Count + 1);
        }
        var table = new Cell?[Zones.Length, Rows];
        for (var z = 0; z < Zones.Length; z++)
            for (var r = 0; r < Rows; r++)
                if (sums[z, r] is { Count: > 0 } s) table[z, r] = new Cell(s.Arm / s.Count, s.Collar / s.Count, s.Moves / s.Count);
        return table;
    }
}
