//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a headless import (Project.ImportAll) did: its phases' times, each document's load and
//  export time, the exports that failed, the errors logged, and how many documents an export pass
//  would still find stale once it ended (0 when every export wrote what it should). The import's
//  summary line and its `--times` table are read from here (ProjectImport), and the stamp is
//  written only for a run that completed with nothing failed (ImportStamp).
//

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace NoZ.Editor;

public sealed class ImportReport
{
    public readonly List<(string Name, double Ms)> Phases = [];
    public readonly List<(string Kind, string Name, double Ms)> Loads = [];
    public readonly List<(string Kind, string Name, double Ms)> Exports = [];
    public int ExportFailures;
    public int Errors;
    public int StillStale;
    public bool Completed;

    public PhaseScope Phase(string name) => new(this, name);

    public readonly struct PhaseScope(ImportReport report, string name) : IDisposable
    {
        private readonly long _started = Stopwatch.GetTimestamp();
        public void Dispose() => report.Phases.Add((name, Stopwatch.GetElapsedTime(_started).TotalMilliseconds));
    }

    // The phases, the exports by asset type (count, seconds) and the slowest documents (a
    // document's load and export apart).
    public string FormatTimes(int slowest = 10)
    {
        var ci = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.Append("Import times:\n");
        foreach (var (name, ms) in Phases)
            text.Append(string.Format(ci, "  {0,-20} {1,8:0.00} s\n", name, ms / 1000));
        if (Exports.Count > 0)
        {
            text.Append("Exports by type:\n");
            foreach (var group in Exports.GroupBy(e => e.Kind).OrderByDescending(g => g.Sum(e => e.Ms)))
                text.Append(string.Format(ci, "  {0,-20} {1,5} {2,8:0.00} s\n", group.Key, group.Count(), group.Sum(e => e.Ms) / 1000));
        }
        var documents = Loads.Select(l => (What: "load", l.Kind, l.Name, l.Ms))
            .Concat(Exports.Select(e => (What: "export", e.Kind, e.Name, e.Ms)))
            .OrderByDescending(d => d.Ms)
            .Take(slowest)
            .ToList();
        if (documents.Count > 0)
        {
            text.Append(string.Format(ci, "Slowest {0} documents:\n", documents.Count));
            foreach (var (what, kind, name, ms) in documents)
                text.Append(string.Format(ci, "  {0,-6} {1,-40} {2,8:0.00} s\n", what, kind + "/" + name, ms / 1000));
        }
        return text.ToString().TrimEnd('\n');
    }
}
