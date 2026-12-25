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
        new("guide", "How to work with these calls, and which to use when. Read it first.", [], (_, _) => new Answer { Text = Guide }),
        Brief.Call, Look.Call, Check.Call, Compare.Call, Search.Call, Rig.Call, New.Call, Edit.Call, ClipCall.Call, Edit.SaveCall, Edit.ImportCall,
        Stands.Call, Unused.Call,
    ];

    public static string Guide => Read("GUIDE.md");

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
            return call.Run(studio, new Args(values, from));
        }
        catch (ArtException e) { return new Answer { Text = e.Message, Failed = true, Code = CodeOf(name) }; }
        catch (Exception e)
        {
            Log.Error($"{name}: {e}");
            return new Answer { Text = $"{name} failed: {e.Message} ({e.GetType().Name}; .noz/art/log.txt has the rest)", Failed = true, Code = CodeOf(name) };
        }
        finally { studio.Settle(); }
    }

    // When it couldn't be done. A check's 1 says that it found a fault, as `mesh holes` has it.
    public static int CodeOf(string name) => name == Check.Call.Name ? 2 : 1;

    public static Call Find(string name) =>
        All.FirstOrDefault(c => c.Name == name) ?? throw new ArtException($"no call `{name}`: {string.Join(", ", All.Select(c => c.Name))}");
}
