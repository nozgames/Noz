//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using NoZ.Drive;
using System.Text.Json.Nodes;

namespace SampleDrive;

// A game that is not there, for the tests, with one of everything a game may say of itself.
public static class SampleGame
{
    public static readonly Game Game = new()
    {
        Name = "Sample",
        Project = "src/platform/desktop/Sample.Desktop.csproj",
        Solution = "Sample.slnx",
        Program = "SampleDrive",
        Alone = ["alone"],
        StartArgs = (root, name, a) =>
        [
            .. name == "host" ? new[] { "--host", Port(root) } : name is "alone" or Driver.FrameRateHere or Driver.FrameRateThere ? ["--host", "0"] : ["--connect", "127.0.0.1:" + Port(root)],
            .. Driver.Bool(a, "title") ? new[] { "--title" } : [],
        ],
        StartProps = """
            ,"title":{"type":"boolean","description":"Start at the title screen."}
            """,
        StartSays = "'alone' hosts for nobody. ",
        StartOwns = ["--title"],
        JoinsLater = "title",
        InputProps = """
            ,"jump":{"type":"boolean"}
            ,"crouch":{"type":"boolean"}
            ,"reload":{"type":"boolean"}
            ,"attack":{"type":"boolean","description":"Hold attack."}
            ,"weapon":{"type":"string","enum":["primary","sidearm","toggle"]}
            """,
        RefuseInput = cmd => Driver.Bool(cmd, "crouch") && Driver.Bool(cmd, "jump"),
        Overlays = [("hideHud", "hud"), ("hideViewModel", "viewmodel")],
        NoteReplay = new("lamps", "light the lamps that were lit.", "lit lamps", "lamp clear", (_, state) =>
            [.. (state["lamps"] as JsonArray ?? []).Select(at => at!.ToString() is var s && s.Contains(';') ? throw new ToolException("A lamp needs three numbers.") : "lamp " + s)]),
        FrameRate = new()
        {
            Parts = [("grass", "grass 0", "grass 1"), ("low", "preset low; shadows 0", "preset high")],
            Says = "Runs a walk round the yard. ",
            Clock = async run => (double)(await run.Ask("walk", []))["seconds"]!,
        },
        Suites =
        [
            new("drive", "tests/SampleDrive.Tests/SampleDrive.Tests.csproj", 5, "these tools") { Assets = false },
            new("game", "tests/Sample.Tests/Sample.Tests.csproj", 15, "the game's logic"),
            new("e2e", "tests/Sample.Diagnostics.Tests/Sample.Diagnostics.Tests.csproj", 45, "the game end to end") { Settings = "tests/Sample.Diagnostics.Tests/e2e.runsettings", Solution = true },
        ],
        Knobs = "tests/Sample.Tests/README.md",
        Examples = ["hello host"],
        Tools = () => [new("hello", "Say hello.", Driver.Schema(Driver.RootProp), [], (_, _) => Task.FromResult(ToolResult.Text("hello")))],
    };

    static string Port(GameRoot root) => root.Port.ToString(CultureInfo.InvariantCulture);
}
