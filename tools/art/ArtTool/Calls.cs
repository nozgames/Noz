//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Every call, for the command line, the MCP server and the guide alike.
//

using System.Text.Json.Nodes;

namespace NoZ.Art;

public static class Calls
{
    public static readonly Call[] All =
    [
        Guide.Call, Brief.Call, Look.Call, Check.Call, Compare.Call, Search.Call, Rig.Call, Poses.Call, New.Call, Edit.Call, ClipCall.Call, Edit.SaveCall, Edit.ImportCall,
        Stands.Call, Unused.Call, Ready.Call,
    ];

    public static string Read(string name)
    {
        using var reader = new StreamReader(typeof(Calls).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().Replace("\r\n", "\n").TrimEnd();
    }

    public static Answer Run(Studio studio, string name, JsonObject values, string from)
    {
        try
        {
            var call = Find(name);
            Args.Check(call, values);
            var args = new Args(values, from);
            var answer = call.Run(studio, args);
            foreach (var hint in Outside(studio, call, args)) answer.Text = $"{answer.Text.TrimEnd()}\n{hint}";
            return answer;
        }
        catch (ArtException e) { return new Answer { Text = e.Message, Failed = true, Code = CodeOf(name) }; }
        catch (Exception e)
        {
            Log.Error($"{name}: {e}");
            return new Answer { Text = $"{name} failed: {e.Message} ({e.GetType().Name}; .noz/art/log.txt has the rest)", Failed = true, Code = CodeOf(name) };
        }
        finally { studio.Settle(); }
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

    // When it couldn't be done. A check's 1 says that it found a fault, as `mesh holes` has it.
    public static int CodeOf(string name) => name == Check.Call.Name ? 2 : 1;

    public static Call Find(string name) =>
        All.FirstOrDefault(c => c.Name == name) ?? throw new ArtException($"no call `{name}`: {string.Join(", ", All.Select(c => c.Name))}");
}
