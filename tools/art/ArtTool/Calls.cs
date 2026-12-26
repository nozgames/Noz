//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Every call, for the command line, the MCP server and the guide alike.
//

using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Calls
{
    public static readonly Call[] All =
    [
        Guide.Call, Things.Call, Brief.Call, Look.Call, Check.Call, Compare.Call, Search.Call, Rig.Call, Poses.Call, New.Call, Edit.Call, ClipCall.Call, Edit.SaveCall, Edit.ImportCall,
        Stands.Call, Unused.Call, Ready.Call, Config.Call,
    ];

    public static string Read(string name)
    {
        using var reader = new StreamReader(typeof(Calls).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().Replace("\r\n", "\n").TrimEnd();
    }

    // later: gets the calls of `then` where they only read, for whoever lets others go on meanwhile (Server); without it they are in the answer.
    public static Answer Run(Studio studio, string name, JsonObject values, string from, List<(Call Call, JsonObject Values)>? later = null)
    {
        try
        {
            var call = Find(name);
            Args.Check(call, values);
            Game.Begin();
            studio.Fresh();
            var args = new Args(values, from);
            Art.Check.Full = args.Flag("full");
            var then = Then.Of(args);                   // a misspelt one is refused before anything is changed
            var answer = call.Run(studio, args);
            foreach (var hint in Outside(studio, call, args)) answer.Text = $"{answer.Text.TrimEnd()}\n{hint}";
            if (!answer.Failed && studio.Drafts.Hints.Runs.After(name, values, DateTime.UtcNow) is { } shorter) answer.Text = $"{answer.Text.TrimEnd()}\n{shorter}";
            answer.Text = answer.Text.TrimEnd() + args.Said.Words;
            if (!answer.Failed)
            {
                if (later != null && Array.TrueForAll(then, t => Beside(studio.Game, t.Call.Name, t.Values, from))) later.AddRange(then);
                else Then.Run(studio, then, answer, from);
            }
            return answer;
        }
        catch (ArtException e) { return new Answer { Text = e.Message, Failed = true, Code = CodeOf(name) }; }
        catch (Exception e)
        {
            Log.Error($"{name}: {e}");
            return new Answer { Text = $"{name} failed: {e.Message} ({e.GetType().Name}; .noz/art/log.txt has the rest)", Failed = true, Code = CodeOf(name) };
        }
        finally { Art.Check.Full = false; studio.Settle(); }
    }

    // Of the meshes a call names one by one, their files as they are now.
    private static IEnumerable<string> Outside(Studio studio, Call call, Args args)
    {
        if (!call.Params.Any(p => p.Name == "mesh")) yield break;
        foreach (var name in args.List("mesh").Where(n => n.IndexOfAny(['@', '*']) < 0 && n.LastIndexOf(':') <= 1).Take(8))
        {
            string path;
            try { path = studio.Game.Mesh(name, args.From); }
            catch (ArtException) { continue; }
            if (studio.Drafts.Hints.Outside(path) is { } hint) yield return hint;
        }
    }

    // Those that change nothing of the game's.
    public static bool Reads(string name) => name == Guide.Call.Name || name == Things.Call.Name || name == Look.Call.Name || name == Check.Call.Name || name == Rig.Call.Name || name == Compare.Call.Name;

    // Done in a moment on a mesh that is known: it has a place whatever else is worked out, and passes those that wait for one.
    public static bool Light(string name) => name == Brief.Call.Name || name == Poses.Call.Name || name == Look.Call.Name || name == Guide.Call.Name;

    // Whether others may run at the same time: it only reads, and has pictures of meshes at most. Effects and films of
    // the game play on the engine's own thread.
    public static bool Beside(Game game, string name, JsonObject values, string from)
    {
        if (!Reads(name) && name != Brief.Call.Name && name != Poses.Call.Name && name != Ready.Call.Name && name != Edit.Call.Name) return false;
        try
        {
            var args = new Args(values, from);
            // `edit try=` keeps nothing, and `ready` nothing but what it worked out, unless somebody has a say in it.
            if (name == Edit.Call.Name && !args.Has(Try.Param.Name)) return false;
            if (name == Ready.Call.Name && Array.Exists(["mend", "accept", "seen", "answers", "back", "keep"], args.Has)) return false;
            // One that writes the first draft of a file; one of effects or of a kind nobody knows.
            if (name == Poses.Call.Name && args.Has("draft")) return false;
            if (name == Brief.Call.Name && (args.Text("what") is not { Length: > 0 } what || !Approved.Kinds(game).ContainsKey(what) && game.Source(what, MeshFile.Extension) == null)) return false;
            var said = Find(name).Params.SelectMany(p => args.List(p.Name)).ToArray();
            return !said.Any(s => s.Contains(Filmed.Prefix, StringComparison.Ordinal)) && !args.List(Find(name).Params.First(p => p.Main).Name).Any(m => game.IsEffect(m, from));
        }
        catch (Exception e) when (e is ArtException or InvalidOperationException or IOException) { return false; }      // the call itself says what is wrong
    }

    // When it couldn't be done. A check's 1 says that it found a fault, as `mesh holes` has it.
    public static int CodeOf(string name) => name == Check.Call.Name ? 2 : 1;

    public static Call Find(string name) =>
        All.FirstOrDefault(c => c.Name == name) ?? throw new ArtException($"no call `{name}`: {string.Join(", ", All.Select(c => c.Name))}");
}
