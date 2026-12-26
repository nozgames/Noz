//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `since=` of `check` and `rig` holds a mesh against: a git revision, `file` (as saved, under the draft), another mesh by its name
//  or a mesh file anywhere, a copy of before one began. Both are put in the same poses, those of the newer one's clips: an old
//  fault is an old one in whatever pose it is looked for. And `poses=landing:0; thrown:51`, poses by their names.
//

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Block: it had no `swing` at all. All: no row of its own, though it may have bodies.
public sealed record LentRows(string[] Rows, bool Block, bool All);

public static partial class Since
{
    [GeneratedRegex(@"^(.+):(\d+(?:\.\d+)?(?:,\d+(?:\.\d+)?)*)$")]
    private static partial Regex AtFrame();

    // One is made for each pair, so that what was found of it is known at the next call.
    private static readonly ConditionalWeakTable<Model, ConditionalWeakTable<Model, Model>> Playing = [], Swinging = [];

    // Whether it is a mesh, and no revision of this one.
    public static bool IsMesh(Studio studio, string since) => since.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase) || studio.Game.Source(since, MeshFile.Extension) != null;

    public static Model Of(Studio studio, Model model, string since, string from)
    {
        Model older;
        if (IsMesh(studio, since)) older = studio.Model(since, from);
        else
            try { older = studio.At(model.File, since); }
            catch (ArtException e) when (e.Message.StartsWith("git has no ", StringComparison.Ordinal)) { throw new ArtException($"{model.Name} was not there at {since}: since=<the mesh it began as> tells what that one hasn't"); }
        if (!older.Rigged || !model.Rigged || ReferenceEquals(older, model)) return older;
        return Playing.GetOrCreateValue(older).GetValue(model, m => Hung(studio, older, m).Playing(m));
    }

    // A bone both have, that swings in the other and that no row of this one's `swing` names, swings as the other says it, here too: seen with its cloth
    // at rest and the other's swinging, whatever the cloth does is a fault of the one alone. Row by row; the bodies a row stays out of come along where
    // there are none of that name. The same when each says it itself, or when what it is lent is nothing in it.
    public static Model Hung(Studio studio, Model model, Model other)
    {
        if (other.Source.Swing is not { Bones.Count: > 0 } theirs || !model.Rigged || !other.Rigged) return model;
        var own = model.Source.Swing;
        string[] names = model.Skeleton.JointNames;
        string[] still = [.. names.Where(n => own?.Bones.Exists(b => b.Fits(n)) != true && theirs.Bones.Exists(b => b.Fits(n)) && Array.IndexOf(other.Skeleton.JointNames, n) >= 0)];
        if (still.Length == 0) return model;
        try
        {
            return Swinging.GetOrCreateValue(model).GetValue(other, _ =>
            {
                var file = model.Source.OwnSwing;
                var with = new MeshSwing { Bodies = [.. file?.Bodies ?? []], Bones = [.. file?.Bones ?? []] };
                var lent = new List<string>();
                foreach (var row in theirs.Bones)
                {
                    string[] its = [.. still.Where(n => theirs.Bones.Find(b => b.Fits(n)) == row)];
                    if (its.Length == 0) continue;
                    lent.Add(row.Bone);
                    // As it is written, unless it would take a bone that has a row, or that the other hasn't.
                    foreach (var bone in names.Where(row.Fits).All(n => still.Contains(n) || model.Source.Parent == null && own?.Bones.Exists(b => b.Fits(n)) == true) ? [row.Bone] : its)
                    {
                        var mine = row.Clone();
                        (mine.Bone, mine.File) = (bone, null);
                        with.Bones.Add(mine);
                    }
                    foreach (var name in row.Past)
                        if (own?.Bodies.Exists(b => b.Name == name) != true && !with.Bodies.Exists(b => b.Name == name) && theirs.Bodies.Find(b => b.Name == name) is { } body)
                        {
                            var mine = body.Clone();
                            mine.File = null;
                            with.Bodies.Add(mine);
                        }
                }
                var hung = studio.Copy(model.File, model.Source.WithSwing(with).Write());
                hung.Lent = new([.. lent], own is not { IsEmpty: false }, own is not { Bones.Count: > 0 });
                return hung;
            });
        }
        catch (ArtException) { return model; }
    }

    // What to say of it, "" for nothing: which of the two has the other's rows, and which.
    public static string Lent(Model model, Model older) =>
        (model.Lent is not { } lost ? ""
            : lost.Block ? "its `swing` block is missing, so the cloth of both swings by that of the older one (`swing bone ..` writes one)\n"
            : lost.All ? $"its `swing` has bodies but no bone row any more ({Look.Few(lost.Rows)}), so nothing swings: here the cloth of both swings by the older one's (`swing bone ..` writes one)\n"
            : $"its `swing` has no row any more for {Look.Few(lost.Rows)}, so that doesn't swing: here it does in both, by the older one's (`swing bone ..` writes one)\n")
        + (older.Lent is not { } made ? ""
            : made.Block ? "the older one has no `swing` block: the cloth of both swings by this mesh's\n"
            : $"the older one's `swing` has no row for {Look.Few(made.Rows)}: that swings in both by this mesh's\n");

    // The poses a call names; null: it names none, or only how many.
    public static List<(string Clip, float Frame)>? Poses(Model model, Args args)
    {
        if (args.Text("poses") is not { Length: > 0 } said || Text.Number(said, out _)) return null;
        if (args.List("clip").Length > 0) throw new ArtException("poses= names its clips itself, poses=\"run:4,9; jump:12\": leave clip= away");
        var poses = new List<(string, float)>();
        foreach (var one in said.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (AtFrame().Match(one) is not { Success: true } its) throw new ArtException($"poses: `{one}` is no clip:frame; poses=\"run:4,9; jump:12\", or a number, how many");
            var clip = its.Groups[1].Value;
            var last = model.Take(clip).Last;                           // says which clips there are
            foreach (var frame in its.Groups[2].Value.Split(',').Select(f => float.Parse(f, CultureInfo.InvariantCulture)))
                poses.Add(frame <= last ? (clip, frame) : throw new ArtException(FormattableString.Invariant($"poses: {clip} ends at frame {last:0.#}")));
        }
        return [.. poses.Distinct()];
    }

    // The clips a call is about: those it names, or those of its poses.
    public static string[] Clips(Model model, Args args) => Poses(model, args) is { } named ? [.. named.Select(p => p.Clip).Distinct(StringComparer.OrdinalIgnoreCase)] : args.List("clip");
}
