//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  then: more calls in the answer of one that changes something: what it looks like from there, and what check says of it.
//

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Then
{
    public static readonly Param Param = new("then", ParamKind.List, "calls to make right after it, one a string, their answers and pictures in this one: [\"look mesh=zebra shots=\\\"front; back; poses:15 left\\\"\", \"check mesh=zebra since=file\"]. picture=false leaves out the picture of the change itself");

    [GeneratedRegex(@"(?:[^\s""]|""[^""]*"")+")]
    private static partial Regex Word();

    public static (Call Call, JsonObject Values)[] Of(Args args) =>
        [.. (args.Node(Param.Name) switch { null => [], JsonArray list => list.Select(n => (string)n!), var one => ((string)one!).Split('\n') }).Where(l => l.Trim().Length > 0).Select(line =>
        {
            var words = Word().Matches(line).Select(m => m.Value.Replace("\"", "")).ToArray();
            var call = Calls.Find(words[0]);
            var values = Args.FromWords(call, words[1..]);
            if (values[Param.Name] != null) throw new ArtException($"then: `{line}` has a `then` of its own");
            Args.Check(call, values);
            return (call, values);
        })];

    // What was changed stays, also when one of these can't be done.
    public static void Run(Studio studio, IEnumerable<(Call Call, JsonObject Values)> calls, Answer answer, string from)
    {
        foreach (var (call, values) in calls)
        {
            var one = Calls.Run(studio, call.Name, values, from);
            answer.Text = $"{answer.Text.TrimEnd()}\n\n---- {call.Name} ----\n{one.Text}";
            answer.Pictures.AddRange(one.Pictures);
        }
    }
}
