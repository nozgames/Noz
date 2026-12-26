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

public static partial class Since
{
    [GeneratedRegex(@"^(.+):(\d+(?:\.\d+)?(?:,\d+(?:\.\d+)?)*)$")]
    private static partial Regex AtFrame();

    // One is made for each pair, so that what was found of it is known at the next call.
    private static readonly ConditionalWeakTable<Model, ConditionalWeakTable<Model, Model>> Playing = [];

    // Whether it is a mesh, and no revision of this one.
    public static bool IsMesh(Studio studio, string since) => since.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase) || studio.Game.Source(since, MeshFile.Extension) != null;

    public static Model Of(Studio studio, Model model, string since, string from)
    {
        Model older;
        if (IsMesh(studio, since)) older = studio.Model(since, from);
        else
            try { older = studio.At(model.File, since); }
            catch (ArtException e) when (e.Message.StartsWith("git has no ", StringComparison.Ordinal)) { throw new ArtException($"{model.Name} was not there at {since}: since=<the mesh it began as> tells what that one hasn't"); }
        return !older.Rigged || !model.Rigged || ReferenceEquals(older, model) ? older : Playing.GetOrCreateValue(older).GetValue(model, older.Playing);
    }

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
