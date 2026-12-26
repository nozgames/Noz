//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The command-line import (`import --project <p> [--clean] [--force] [--times]`): the stamp
//  first (ImportStamp: when it holds, one line and nothing else), else the whole import
//  (Project.ImportAll) and a summary line; --times prints the phases, the exports by type and
//  the slowest documents. --clean empties the output folder first; --clean and --force delete
//  the stamp and import in full. The stamp is deleted before an import starts and written at its
//  end only when it completed with no failed export and no error, no document is still stale,
//  and nothing it reads (code, editor.cfg, sources) changed while it ran.
//  One import at a time writes a project's assets (ImportLock): a second one waits for the first and
//  then does what is left. An import with nothing to do takes no lock.
//

using System.Diagnostics;
using System.Globalization;

namespace NoZ.Editor;

public sealed class ImportOptions
{
    public bool Clean { get; init; }
    public bool Force { get; init; }
    public bool Times { get; init; }
}

public static class ProjectImport
{
    public enum Outcome { UpToDate, Imported, ImportedWithFailures }

    public static Outcome Run(string projectPath, EditorConfig config, Action? registerDocumentTypes, ImportOptions options)
        => Run(projectPath, config, registerDocumentTypes, options, out _);

    public static Outcome Run(string projectPath, EditorConfig config, Action? registerDocumentTypes, ImportOptions options, out ImportReport? report)
    {
        report = null;
        var started = Stopwatch.GetTimestamp();
        var outputPath = Path.GetFullPath(Path.Combine(projectPath, config.OutputPath));
        var stampPath = ImportStamp.PathFor(outputPath);
        var ci = CultureInfo.InvariantCulture;

        var before = ImportStamp.Take(projectPath, config);
        if (!options.Clean && !options.Force && !ImportLock.IsUnfinished(outputPath) && ImportStamp.Holds(stampPath, before))
            return UpToDate();

        using var held = ImportLock.Wait(outputPath, out var waited);
        // Somebody imported meanwhile, or one that was cut off had finished all but its last word.
        if (waited || ImportLock.IsUnfinished(outputPath))
        {
            before = ImportStamp.Take(projectPath, config);
            if (!options.Clean && !options.Force && ImportStamp.Holds(stampPath, before))
            {
                held.Finish();
                return UpToDate();
            }
        }

        // An import that throws has said so and ended: the assets that were there still are. Without any
        // before it, they are not finished.
        var first = options.Clean || ImportLock.IsUnfinished(outputPath) || !Directory.Exists(outputPath);
        held.Begin();
        Project.ImportLock = held;
        try { return ImportHeld(out report); }
        finally
        {
            Project.ImportLock = null;
            if (!first || report is { Completed: true }) held.Finish();
        }

        Outcome UpToDate()
        {
            Log.Info(string.Format(ci, "Up to date ({0:0.00} s, {1} files checked)", Seconds(started), before.Files));
            return Outcome.UpToDate;
        }

        Outcome ImportHeld(out ImportReport? report)
        {
            Log.Info("project.path = " + projectPath);
            Log.Info("output.path = " + outputPath);
            ImportStamp.Delete(stampPath);
            if (options.Clean && Directory.Exists(outputPath))
            {
                Log.Info("cleaning...");
                var folder = new DirectoryInfo(outputPath);
                foreach (var file in folder.GetFiles())
                    file.Delete();
                foreach (var directory in folder.GetDirectories())
                    directory.Delete(true);
            }

            report = new ImportReport();
            report.Phases.Add(("stamp check", Stopwatch.GetElapsedTime(started).TotalMilliseconds));
            Project.ImportAll(projectPath, config, registerDocumentTypes, report);

            var stampStarted = Stopwatch.GetTimestamp();
            var after = ImportStamp.Take(projectPath, config);
            var clean = report.Completed && report.ExportFailures == 0 && report.Errors == 0 && report.StillStale == 0;
            var why = !clean
                ? (report.ExportFailures > 0 ? $"{report.ExportFailures} export(s) failed"
                  : report.Errors > 0 ? $"{report.Errors} error(s) logged"
                  : $"{report.StillStale} asset(s) still stale")
                : after.Inputs != before.Inputs ? "a source changed while it ran" : null;
            if (why == null) ImportStamp.Write(stampPath, after);
            report.Phases.Add(("stamp", Stopwatch.GetElapsedTime(stampStarted).TotalMilliseconds));

            if (options.Times)
                Log.Info(report.FormatTimes());
            Log.Info(string.Format(ci, "Imported: {0} asset(s) exported in {1:0.0} s{2}", report.Exports.Count, Seconds(started),
                why == null ? "" : $" (no stamp: {why})"));
            return report.ExportFailures > 0 ? Outcome.ImportedWithFailures : Outcome.Imported;
        }
    }

    private static double Seconds(long started) => Stopwatch.GetElapsedTime(started).TotalSeconds;
}
