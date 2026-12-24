using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// The states, on the sample design: set with the tool as an agent does, read on the pages.
public sealed class StateTests
{
    static string Row(string html, string id) => Regex.Match(html, $"<tr data-id=\"{Regex.Escape(id)}\".*?</tr>", RegexOptions.Singleline).Value;
    static string Stateline(string html) => Regex.Match(html, "<div class=\"stateline\">.*?</div>", RegexOptions.Singleline).Value;
    // An area's things on Status.
    static string Area(string html, string id) => Regex.Match(html, $"<h2 id=\"{id}\">.*?(?=<h2 id=|</main>)", RegexOptions.Singleline).Value;
    // What a state's icon starts with; the thing's own page has it and the word in one span.
    static string Icon(DevState s) => $"<span class=\"state s-{States.Key(s)}\" role=\"img\" title=\"{States.Name(s)}\" aria-label=\"{States.Name(s)}\"><svg ";
    static string Titled(DevState s) => $"<div class=\"stateline\"><span class=\"statename s-{States.Key(s)}\">" + Icon(s);
    static string Refused(Action call) => Assert.Throws<DesignToolException>(call).Message;
    static string Text(string html) => Regex.Replace(html, "<[^>]*>", " ");
    static readonly DevState[] AllStates = Enum.GetValues<DevState>();

    [Fact]
    public async Task WithNoEntryWhatTheGameHasIsInDevelopmentAndTheRestIdeas()
    {
        await using var site = await TestSite.Sample();
        var view = new StateView(ItemTree.From(site.Data), new Dictionary<string, StateEntry>());
        Assert.Equal(site.Data.Things.Count, view.Tree.All.Count());
        foreach (var t in site.Data.Things)
            Assert.Equal(t.Game.Count > 0 ? DevState.Development : DevState.Idea, view.Shown(t.Id));
        Assert.Equal(DevState.Development, view.Shown("play.throw"));
        Assert.Equal(DevState.Idea, view.Shown("play.curl"));
        Assert.Equal(["goal.mouth", "goal.net", "goal.horn"], view.Find("field.goal")!.Children.Select(c => c.Id));
        Assert.DoesNotContain(view.Tree.Top, i => i.Id.StartsWith("goal.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheFileIsOneSortedLineAnIdAndReadsBack()
    {
        await using var site = await TestSite.Sample();
        site.Agent().State(TestSite.Args(new { page = "Curl", state = "backlog", note = "after the first match" }));
        site.State("play.catch", "development");
        site.State("field.glass", "ruledout");
        var text = File.ReadAllText(site.Paths.StateFile);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("{", lines[0]);
        Assert.Equal("}", lines[^1]);
        var ids = lines[1..^1].Select(l => Regex.Match(l, "^  \"([^\"]+)\": \\{").Groups[1].Value).ToList();
        Assert.Equal(["field.glass", "play.catch", "play.curl"], ids);
        var today = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");
        Assert.Equal($"  \"play.curl\": {{ \"state\": \"backlog\", \"date\": \"{today}\", \"note\": \"after the first match\" }}", lines[3]);
        var read = StateStore.Parse(text);
        Assert.Equal(text, StateStore.Format(read));
        Assert.Equal(new StateEntry(DevState.Backlog, today, "after the first match"), read["play.curl"]);
        // Nothing recorded: an empty object.
        Assert.Equal("{}\n", StateStore.Format(new Dictionary<string, StateEntry>()));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ARecordedStateShowsOnThePageAtTheNextRequest()
    {
        await using var site = await TestSite.Sample();
        Assert.Contains(Icon(DevState.Development), Row(await site.Get("/arenas/goal"), "goal.mouth"));
        Assert.StartsWith("goal.mouth: development -> complete\n", site.State("goal.mouth", "complete"));
        var page = await site.Get("/arenas/goal");
        Assert.Contains(Icon(DevState.Complete), Row(page, "goal.mouth"));
        Assert.Contains("<span class=\"pcount\">1 of 3</span>", Stateline(page));
        Assert.Contains("in the build", Stateline(page));
        Assert.StartsWith(Titled(DevState.Complete), Stateline(await site.Get("/arenas/mouth")));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AParentIsCompleteOnlyWithEveryPartResolved()
    {
        await using var site = await TestSite.Sample();
        // Open parts refuse it, and say which.
        var output = Refused(() => site.State("field.goal", "complete"));
        Assert.Contains("3 parts open", output);
        foreach (var part in new[] { "goal.mouth", "goal.net", "goal.horn" }) Assert.Contains(part, output);
        Assert.False(File.Exists(site.Paths.StateFile));

        site.State("goal.mouth", "ruledout");
        site.State("goal.horn", "backlog");
        output = Refused(() => site.State("field.goal", "complete"));
        Assert.Contains("1 part open", output);
        Assert.Contains("goal.net", output);

        site.State("goal.net", "complete");
        site.State("field.goal", "complete");
        var page = await site.Get("/arenas/goal");
        Assert.StartsWith(Titled(DevState.Complete), Stateline(page));
        Assert.Contains("<span class=\"pcount\">3 of 3</span>", Stateline(page));
        Assert.Contains(Icon(DevState.Complete), Row(await site.Get("/arenas"), "field.goal"));

        // A part opened again takes it back to in development by itself; its own entry stays complete.
        Assert.Contains("field.goal shows development now", site.State("goal.horn", "development"));
        page = await site.Get("/arenas/goal");
        Assert.StartsWith(Titled(DevState.Development), Stateline(page));
        Assert.Contains("<span class=\"pcount\">2 of 3</span>", Stateline(page));
        Assert.Contains("\"field.goal\": { \"state\": \"complete\"", File.ReadAllText(site.Paths.StateFile));
        Assert.Contains("field.goal (Goal): development, recorded complete, set ", site.State("field.goal"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ChildrenSetsTheOpenPartsWithTheParent()
    {
        await using var site = await TestSite.Sample();
        site.Page("net.rope", "name: The lid\narea: arenas\nparent: goal.net", "A part of a part.");
        site.State("goal.horn", "backlog");
        // Not over a todo on one of them: that is the user's word.
        site.Todo("goal.mouth", "slower");
        var output = Refused(() => site.State("field.goal", "complete", parts: true));
        Assert.Contains("goal.mouth can't be complete", output);
        Assert.Contains("slower", output);
        site.Finish("slower");

        output = site.State("field.goal", "complete", parts: true);
        Assert.Contains("with 3 open parts", output);
        var entries = StateStore.Parse(File.ReadAllText(site.Paths.StateFile));
        Assert.Equal(DevState.Backlog, entries["goal.horn"].State);
        foreach (var id in new[] { "field.goal", "goal.mouth", "goal.net", "net.rope" })
            Assert.Equal(DevState.Complete, entries[id].State);
        var page = await site.Get("/arenas/goal");
        Assert.StartsWith(Titled(DevState.Complete), Stateline(page));
        Assert.Contains(Icon(DevState.Backlog), Row(page, "goal.horn"));
        Assert.Contains("<span class=\"pcount\">3 of 3</span>", Stateline(page));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task TheProgressCountsOnThePageAndOnStatus()
    {
        await using var site = await TestSite.Sample();
        site.State("goal.mouth", "complete");
        site.State("goal.horn", "ruledout");
        site.State("field.grid", "backlog");
        Assert.Contains("<span class=\"pcount\">2 of 3</span>", Stateline(await site.Get("/arenas/goal")));
        var status = await site.Get("/status");
        Assert.Contains("<span class=\"pcount\">2 of 3</span>", Row(status, "field.goal"));
        // An area counts its things, not their parts: resolved, and how many are in each state, a dash for none.
        var arena = Row(status, "status/arenas");
        Assert.Contains("<span class=\"pcount\">1 of 3</span>", arena);
        string Count(string what) => Regex.Match(arena, $"data-id=\"status/arenas/{what}\">([^<]*)<").Groups[1].Value;
        Assert.Equal(["2", "–", "–", "1", "–", "–"], new[] { "development", "idea", "complete", "backlog", "ruledout", "todos" }.Select(Count));
        site.Todo("goal.net", "too loud");
        site.Todo("arenas", "more of them");
        arena = Row(await site.Get("/status"), "status/arenas");
        Assert.Equal("2", Count("todos"));
        var all = ItemTree.From(site.Data).Top.Count;
        Assert.Contains($"<span class=\"pcount\">1 of {all}</span>", Regex.Match(status, "<div class=\"gameprogress\">.*?</div>", RegexOptions.Singleline).Value);
        // No parts, no bar.
        Assert.DoesNotContain("class=\"progress\"", Stateline(await site.Get("/play/catch")));
        // Nothing of it on the area's page.
        var area = await site.Get("/arenas");
        foreach (var said in new[] { "class=\"progress\"", "pcount", "todocount\">", "class=\"sec " }) Assert.DoesNotContain(said, area);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task StatusIsInSectionsByState()
    {
        await using var site = await TestSite.Sample();
        site.State("play.turbo", "backlog");
        site.State("play.catch", "complete");
        var list = Area(await site.Get("/status"), "play");
        var sections = Regex.Matches(list, "<span class=\"sec s-([a-z]+)\">").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["development", "idea", "complete", "backlog"], sections);
        Assert.Equal(["play.throw", "play.curl", "play.catch", "play.turbo"], Regex.Matches(list, "<tr data-id=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
        Assert.Contains("<b>Ideas</b>", list);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ARuledOutThingLeavesItsListAndItsParentsRows()
    {
        await using var site = await TestSite.Sample();
        site.State("play.curl", "ruledout");
        site.State("goal.horn", "ruledout");
        Assert.Empty(Row(await site.Get("/play"), "play.curl"));
        var list = Area(await site.Get("/status"), "play");
        Assert.Empty(Row(list, "play.curl"));
        var fold = Regex.Match(list, "<details class=\"ruledout\">.*?</details>", RegexOptions.Singleline).Value;
        Assert.Contains("<summary>Ruled out (1)</summary>", fold);
        Assert.Contains("href=\"/play/curl\"", fold);
        var goal = await site.Get("/arenas/goal");
        Assert.Empty(Row(goal, "goal.horn"));
        Assert.Contains("<li data-id=\"goal.horn\">" + Icon(DevState.RuledOut), goal);
        // Its own page is still there, saying so.
        Assert.StartsWith(Titled(DevState.RuledOut), Stateline(await site.Get("/play/curl")));
    }

    [Fact]
    public void EveryStateDrawsAnIconOfItsOwnNamedByIt()
    {
        var shapes = AllStates.Select(s => Regex.Match(States.Icon(s), "<svg.*</svg>").Value).ToList();
        Assert.All(shapes, s => Assert.NotEmpty(s));
        Assert.Equal(5, shapes.Distinct().Count());
        foreach (var s in AllStates)
        {
            Assert.StartsWith(Icon(s), States.Icon(s));
            Assert.Contains("currentColor", States.Icon(s));
            Assert.Empty(Text(States.Icon(s)).Trim());
        }
    }

    // On every list: the icon alone in the row's first cell, the word nowhere in the row.
    [Fact, Trait("Binds", "loopback")]
    public async Task EveryListRowStartsWithItsStatesIconAndHoldsNoStateWord()
    {
        await using var site = await TestSite.Sample();
        site.State("play.turbo", "backlog");
        site.State("play.catch", "complete");
        site.State("field.grid", "ruledout");
        var view = new StateView(ItemTree.From(site.Data), StateStore.Parse(File.ReadAllText(site.Paths.StateFile)));
        var seen = new HashSet<DevState>();
        foreach (var area in site.Data.Areas.Select(a => a.Id))
        {
            var html = Area(await site.Get("/status"), area);
            foreach (var item in view.Tree.InArea(area))
            {
                var state = view.Shown(item);
                seen.Add(state);
                if (state == DevState.RuledOut)
                {
                    Assert.Contains($"<li data-id=\"{item.Id}\">" + States.Icon(state) + "<a ", html);
                    continue;
                }
                var row = Row(html, item.Id);
                Assert.StartsWith($"<tr data-id=\"{item.Id}\" class=\"st-{States.Key(state)}\"><td class=\"mark\">{States.Icon(state)}</td><td class=\"thing\" data-sort=\"{Html.E(item.Name)}\">", row);
                Assert.Single(Regex.Matches(row, "class=\"state "));
                Assert.DoesNotContain("class=\"bar\"", row);
                foreach (var s in AllStates) Assert.DoesNotContain(States.Name(s), Text(row));
            }
            // The sections' headings are the legend: the same icon and the word.
            foreach (Match m in Regex.Matches(html, "<span class=\"sec s-([a-z]+)\">(.*?)<b>(.*?)</b>"))
            {
                var s = States.Parse(m.Groups[1].Value)!.Value;
                Assert.Equal(States.Icon(s), m.Groups[2].Value);
                Assert.Equal(States.Heading(s), m.Groups[3].Value);
            }
        }
        Assert.Equal(AllStates, seen.Order());
    }

    // Its icon and the word once, above the title at the right, and nowhere else.
    [Fact, Trait("Binds", "loopback")]
    public async Task AThingsPageSaysItsStateOnce()
    {
        await using var site = await TestSite.Sample();
        foreach (var path in new[] { "/play/throw", "/arenas/goal" })
        {
            var html = await site.Get(path);
            Assert.StartsWith(Titled(DevState.Development), Stateline(html));
            Assert.Contains("</svg></span>In development</span>", Stateline(html));
            Assert.Single(Regex.Matches(Text(html), "In development"));
        }
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ARowCountsItsPartsOnlyWhenThereAreSeveral()
    {
        await using var site = await TestSite.Sample();
        var list = await site.Get("/status");
        Assert.Contains("<span class=\"pcount\">0 of 3</span>", Row(list, "field.goal"));
        Assert.DoesNotContain("pcount", Row(list, "field.glass"));
        Assert.DoesNotContain("pcount", Row(list, "field.grid"));
        // One part is counted on the thing's own page.
        Assert.Contains("<span class=\"pcount\">0 of 1</span>", Stateline(await site.Get("/arenas/glass")));
    }

    // Half a merge in the file: the pages are there and say so, and nothing is written over it.
    [Fact, Trait("Binds", "loopback")]
    public async Task AFileThatCantBeReadTakesNoPageDown()
    {
        await using var site = await TestSite.Sample();
        const string broken = "{\n<<<<<<< HEAD\n  \"play.turbo\": { \"state\": \"complete\", \"date\": \"2026-12-19\" }\n";
        File.WriteAllText(site.Paths.StateFile, broken);
        foreach (var path in new[] { "/", "/status", "/play", "/play/turbo", "/todos", "/concepts" })
            Assert.Contains("<p class=\"error\">design/state.json: ", await site.Get(path));
        foreach (var args in new object[] { new { }, new { page = "play.turbo" }, new { page = "play.turbo", state = "idea" } })
        {
            var output = Refused(() => site.Agent().State(TestSite.Args(args)));
            Assert.StartsWith("design/state.json: ", output);
        }
        Assert.Equal(broken, File.ReadAllText(site.Paths.StateFile));
    }

    // An entry that is no state is the user's word mistyped: said everywhere, and never written away.
    [Theory, Trait("Binds", "loopback")]
    [InlineData("\"play.armor\": \"complete\"", "play.armor")]
    [InlineData("\"play.turbo\": { \"state\": \"done\", \"date\": \"2026-12-19\", \"note\": \"the user said done\" }", "play.turbo")]
    [InlineData("\"play.turbo\": { \"date\": \"2026-12-19\" }", "play.turbo")]
    [InlineData("\"play.turbo\": { \"state\": 3 }", "play.turbo")]
    public async Task AnEntryThatIsNoStateIsAnErrorAndStays(string entry, string id)
    {
        await using var site = await TestSite.Sample();
        var text = "{\n  \"play.catch\": { \"state\": \"complete\", \"date\": \"2026-12-19\" },\n  " + entry + "\n}\n";
        File.WriteAllText(site.Paths.StateFile, text);
        foreach (var path in new[] { "/", "/play", "/play/catch", "/todos" })
            Assert.Contains("<p class=\"error\">design/state.json: " + id + " ", await site.Get(path));
        Assert.Contains(Check.Find(site.Paths).Errors, e => e.StartsWith("design/state.json: " + id + " ", StringComparison.Ordinal));
        Assert.Contains(id, Refused(() => site.State("play.throw", "development")));
        Assert.Equal(text, File.ReadAllText(site.Paths.StateFile));
    }

    [Fact]
    public async Task TheCountsHaveThePartsOfParts()
    {
        await using var site = await TestSite.Sample();
        site.Page("net.rope", "name: The lid\narea: arenas\nparent: goal.net", "A part of a part.");
        site.Page("rope.knot", "name: The hinge\narea: arenas\nparent: net.rope", "And of that.");
        site.State("rope.knot", "complete");
        // Three of the goal, the two below them, and the marks on the glass.
        Assert.Contains("(and 1 of 6 parts resolved)", site.Agent().State([]));
    }

    // States are the agents' tool's: no page has a control or a route that sets one.
    [Fact, Trait("Binds", "loopback")]
    public async Task NoPageSetsAState()
    {
        await using var site = await TestSite.Sample();
        foreach (var path in new[] { "/", "/status", "/play", "/play/throw", "/arenas/goal", "/todos", "/concepts" })
        {
            var html = await site.Get(path);
            Assert.DoesNotContain("<button", html);
            Assert.DoesNotContain("<input", html);
        }
        var post = await site.Http.PostAsync("/api/state", new StringContent("{\"id\":\"play.throw\",\"state\":\"complete\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        Assert.False(File.Exists(site.Paths.StateFile));
    }

    [Fact]
    public async Task WhatIsWrongIsSaidAtOnceAndNothingIsSet()
    {
        await using var site = await TestSite.Sample();
        var why = Refused(() => site.Agent().State(TestSite.Args(new
        {
            states = new object[]
            {
                new { page = "play.turbo", state = "backlog" },
                new { page = "play.nothing", state = "idea" },
                new { page = "play.throw", state = "done" },
                new { page = "play", state = "idea" },
                new { page = "Curl", state = "complete" },
                new { state = "idea" },
            },
        })));
        foreach (var said in new[] { "no page 'play.nothing'", "no state 'done'", "play has no state", "complete is the user's to say", "- no page\n" }) Assert.Contains(said, why + "\n");
        Assert.False(File.Exists(site.Paths.StateFile));
        // Every state is accepted for a thing without open parts.
        foreach (var s in new[] { "idea", "development", "complete", "backlog", "ruledout" }) site.State("play.turbo", s);
        Assert.Contains("play: 2 development, 1 idea, 1 ruledout", site.Agent().State([]));
        Assert.Contains("play.turbo (Turbo): ruledout, set ", site.State("Turbo"));
        Assert.Contains("\"they said so\"", site.State("Turbo"));
    }

    // A thing with its parts in one call, whichever is named first.
    [Fact]
    public async Task SeveralAreSetInOneCall()
    {
        await using var site = await TestSite.Sample();
        site.Agent().State(TestSite.Args(new
        {
            states = new object[]
            {
                new { page = "field.goal", state = "complete", said = "good" },
                new { page = new[] { "goal.mouth", "goal.net" }, state = "complete", said = "good" },
                new { page = "goal.horn", state = "ruled out", said = "no horn" },
            },
        }));
        var entries = StateStore.Parse(File.ReadAllText(site.Paths.StateFile));
        Assert.Equal(4, entries.Count);
        Assert.Equal((DevState.RuledOut, "no horn"), (entries["goal.horn"].State, entries["goal.horn"].Note));
        Assert.Contains("field.goal (Goal, complete): ", site.Find(new { words = "goal", kind = "page" }));
        await Parallel.ForEachAsync(new[] { "play.throw", "play.turbo", "play.curl", "play.catch", "field.glass", "field.grid" }, (p, _) => { site.State(p, "backlog"); return ValueTask.CompletedTask; });
        Assert.Equal(10, StateStore.Parse(File.ReadAllText(site.Paths.StateFile)).Count);
    }
}
