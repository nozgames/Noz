//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  guide: its pages and parts are short, and every call, entry and step they name is there.
//

using System.Text.RegularExpressions;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class GuideTests
{
    // Made elsewhere while this was written; off this list as soon as it is a call.
    private const string Coming = "ready";

    [Fact]
    public void A_page_is_read_whole_and_no_part_is_cut_off_by_a_shell()
    {
        foreach (var page in Guide.Pages) Assert.InRange(Guide.Of(page.Name).Length, 1000, 6000);
        foreach (var part in Guide.Parts) Assert.InRange(Guide.Of(part.Name).Length, 100, Guide.Most);
        Assert.InRange(Guide.Of("").Length, 1000, 5000);
        Assert.Empty(Guide.Pages.Concat(Guide.Parts).GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => g.Key));
        foreach (var part in Guide.Pages.Concat(Guide.Parts).Where(p => p.Name != "job")) Assert.Contains($"  guide {part.Name} ", Guide.Of(null));
        foreach (var page in Guide.Pages) Assert.Matches(@"`ready [\w:]+`[^\n]*$", page.Text);
    }

    [Fact]
    public void A_word_gives_what_is_said_of_it()
    {
        foreach (var (name, _, _) in Steps.All)
        {
            var said = Guide.Of(name);
            Assert.InRange(said.Length, 20, Guide.Most);
            if (!Guide.Pages.Concat(Guide.Parts).Any(p => p.Name == name)) { Assert.StartsWith("guide steps:\n- ", said); Assert.Contains($"`{name} ", said.Split("\n\n")[0]); }
        }
        Assert.Contains("palm", Guide.Of("fingers"));
        Assert.Contains("character", Assert.Throws<ArtException>(() => Guide.Of("nonsense")).Message);
    }

    // What stands in `...` or on a line of its own and begins with a call or a step.
    [Fact]
    public void Every_call_entry_and_step_it_names_is_there()
    {
        var steps = Steps.All.ToDictionary(s => s.Name, s => s.Options);
        var wrong = new List<string>();
        foreach (var part in Guide.Pages.Concat(Guide.Parts))
        {
            var said = Regex.Matches(part.Text, @"`([^`]+)`").Select(m => m.Groups[1].Value.Replace('\n', ' '))
                .Concat(part.Text.Split('\n').Where(l => l.StartsWith("    ", StringComparison.Ordinal)).Select(l => Regex.Split(l.Trim(), @"\s{4,}")[0]));
            foreach (var text in said) foreach (var why in Wrong(text, part.Name is "clip" or "clips" or "poses" or "lively" ? [] : steps, Guide.Pages.Contains(part))) wrong.Add($"{part.Name}: `{text}`: {why}");
        }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    private static IEnumerable<string> Wrong(string text, Dictionary<string, string[]> steps, bool page)
    {
        var words = Regex.Matches(text, @"(?:[^\s""]|""[^""]*"")+").Select(m => m.Value).ToArray();
        if (words.Length < 2) yield break;
        var verb = words[0];
        if (verb == "guide")
        {
            if (words[1] is not "<step>") { var missing = ""; try { Guide.Of(words[1]); } catch (ArtException e) { missing = e.Message; } if (missing.Length > 0) yield return missing; }
            yield break;
        }
        if (Calls.All.FirstOrDefault(c => c.Name == verb) is { } call)
        {
            foreach (var word in words[1..])
            {
                if (Regex.Match(word, "^([a-z]+)=(.*)$", RegexOptions.Singleline) is not { Success: true } entry) continue;
                var (name, value) = (entry.Groups[1].Value, entry.Groups[2].Value.Trim('"'));
                if (!call.Params.Any(p => p.Name == name)) yield return $"{verb} has no `{name}`";
                if (verb == "edit" && name == "do") foreach (var step in value.Split(';', StringSplitOptions.TrimEntries)) foreach (var why in Step(step.Split(' '), steps, true)) yield return why;
            }
        }
        // On a page a backticked line is a call, a step of `edit` or of `clip`, or it is nothing one could type.
        else if (steps.ContainsKey(verb)) foreach (var why in Step(words, steps, true)) yield return why;
        else if (page && verb != Coming && !Regex.IsMatch(ClipWork.About, $@"\b{Regex.Escape(verb)}\b")) yield return $"no call and no step `{verb}`";
    }

    private static IEnumerable<string> Step(string[] words, Dictionary<string, string[]> steps, bool known)
    {
        if (words[0] is "..." or ".." || words[0].EndsWith(".steps", StringComparison.Ordinal)) yield break;
        if (!steps.TryGetValue(words[0], out var options)) { if (known) yield return $"no step `{words[0]}`"; yield break; }
        if (words[0] is "corners" or "planes") yield break;     // every other name is one of theirs
        foreach (var word in words[1..])
            if (Regex.Match(word, "^([a-z_]+)=") is { Success: true } option && !options.Contains(option.Groups[1].Value)) yield return $"{words[0]} has no `{option.Groups[1].Value}`";
    }
}
