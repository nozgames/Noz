using System.Runtime.CompilerServices;

namespace NoZ.Design.Tests;

// The tests' own game: a few tables, a number worked out, a block of its own and an arena a level file.
public sealed class TestGame : Game
{
    [ModuleInitializer]
    internal static void Use() => Current = new TestGame();

    static readonly Dictionary<string, Number> All = new Number[]
    {
        new("ball.ThrowSpeed", "Throw speed", 23.4125, "m/s"),
        new("ball.Gravity", "Gravity", 12.5, "m/s²"),
        new("turbo.SpeedScale", "Speed", 1.35, "×"),
        new("turbo.Meter", "Meter", 1000, ""),
        new("turbo.BoostSpeed", "Boost speed", 9.4, "m/s"),
        new("movement.RunSpeed", "Run speed", 10, "m/s"),
        new("movement.CarryScale", "Speed with the ball", 0.85, "×"),
        new("movement.DuckScale", "Speed ducked", 0.25, "×"),
        new("match.TeamSize", "A team", 5, "players"),
        new("match.Goalies", "In goal", 1, "players"),
        new("match.GoalLimit", "First to", 15, "goals"),
        new("check.KnockMs", "Knocked for", 0.6, "s"),
        new("turbo-speed", "With turbo", 13.5, "m/s", Calculated: true),
        new("ball-size", "The ball", 0.5, "m", Calculated: true),
    }.ToDictionary(n => n.Reference);

    public static readonly string[] Tables = [.. All.Keys.Where(k => k.Contains('.')).Select(k => k.Split('.')[0]).Distinct()];
    public static double Of(string reference) => All[reference].Value;

    public override string Name => "Testball";
    public override IReadOnlyCollection<string> Calculated => [.. All.Keys.Where(k => !k.Contains('.'))];
    public override IEnumerable<string> Numbers(string root) => All.Keys;
    public override IEnumerable<string> MustShow(string root) => All.Keys.Where(k => k.Contains('.'));
    public override Number? Number(string reference, string root, out string? problem)
    {
        problem = All.ContainsKey(reference) ? null : $"no number {reference}";
        return All.GetValueOrDefault(reference);
    }

    public override string? NotOfTheGame(string name, string root) => Tables.Contains(name) ? null : $"{name}: no table";

    // An arena.<name> is assets/level/<name>.level.
    static string LevelOf(string root, string name) => Path.Combine(root, "assets", "level", name + ".level");
    public override bool InBuild(string page, string root) => page.StartsWith("arena.", StringComparison.Ordinal) && File.Exists(LevelOf(root, page[6..]));
    public override IEnumerable<string> Missing(DesignData data) => File.Exists(Path.Combine(data.Paths.Root, "assets", "wanted.txt")) ? ["no src/New.cs"] : [];
    public override IEnumerable<string> Check(DesignData data) => !Directory.Exists(Path.Combine(data.Paths.Root, "assets", "level")) ? [] :
        Directory.GetFiles(Path.Combine(data.Paths.Root, "assets", "level"), "*.level").Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(n => data.Thing("arena." + n) == null).Select(n => $"{n}.level has no page design/pages/arena.{n}.md");

    // What it makes itself: the lines of its own table, src/data/things.json.
    static List<Made> Table(string root) => Path.Combine(root, "src", "data", "things.json") is var file && File.Exists(file)
        ? System.Text.Json.JsonSerializer.Deserialize<List<Made>>(File.ReadAllText(file), System.Text.Json.JsonSerializerOptions.Web)! : [];
    public override IEnumerable<Made> Things(string root) => Table(root);
    public override IEnumerable<Tile> Tiles(Thing thing, string root) => thing.Id == "gun.rifle" ? [new("damage", "Damage", "30"), new("dps", "DPS", "300", Note: "a second", Calculated: true)] : [];
    public override string Body(Thing thing, Drawing on) => thing.Id != "gun.rifle" ? "" :
        "<h2>Mods</h2>\n" + string.Concat(on.Data.ChildrenOf(thing.Id).Where(c => !on.States.RuledOut(c.Id)).Select(c => $"<p class=\"mod\">{on.Icon(c.Id)}{on.Named(c.Id)}</p>\n")) + on.Folds(on.Data.ChildrenOf(thing.Id).Select(c => c.Id));
    public override string? Body(AreaRow area, Drawing on) => area.Id != "guns" ? null : "<table class=\"list own\">" + string.Concat(on.Data.ListOf("guns").Select(t => $"<tr><td>{on.Icon(t.Id)}{on.Named(t.Id, space: true)}</td></tr>")) + "</table>\n";
    public override string? Picture(string page, string root) => page == "gun.rifle" ? Path.Combine(root, "assets", "rifle.png") : null;
    public override IEnumerable<string> About(Note note, string root) => note.Level == "range" ? ["gun.rifle", "gun.none"] : [];

    public override IReadOnlyList<string> Blocks => ["table"];
    public override Directive Block(string source, string name, IReadOnlyList<string> names, IReadOnlyList<string> texts) =>
        names is ["throws"] && texts.Count == 0 ? new ThrowsDirective(source) : new BadDirective(source, name, "it is {{table throws}}");

    sealed record ThrowsDirective(string Source) : DrawnDirective(Source)
    {
        public override void Draw(System.Text.StringBuilder sb, View view) => new Grid("throws", "Angle", ["Far", "Highest"], ["m", "m"], ["0°", "45°"], [[7.26, 1.6], [44, 12.345]]).Draw(sb);
    }
}
