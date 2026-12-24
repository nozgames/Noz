//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's side of a light bake (docs/BakedLight.md "In the level editor"): the same
//  LevelBake.Run as the `bake` command, on a worker, one at a time, going on when the level's
//  editor closes; and how each level's bake stands, checked on a worker too. A finished bake
//  queues the level's import, so artifacts/assets has it and a running game reloads it.
//

namespace NoZ.Editor.Graphics3D;

public static class LevelBakeJob
{
    private sealed class Known
    {
        public LevelBakeState? State;       // null: not checked yet
        public bool Draft;
        public string Text = "";
        public bool Looking, Again;         // one check runs; asked again meanwhile, one more follows it
    }

    private static readonly Dictionary<string, Known> _known = new(StringComparer.OrdinalIgnoreCase);
    private static CancellationTokenSource? _cancel;
    private static BakeProgress _progress;
    private static readonly Lock _lock = new();

    // The level being baked (its path), null: none.
    public static string? Running { get; private set; }
    public static bool Cancelling => _cancel is { IsCancellationRequested: true };
    public static BakeProgress Progress { get { lock (_lock) return _progress; } }

    public static bool IsChecking(string level) => !_known.TryGetValue(level, out var known) || known.Looking;

    public static LevelBakeState? State(string level) => _known.TryGetValue(level, out var known) ? known.State : null;
    public static bool Draft(string level) => _known.TryGetValue(level, out var known) && known.Draft;
    public static string Text(string level) => _known.TryGetValue(level, out var known) ? known.Text : "";

    // What a check does and how it hands back (the tests' own).
    public static Func<string, EditorConfig, (LevelBakeState State, bool Draft, string Text)> Look { get; set; } = (level, config) => LevelBake.Check(level, config);
    public static Action<Action> Post { get; set; } = EditorApplication.RunOnMainThread;

    // Looks again at how the bake stands to the level's file: an editor opening, its import done.
    // However often that is, a level has one check running and one waiting.
    public static void Check(string level)
    {
        if (!_known.TryGetValue(level, out var known)) _known[level] = known = new Known();
        if (known.Looking) known.Again = true;
        else Run(level, known);
    }

    private static void Run(string level, Known known)
    {
        known.Looking = true;
        var config = EditorApplication.Config;
        Task.Run(() =>
        {
            LevelBakeState? state = null;
            var draft = false;
            string text;
            try
            {
                (var found, draft, text) = Look(level, config);
                state = found;
            }
            catch (Exception e)     // any: the panel says it, and never waits for ever
            {
                text = $"{Path.GetFileNameWithoutExtension(level)}: its lighting file can't be checked: {e.Message}";
            }
            Post(() =>
            {
                known.Looking = false;
                if (known.Again)        // what was read may be old already
                {
                    known.Again = false;
                    Run(level, known);
                }
                else (known.State, known.Draft, known.Text) = (state, draft, text);
            });
        });
    }

    // Bakes the level as its file is. False: one is running.
    public static bool Start(string level, bool draft)
    {
        if (Running != null) return false;
        Running = level;
        var cancel = _cancel = new CancellationTokenSource();
        lock (_lock) _progress = new BakeProgress("starting", 0f);
        var config = EditorApplication.Config;
        var name = Path.GetFileNameWithoutExtension(level);
        // Two cores stay with the editor.
        var settings = (draft ? BakeSettings.Draft : new BakeSettings()) with { MaxThreads = Math.Max(Environment.ProcessorCount - 2, 1) };
        Task.Run(() =>
        {
            var problem = "";
            LevelBakeReport? report = null;
            try
            {
                report = LevelBake.Run(level, config, settings, new Reporter(), cancel.Token);
            }
            catch (OperationCanceledException)
            {
                problem = "cancelled; the bake it had is as it was";
            }
            catch (Exception e)
            {
                problem = $"failed: {e.Message}";
            }
            EditorApplication.RunOnMainThread(() =>
            {
                Running = null;
                _cancel = null;
                cancel.Dispose();
                if (report != null)
                {
                    foreach (var warning in report.Input.Warnings) Log.Warning(warning);
                    Log.Info($"{name}: light bake{(draft ? " (draft)" : "")} {report}");
                }
                else Log.Warning($"{name}: light bake {problem}");
                Check(level);
                if (report == null) return;
                foreach (var document in Project.Documents)
                    if (document is LevelDocument && string.Equals(document.Path, level, StringComparison.OrdinalIgnoreCase))
                    {
                        Project.QueueExport(document, force: true);
                        break;
                    }
            });
        });
        return true;
    }

    public static void Cancel() => _cancel?.Cancel();

    private sealed class Reporter : IProgress<BakeProgress>
    {
        public void Report(BakeProgress value)
        {
            lock (_lock) _progress = value;
        }
    }
}
