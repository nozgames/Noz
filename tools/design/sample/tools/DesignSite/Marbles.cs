using NoZ.Design;

return await DesignProgram.Run(args, new Marbles());

// A made-up game, to try the shared part on: its numbers stand for a game's own tables.
sealed class Marbles : Game
{
    static readonly Dictionary<string, Number> Table = new Number[]
    {
        new("marble.TopSpeed", "Top speed", 6, "m/s"),
        new("marble.PushMs", "A push lasts", 0.4, "s"),
        new("marble.Players", "Players", 4, "players"),
        new("track.Length", "A track", 60, "m"),
        new("track-seconds", "The fastest run", 10, "s", Calculated: true),
    }.ToDictionary(n => n.Reference);

    public override string Name => "Marbles";
    public override string Accent => "#f0b64a";
    public override IReadOnlyCollection<string> Calculated => [.. Table.Keys.Where(k => !k.Contains('.'))];
    public override IEnumerable<string> Numbers(string root) => Table.Keys;
    public override IEnumerable<string> MustShow(string root) => Table.Keys.Where(k => k.Contains('.'));
    public override Number? Number(string reference, string root, out string? problem)
    {
        problem = Table.ContainsKey(reference) ? null : $"no number {reference}: {string.Join(", ", Table.Keys)}";
        return Table.GetValueOrDefault(reference);
    }
    public override string? NotOfTheGame(string name, string root) => name is "marble" or "track" ? null : $"{name}: marble, track, or a path from the root";
}
