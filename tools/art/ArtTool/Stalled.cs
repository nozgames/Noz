//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A call that has no answer for long: which one it is, since when and what it waits for, told to whoever asked, with the next
//  answer of another call, and in the log. One that stands still for good is given up with an error, and the program ends: the
//  next call starts another. Judged by a thread of its own (Server), for the one that has the engine may be what stands.
//

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace NoZ.Art;

// A call, from when it was asked.
public sealed class Doing(string name, DateTime asked)
{
    public readonly string Name = name;
    public readonly DateTime Asked = asked;
    public DateTime? Begun;                             // null: those before it are not done
    public Action<string> Tell = _ => { };              // to who asked, before his answer
    public Action<string> GiveUp = _ => { };            // his answer
    public Action Again = () => { };                    // nothing wrong with this one: he asks the next program
    public int Told;                                    // how often he was
    private volatile Wait? _wait;

    private sealed record Wait(string What, DateTime Since, bool Outside, Wait? Before);

    [ThreadStatic] private static Doing? _its;

    // What this thread works at.
    public static Doing? Its { get => _its; set => _its = value; }

    // While this thread waits for something that somebody else has or does. outside: a program that has a limit of its own.
    public static IDisposable? For(string what, bool outside = false)
    {
        if (_its is not { } its) return null;
        var before = its._wait;
        its._wait = new Wait(what, DateTime.UtcNow, outside, before);
        return new Ended(() => its._wait = before);
    }

    private sealed class Ended(Action then) : IDisposable { public void Dispose() => then(); }

    public bool Outside { get { for (var w = _wait; w != null; w = w.Before) if (w.Outside) return true; return false; } }

    public string Words(DateTime now)
    {
        var since = FormattableString.Invariant($"`{Name}` has no answer for {(now - Asked).TotalMinutes:0} min, since {Asked.ToLocalTime():HH:mm:ss}");
        if (Begun == null) return $"{since}: it has not begun, for a call before it is not done";
        return _wait is { } wait ? $"{since}: it waits for {wait.What} since {wait.Since.ToLocalTime():HH:mm:ss}" : $"{since}: it is at work";
    }
}

public sealed class Stalled
{
    // Told after so long and every minute from then on. Given up: where the whole program has done nothing for as long as
    // Still and the call is that old, or in any case after Most. A program it started has its own limit (a game's test
    // ten minutes, a build twenty) and an import takes what it takes: such a call is told of and not given up.
    public static readonly TimeSpan Long = TimeSpan.FromMinutes(1), Every = TimeSpan.FromMinutes(1), Still = TimeSpan.FromMinutes(5), Most = TimeSpan.FromMinutes(30);
    private const double Idle = 0.05;                   // of one core

    private readonly List<Doing> _all = [];
    private readonly Queue<(DateTime At, TimeSpan Used)> _used = new();

    public void Begin(Doing one) { lock (_all) _all.Add(one); }
    public void End(Doing one) { lock (_all) _all.Remove(one); }

    // What the next answer says of the others.
    public string Others(Doing own, DateTime now)
    {
        lock (_all) return string.Concat(_all.Where(d => d != own && d.Begun != null && now - d.Asked >= Long).Select(d => $"\nSTANDS: {d.Words(now)}"));
    }

    // used: the processor time this program has taken until now. True: one was given up, and the program is to end.
    public bool Look(DateTime now, TimeSpan used, Action? ends = null)
    {
        Doing[] all;
        lock (_all) all = [.. _all];
        // The PC slept.
        if (_used.Count > 0 && now - _used.Last().At is var gap && gap > Every)
        {
            foreach (var one in all) one.Begun += gap;
            _used.Clear();
        }
        _used.Enqueue((now, used));
        while (_used.Count > 1 && now - _used.ElementAt(1).At >= Still) _used.Dequeue();
        var (from, had) = _used.Peek();
        var still = now - from >= Still && (used - had).TotalSeconds < Idle * (now - from).TotalSeconds;
        foreach (var one in all)
        {
            if (now - one.Asked < Long + Every * one.Told) continue;
            one.Told++;
            Log.Warning(one.Words(now));
            one.Tell(one.Words(now));
        }
        var lost = all.Where(d => d.Begun is { } begun && !d.Outside && (now - begun >= Most || still && now - begun >= Still)).ToArray();
        if (lost.Length == 0) return false;
        ends?.Invoke();
        foreach (var one in all)
            if (lost.Contains(one))
            {
                Log.Error($"given up: {one.Words(now)}");
                one.GiveUp($"given up: {one.Words(now)}. The program ends and the next call starts another; .noz/art/log.txt has what it did. Ask once more, by itself");
            }
            else one.Again();
        return true;
    }

    public static string NameOf(JsonNode request)
    {
        var said = $"{request["call"]} {request["args"]?.ToJsonString()}";
        return said.Length > 160 ? said[..160] + ".." : said;
    }

    // Looked after by a thread of its own, once a second.
    // lost: before anybody is told, so that nothing new is begun.
    public void Watch(Action end, Action lost) => new Thread(() =>
    {
        using var own = Process.GetCurrentProcess();
        while (true)
        {
            Thread.Sleep(1000);
            own.Refresh();
            if (Look(DateTime.UtcNow, own.TotalProcessorTime, lost)) { end(); return; }
        }
    }) { IsBackground = true, Name = "looks after the calls" }.Start();
}
