//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

// `docs`: the docs check, the staleness list and the generated blocks (Docs.cs; docs/README.md
// "Keeping the docs current").
public static partial class Driver
{
    public static List<ToolDef> DocsDefs() =>
    [
        new("docs",
            "The docs (docs/README.md is their index). verb=check: every citation of a doc's section (`docs/x.md \"Section\"`, `README.md \"Section\"`) in the code, tests, tools, CLAUDE.md, AGENTS.md, the design site's pages and the docs names a file and a heading it has; every .md path named exists; every relative link in a doc resolves; every doc is in the index and every generated block is current. One line per problem with how to fix it; an error when any (the same as the test DocsCheckTests, in the mcp suite). verb=stale: the docs whose code (the index's globs) changed since the doc last did, most commits first, from git; informational (doc= one doc, or part of its path). verb=generate: rewrite the generated blocks (the table of the tests' environment knobs). From a shell: drive docs check, drive docs stale, drive docs stale --doc pressure, drive docs generate.",
            Schema(RootProp + """
                ,"verb":{"type":"string","enum":["check","stale","generate"],"description":"check (default), stale or generate."}
                ,"doc":{"type":"string","description":"stale only: one doc, or part of its path."}
                ,"most":{"type":"integer","description":"stale: rows shown (default 25); check: problems shown (default 200)."}
                """),
            ["verb", "doc"], DocsTool),
    ];

    public static Task<ToolResult> DocsTool(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root")).Path;
        var verb = (Str(a, "verb") ?? "check").ToLowerInvariant();
        switch (verb)
        {
            case "check":
            {
                var (problems, elsewhere, note) = Docs.Look(root);
                var said = (note.Length > 0 ? "\n" + note : "") + (elsewhere.Count > 0 ? $"\nNamed by the design site and not in this worktree, on another branch or wrong ({elsewhere.Count}, not counted):\n{string.Join('\n', elsewhere.Take(20))}" : "");
                if (problems.Count == 0) return Task.FromResult(ToolResult.Text("docs check: no problems." + said));
                var most = (int)(Num(a, "most") ?? 200);
                var b = new StringBuilder($"docs check: {problems.Count} problem{(problems.Count == 1 ? "" : "s")} (docs/README.md \"Keeping the docs current\")\n");
                foreach (var p in problems.Take(most)) b.Append(p).Append('\n');
                if (problems.Count > most) b.Append($"... and {problems.Count - most} more (most=)\n");
                return Task.FromResult(ToolResult.Text(b.ToString().TrimEnd() + said, true));
            }
            case "stale":
            {
                var rows = Docs.Stale(root, Str(a, "doc"));
                var most = (int)(Num(a, "most") ?? 25);
                var b = new StringBuilder("docs stale: the commits to each doc's code since the doc last changed (informational; docs/README.md lists the code)\n");
                b.Append("commits  files  doc changed  code changed  doc  (kind): most changed files\n");
                foreach (var r in rows.Where(r => r.Commits > 0).Take(most))
                    b.Append(CultureInfo.InvariantCulture, $"{r.Commits,7}  {r.Files,5}  {Day(r.DocChanged),11}  {Day(r.CodeChanged),12}  {r.Doc} ({r.Kind}): {string.Join(", ", r.TopFiles)}\n");
                var current = rows.Count(r => r.Commits == 0);
                b.Append($"{current} doc{(current == 1 ? "" : "s")} current (no change to their code since).");
                return Task.FromResult(ToolResult.Text(b.ToString()));
            }
            case "generate":
            {
                var changed = Docs.Generate(root);
                return Task.FromResult(ToolResult.Text(changed.Count == 0 ? "docs generate: every generated block was current." : $"docs generate: rewrote {string.Join(", ", changed)}."));
            }
            default:
                throw new ToolException($"Unknown verb '{verb}': check, stale or generate.");
        }
    }

    public static string Day(DateTimeOffset? t) => t?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-";
}
