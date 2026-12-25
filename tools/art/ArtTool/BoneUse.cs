//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Who outside of its file names a mesh's bone: its clips, its settings (`.meta`, the sections of art.cfg that are for it), and the
//  meshes that have it as their parent. What the file itself says of it is the step's to know (Swing.cs, `delete bone`).
//

using System.IO.Enumeration;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

internal static class BoneUse
{
    // In words, one an entry. mesh: resolved, with its parent's clips. going: all the bones that are to go.
    public static IEnumerable<string> Of(Game game, string path, MeshFile mesh, string bone, IReadOnlyCollection<string> going)
    {
        var named = new Regex($"(?<![\\w:.-]){Regex.Escape(bone)}(?![\\w:.-])", RegexOptions.CultureInvariant);
        var clips = mesh.Clips.Where(c => mesh.ClipFiles(c).Any(f => File.Exists(f) && Regex.IsMatch(File.ReadAllText(f), $"^\\s*bone\\s+\"?{Regex.Escape(bone)}\"?[\\s{{]", RegexOptions.Multiline | RegexOptions.CultureInvariant))).Select(c => c.Name).ToArray();
        if (clips.Length > 0) yield return $"the clip{(clips.Length > 1 ? "s" : "")} {Look.Few(clips, 8)} {(clips.Length > 1 ? "turn" : "turns")} it";
        if (File.Exists(path + ".meta") && named.IsMatch(File.ReadAllText(path + ".meta"))) yield return $"{Path.GetFileName(path)}.meta names it";

        var last = MeshWhole.LastOf(bone);
        string[] whose = [Path.GetFileNameWithoutExtension(path), .. mesh.ParentPath is { } parent ? new[] { Path.GetFileNameWithoutExtension(parent) } : []];
        var left = mesh.Bones.Select(b => b.Name).Where(b => !going.Contains(b)).ToArray();
        foreach (var section in game.Art.GetGroups())
        {
            // `[needs zebra*]`, `[skeleton zebra,lion]`, `[motion zebra:run]`; without a name it is for all.
            var space = section.IndexOf(' ');
            var its = space > 0 && section[(space + 1)..].Split(',', StringSplitOptions.TrimEntries).Any(p => whose.Any(w => FileSystemName.MatchesSimpleExpression(p.Split(':')[0], w)))
                || game.Art.GetString(section, "model", "") is { Length: > 0 } model && MeshFile.SamePath(Path.Combine(game.Root, model), path);
            if (!its && space > 0) continue;
            foreach (var key in game.Art.GetKeys(section))
                foreach (var word in game.Art.GetString(section, key, "").Split([',', ';', '|', ' '], StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimEnd('.')))
                {
                    bool Fits(string b) => FileSystemName.MatchesSimpleExpression(word, b) || FileSystemName.MatchesSimpleExpression(word, MeshWhole.LastOf(b));
                    // One of several a star stands for may go; the last may not.
                    if (word.Contains('*') ? !its || !key.Equals("bones", StringComparison.OrdinalIgnoreCase) || !Fits(bone) || left.Any(Fits) : !word.Equals(bone, StringComparison.OrdinalIgnoreCase) && !word.Equals(last, StringComparison.OrdinalIgnoreCase)) continue;
                    yield return $"art.cfg [{section}] {key} asks for `{word}`";
                    break;
                }
        }

        var worn = game.Meshes().Where(f => !MeshFile.SamePath(f, path) && File.ReadAllText(f) is var text && Regex.Match(text, "^\\s*parent\\s+\"([^\"]+)\"", RegexOptions.Multiline) is { Success: true } on
            && MeshFile.SamePath(MeshFile.ResolvePath(f, on.Groups[1].Value), path) && named.IsMatch(text)).Select(f => Path.GetFileNameWithoutExtension(f)).ToArray();
        if (worn.Length > 0) yield return $"{Look.Few(worn, 6)}, whose parent this is, name{(worn.Length > 1 ? "" : "s")} it";
    }
}
