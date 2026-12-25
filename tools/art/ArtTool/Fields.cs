//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a call is written wherever this tool says one: with its fields, as an MCP client gives them. `look zebra lion clip=run` is
//  how one types it at a shell, and how the guide's pages and the answers have it in the source; `look mesh=zebra,lion clip=run`
//  is what whoever reads them gets, and a shell takes that as well. Done where words leave the program (Mcp, Front).
//

using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Fields
{
    [GeneratedRegex(@"(?:[^\s""]|""[^""]*"")+")]
    private static partial Regex Word();

    [GeneratedRegex(@"^[a-z]+=")]
    private static partial Regex HasKey();

    private static readonly string Names = string.Join('|', Calls.All.Select(c => c.Name));

    private static readonly Regex Ticked = new($@"`((?:{Names}) [^`]+)`");
    // Without them only what can be nothing else: a call and one name before a field, or as all that stands behind a colon.
    private static readonly Regex Plain = new($@"(?<![\w`.=/-])({Names}) ((?:[^\s""=`(]|""[^""]*"")+)(?= [a-z]+=)|(?<=: )({Names}) ([^\s""=`(,;]+)(?=\r?$|; )", RegexOptions.Multiline);

    public static string In(string text)
    {
        text = Ticked.Replace(text, m => $"`{Of(m.Groups[1].Value)}`");
        return Plain.Replace(text, m => m.Groups[1].Success ? $"{m.Groups[1].Value} {MainOf(m.Groups[1].Value)}={m.Groups[2].Value}" : $"{m.Groups[3].Value} {MainOf(m.Groups[3].Value)}={m.Groups[4].Value}");
    }

    private static string MainOf(string call) => Calls.Find(call).Params.First(p => p.Main).Name;

    // One call: what has no name belongs to its main entry.
    public static string Of(string call)
    {
        var words = Word().Matches(call.Replace('\n', ' ')).Select(m => m.Value).ToArray();
        if (Calls.All.FirstOrDefault(c => c.Name == words[0])?.Params.FirstOrDefault(p => p.Main) is not { } main) return call;
        // A dash ends the example; what comes behind it is said of it.
        string[] bare = [.. words.Skip(1).TakeWhile(w => !HasKey().IsMatch(w))], rest = [.. words.Skip(1 + bare.Length)];
        if (bare.Length == 0) return call;
        var value = main.Kind == ParamKind.List ? string.Join(',', bare.Select(b => b.TrimEnd(','))) : bare.Length > 1 ? $"\"{string.Join(' ', bare)}\"" : bare[0];
        // More of them behind a field.
        return string.Join(' ', [words[0], $"{main.Name}={value}", .. rest]);
    }
}
