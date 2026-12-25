//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;

namespace NoZ.Drive;

// What a game's program says of its game (Driver.RunAsync). Everything but the first four has a default.
public sealed class Game
{
    public required string Name { get; init; }              // as people write it
    public required string Project { get; init; }           // the program that is played, from the root: src/platform/desktop/X.csproj
    public required string Solution { get; init; }          // in the root, which is known by it: X.slnx
    // The game's own arguments for an instance: who hosts, who joins where. game_start adds the shared ones.
    public required Func<GameRoot, string, JsonObject, IEnumerable<string>> StartArgs { get; init; }

    // Names the pipes, the state in the temp folder, the MCP server: lower case, the name's own letters.
    public string Short { get => field ??= new string([.. Name.Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant(); init; }
    // The game's program, its dll without the ending: its running copies are in artifacts/temp/<Program>/run.
    public string Program { get => field ??= System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "Drive"; init; }
    // <NAME>_ROOT is the working copy the tools act on, <NAME>_ON=mac starts games on the Mac.
    public string Variable(string what) => Short.ToUpperInvariant() + "_" + what;

    // The instances beside `host`: those that join it, and those that stand alone.
    public string[] Joins { get; init; } = ["c1", "c2", "c3"];
    public string[] Alone { get; init; } = [];
    public string NameSays { get; init; } = "Instance name.";

    // What the MCP server says of itself.
    public string Instructions { get; init; } = "";
    // Lines for `drive help`: a call of the game's own tools each, without `drive`.
    public string[] Examples { get; init; } = [];

    // The buttons of `cmd`, as JSON schema properties, each after a comma. A number, a boolean or a word goes on as it is.
    public string InputProps { get; init; } = "";
    // True for a player input the game can't take as one (sound_take says so before it starts).
    public Func<JsonObject, bool>? RefuseInput { get; init; }

    // game_start's further properties (the same way), a sentence on them, and the arguments StartArgs makes itself.
    public string StartProps { get; init; } = "";
    public string StartSays { get; init; } = "";
    public string[] StartOwns { get; init; } = [];
    // The property that starts a client before there is a host (at a title screen). Empty: none does.
    public string JoinsLater { get; init; } = "";

    // What the game draws over the picture: the key in the state of the `level` query that says it is hidden, and
    // the console line that shows or hides it (`hud 1`). The first is the HUD; the others are never in a picture.
    public (string State, string Line)[] Overlays { get; init; } = [("hideHud", "hud")];
    // Puts back what was going on around a note, for a picture of it. Null: nothing can be.
    public NoteReplay? NoteReplay { get; init; }

    public Suite[] Suites { get; init; } = [];

    // The docs check: folders and files it leaves alone, and the page with the block <!-- generated: knobs --> (the
    // table of the <NAME>_* environment variables in the source). Empty: there is none.
    public string[] DocsSkip { get; init; } = [];
    public string Knobs { get; init; } = "";

    // How `frame_rate` measures this game (Driver.FrameRate.cs). Null: there is no such tool.
    public FrameRatePlan? FrameRate { get; init; }

    // The game's own tools, after the shared ones.
    public Func<IEnumerable<ToolDef>> Tools { get; init; } = () => [];
}

// `test`'s suites. Settings: a runsettings file. Solution: it starts the game, so all is built first. Assets: it reads
// the imported ones. Minutes: how long it may take, a few times what it does on the slower PC.
public sealed record Suite(string Name, string Project, int TimeoutMinutes, string What)
{
    public string? Settings { get; init; }
    public bool Solution { get; init; }
    public bool Assets { get; init; } = true;
}

// Name: note_review's and note_shot's property that asks for it, Says: its description (after "With clean, "), What:
// what is put back, in the plural. Lines: the console lines for a note, from its name and its saved state; each gets a
// name for what it made as its last word. Clear: the line that takes away what has that name.
public sealed record NoteReplay(string Name, string Says, string What, string Clear, Func<string, JsonNode, string[]> Lines);
