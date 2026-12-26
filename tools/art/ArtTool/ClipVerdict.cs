//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check zebra:run, zebra:*: what is broken in a clip (Find, ClipThrough), what is unlike the clips of its kind
//  the user accepted, and what nobody knows.
//
//  Its kind is the line of art.cfg [approved] it is in, else the one with a clip called alike (walk, walk_hurt),
//  else beside=. It is held against its own accepted version first (`zebra:run@1a2b3c4`), then against that
//  mesh's others, then against everybody's. What was broken already when it was accepted, or is so in half of
//  the approved ones, is no fault, and is told. A clip that could not be looked at is never passed over. What makes
//  it look lifeless (ClipFaults.Dull.cs) is advice: it changes neither the verdict nor the exit code.
//

using System.Text;

namespace NoZ.Art;

public static partial class ClipFaults
{
    private const int Told = 6, ToldOfMany = 3, Beside = 24, Scanned = 16;

    // `zebra:run`, `zebra:drafts/run.anim`, `D:/try/zebra.mesh:run`; null: no clip is meant.
    public static (string Mesh, string Clip)? Parse(string name)
    {
        if (Filmed.Means(name)) return null;
        // One letter and a colon is a drive; `*:run` is every mesh's.
        var colon = name.IndexOf(':', name.StartsWith('*') ? 1 : Math.Min(2, name.Length));
        return colon > 0 && colon + 1 < name.Length ? (name[..colon], name[(colon + 1)..]) : null;
    }

    public static Answer Run(Studio studio, string[] names, Args args)
    {
        foreach (var alone in new[] { "with", "without", "poses", "clip", "camera" })
            if (args.Has(alone)) throw new ArtException($"{alone}= is for a mesh; a clip is checked by itself as `zebra:run`");
        var clips = new List<(string Mesh, string Clip)>();
        var left = new StringBuilder();
        foreach (var name in names)
        {
            // `zebra:run,walk`: another one of the same mesh.
            var (mesh, clip) = Parse(name) ?? (clips.Count > 0 && studio.Game.Source(name, ".mesh") == null ? (clips[^1].Mesh, name) : ((string, string)?)null) ?? throw new ArtException($"`{name}` is no clip as `zebra:run`; meshes and clips are checked in calls of their own");
            clips.AddRange(clip.Contains('*') ? Clips.Fitting(studio, studio.Model(mesh, args.From, args), clip, args, left).Select(c => (mesh, c)) : [(mesh, clip)]);
        }
        clips = [.. clips.Distinct()];
        var several = clips.Count > 1;
        // Many clips take long: said, not passed over.
        var through = args.Has("through") ? args.Flag("through") : clips.Count <= Scanned;

        var (text, good, dull, strained, crossed, missed) = (new StringBuilder(), new List<(string Name, string Why)>(), new List<string>(), new List<string>(), new List<string>(), 0);
        var broken = false;
        var models = new Dictionary<string, Model>();
        var pictured = new List<(string Mesh, string Clip, Verdict Verdict)>();
        foreach (var group in clips.GroupBy(c => c.Mesh))
        {
            // What can't be looked at takes no other along.
            void Missed(string clip, Exception e) { text.Append($"{group.Key}:{clip}: {Unforeseen.Tell($"check {group.Key}:{clip}", e)}\n"); missed++; }
            Model model;
            try { models[group.Key] = model = studio.Model(group.Key, args.From, args); }
            catch (Exception e) when (several) { foreach (var (_, clip) in group) Missed(clip, e); continue; }
            var motions = new List<(string Clip, Motion Motion)>();
            if (several) model.Bake(group.Select(c => c.Clip));
            foreach (var (_, clip) in group)
                try { motions.Add((clip, Motion.Of(studio, model, clip, args))); }
                catch (Exception e) when (several) { Missed(clip, e); }
            var (scan, unseen) = Scan(studio, model, [.. motions.Select(m => m.Motion)], args, through);
            var verdicts = Together.Of(motions.Count, i =>
            {
                try { return (Its: new Verdict(studio, motions[i].Motion, args, scan?[motions[i].Motion], unseen), Failed: (Exception?)null); }
                catch (Exception e) when (several) { return (null!, e); }
            });
            // What the grip does to several clips is told once, and is none of theirs.
            var grips = new List<Grip>();
            foreach (var (m, (its, _)) in motions.Zip(verdicts))
                if (its?.Arm == true) grips.AddRange(its.Leave(m.Clip, Grips.Of(studio, m.Motion, [.. motions.Select(o => o.Motion)])));
            foreach (var grip in grips.DistinctBy(g => (g.Side, g.Thing)))
            {
                text.Append($"{group.Key}: {grip.Says}{(grip.Step.Length > 0 ? $" (`clip {group.Key}:* do=\"{grip.Step}\"`)" : "")}\n");
                broken = true;
            }
            for (var i = 0; i < motions.Count; i++)
            {
                var ((clip, motion), (verdict, failed)) = (motions[i], verdicts[i]);
                if (failed != null) { Missed(clip, failed); continue; }
                var name = $"{group.Key}:{clip}";
                if (several && verdict.Dull is { Count: > 0 } its) dull.Add($"{name} ({string.Join(", ", its.Select(d => d.Kind))})");
                if (several && verdict.Strained > 0) strained.Add($"{name} ({verdict.Strained})");
                if (several && verdict.Crossed) crossed.Add(name);
                if (verdict.Good && several) { good.Add((name, verdict.Why)); continue; }
                var (skins, skin) = several ? (0, "") : Skins(studio, motion, args);
                text.Append(verdict.Text(name, several ? ToldOfMany : args.Flag("all") ? 100 : Told, several, skins));
                pictured.Add((group.Key, clip, verdict));
                broken |= verdict.Broken;
                text.Append(skin);
                if (!several && !args.Has("since") && !motion.Taken) text.Append(Scored(studio, motion));
            }
            if (several)
                foreach (var own in motions.Zip(verdicts).Where(v => v.Second.Its?.Own.Length > 0).GroupBy(v => v.Second.Its.Own))
                    text.Append($"limits of its own of {group.Key} (art.cfg [motion] limits), in {Look.Few([.. own.Select(v => v.First.Clip)], 6)}: {own.Key}\n");
            if (several && motions.Count > 0) text.Append($"not looked at of {group.Key}: where the skin breaks for other reasons than a limb wrung thin (one clip alone, or `rig {group.Key} all=true`)\n");
            if (unseen.Length > 0 && motions.Count > 0) text.Append($"not known{(several ? $" of {group.Key}" : "")}: whether a limb goes through another, {unseen}\n");
        }
        foreach (var alike in good.GroupBy(g => g.Why)) text.Append($"nothing broken, {alike.Key}: {Look.Few([.. alike.Select(g => g.Name)], 60)}\n");
        if (strained.Count > 0) text.Append($"joints further than is usual, as advice (one alone says which): {Look.Few([.. strained], 60)}\n");
        if (crossed.Count > 0) text.Append($"a hand through what the other one holds, as advice (one alone says when): {Look.Few([.. crossed], 60)}\n");
        if (dull.Count > 0) text.Append($"dull, as advice (one alone says where, how much and what mends it): {Look.Few([.. dull], 60)}\n");
        Plays.Once(text, left);
        text.Append(Unread(studio.Game, clips.Where(c => models.ContainsKey(c.Mesh)).Select(c => $"{models[c.Mesh].Name}:{c.Clip}")));
        var answer = new Answer { Text = text.ToString().TrimEnd(), Failed = missed == clips.Count, Code = missed > 0 ? 2 : broken ? 1 : 0 };
        if (args.Flag("picture") && pictured.Count > 0)
        {
            var (mesh, clip, verdict) = pictured.Find(p => p.Verdict.Broken) is { Mesh: not null } worst ? worst : pictured[0];
            var ask = new System.Text.Json.Nodes.JsonObject { ["mesh"] = mesh };
            if (verdict.Shots(clip) is { Length: > 0 } shots) ask["shots"] = shots;
            else (ask["clip"], ask["neighbour"]) = (clip, verdict.Neighbour ?? "");
            var sheet = Calls.Run(studio, "look", ask, args.From);
            answer.Pictures.AddRange(sheet.Pictures);
            if (sheet.Failed) answer.Text += $"\nno picture: {sheet.Text}";
        }
        return answer;
    }

    // The verdict on one clip as `check` prints it, for a call that made or changed it.
    public static string Tell(Studio studio, Motion motion, Args args, string name, int told = Told)
    {
        var (scan, unseen) = Scan(studio, motion.Model, [motion], args, true);
        var (skins, skin) = Skins(studio, motion, args);
        return (new Verdict(studio, motion, args, scan?[motion], unseen).Text(name, told, false, skins) + skin + (unseen.Length > 0 ? $"not known: whether a limb goes through another, {unseen}\n" : "")).TrimEnd();
    }

    // Beside the recording it is nearest to; "" where there is none, or he is no person.
    private static string Scored(Studio studio, Motion motion) => IsPerson(motion) && ClipScore.Nearest(studio, motion, out _) is { } recorded ? $"{ClipScore.Of(studio.Game, motion, recorded).Says} (to tell two versions of it apart, no verdict)\n" : "";

    // What `rig` finds in this clip: it excuses what the approved characters have as well, so it is told here too.
    private static (int Places, string Says) Skins(Studio studio, Motion motion, Args args)
    {
        var places = Rig.In(studio, motion.Model, motion.Take, args);
        return (places.Length, places.Length == 0 ? "" : $"to look at, the clip's or the rig's: {string.Join("; ", places.Take(3))}{(places.Length > 3 ? $"; and {places.Length - 3} more (`rig {motion.Model.Name} clip={motion.Take.Reference.Name} all=true`)" : "")}\n");
    }

    private static (Dictionary<Motion, List<ClipFault>>? Found, string Unseen) Scan(Studio studio, Model model, Motion[] motions, Args args, bool through)
    {
        if (!through) return (null, motions.Length > Scanned ? "that takes long for so many clips (through=true)" : "nobody looked (through=true)");
        if (motions.Length == 0) return (null, "");
        // The scan reads files.
        var other = args.Has(Studio.Parent.Name) || studio.Drafts.Of(model.File).Unsaved != null;
        try { return (ClipThrough.Of(model, motions, Cameras.For(model, Cameras.Of(studio.Game, args))), other ? "of this mesh as it is not saved: its file was looked at" : ""); }
        catch (ArtException e) { return (null, e.Message); }
        catch (Exception e) when (Unforeseen.Is(e)) { return (null, Unforeseen.Tell("a limb through another", e)); }
    }

    private sealed class Verdict
    {
        private readonly Motion _motion;
        private List<ClipFault> _found;
        private readonly List<ClipFault> _known = [];
        private readonly List<string> _unlike = [], _unknown = [];
        private readonly string[] _names = [];               // whom it was held against
        private readonly bool _approved, _since;
        private string _knownFrom = "";
        public readonly string? Neighbour;
        private bool FeetSeen { get; }
        public readonly List<Dull> Dull = [];
        private readonly List<Dull> _theirs = [], _meant = [];   // ... which approved ones do as well; which art.cfg says is meant
        private readonly Joints _joints;                    // ... past what is usual, no fault; its own limits
        public int Strained => _joints.Strained.Count;
        public string Own => _joints.Own;
        private readonly List<ClipFault> _crossed;          // the other hand through what one holds, for a moment; a hand deep in a leg
        public bool Crossed => _crossed.Count > 0;
        private readonly string _lively = "";               // the measures of dullness that told nothing
        public string Why => Held + (FeetSeen ? "" : "; the feet not judged") + (_known.Count > 0 ? $"; held back, known as it is: {Steps.Of(_known.Count, "faults")} (`check` one alone names them)" : "");
        private string Held => _since ? "that wasn't before" : _approved ? "and approved" : _names.Length > 0 ? "and like the approved ones of its kind" : "but not known whether it is like the approved ones: none of its kind to hold it against";
        private bool _gripped;                              // an arm of it is off by the grip alone
        public bool Arm => _found.Exists(f => f.Kind == "people.arm");
        public IEnumerable<Grip> Leave(string clip, Grip[] grips)
        {
            Grip[] its = [.. grips.Where(g => _found.RemoveAll(f => g.Has(clip, f)) > 0)];
            _gripped |= its.Length > 0;
            return its;
        }

        public bool Broken => _found.Count > 0;
        public bool Good => _found.Count == 0 && _unlike.Count == 0;

        public Verdict(Studio studio, Motion motion, Args args, List<ClipFault>? through, string unseen)
        {
            _motion = motion;
            _joints = Bones(studio.Game, motion);
            FeetSeen = motion.Feet.Length > 0 && !FeetAreTheGames(studio.Game, motion);
            _crossed = [.. (through ?? []).Where(f => f.Advice)];
            _found = [.. Find(studio.Game, motion).Concat((through ?? []).Where(f => !f.Advice)).OrderByDescending(f => f.Weight)];
            if (args.Text("since") is { Length: > 0 } since)
            {
                _since = true;
                // Another mesh plays the same clip: what this one does in it that the other doesn't.
                var other = Art.Since.IsMesh(studio, since);
                var was = other ? Motion.Of(studio, Art.Since.Of(studio, motion.Model, since, args.From), motion.Take.Reference.Name, args) : Motion.Of(studio, motion.Model, $"{motion.Take.Reference.Name}@{since}", args);
                Know([was], 1, through != null, $"{(other ? "on" : "at")} {since}");
                Dull = [.. (Dulls(studio.Game, motion) ?? []).Where(d => d.Told && !d.As(Dulls(studio.Game, was) ?? []))];
                return;
            }
            var name = AssetOf(motion);
            // A take goes from one motion into another: like none of them, unless one says which.
            var (kind, entries) = motion.Taken && !args.Has("beside") ? (null, []) : KindOf(studio.Game, name, args.List("beside"));
            var own = entries.FirstOrDefault(e => Approved.Fits(e, name));
            var revision = own == null ? "" : Approved.Split(own).Revision;
            _approved = own != null && revision.Length == 0;
            var (near, failed) = revision.Length > 0 ? ([(own!, true)], []) : Named(studio, entries, name, args);
            // Those of its own mesh or skeleton say more than another build's.
            if (near.Exists(n => n.Same)) near.RemoveAll(n => !n.Same);
            var them = new List<Motion>();
            foreach (var (clip, _) in near.Take(Beside))
                try { them.Add(Of(studio, clip, args)); }
                catch (ArtException e) { failed.Add($"{clip}: {e.Message}"); }
            _names = [.. them.Select(t => t.Name)];
            foreach (var why in failed) _unknown.Add($"NOT HELD AGAINST {why}");
            if (them.Count > 0) Know(them, (them.Count + 1) / 2, through != null, revision.Length > 0 ? $"when it was accepted ({revision})" : $"in {Look.Few(_names, 4)}{(them.Count > 1 ? " (half of them or more)" : "")}");
            if (_approved)
            {
                // The user's word stands above ours.
                _known.AddRange(_found);
                _found.Clear();
                _knownFrom = "though it is approved";
                _unknown.Add("whether it is still as it was accepted: art.cfg names no commit (`zebra:run@1a2b3c4`)");
            }
            else if (them.Count > 0 && Unlike(motion, them) is { } unlike) _unlike = unlike;
            else if (them.Count > 0)
            {
                _names = [];
                _unknown.Add($"whether it is like {Look.Few([.. them.Select(t => t.Name)], 6)}: there is no number both have");
            }
            else if (failed.Count == 0) _unknown.Add(motion.Taken ? "whether he holds himself as in the approved clips: a take goes through several (beside=zebra:run)" : $"whether it is like the approved ones, {(kind != null ? $"of `{kind}` there is no other" : "no clip of its kind is among them")} (beside=lion:run, or a line in art.cfg [approved])");
            Neighbour = _names.FirstOrDefault();
            var rings = Rings.Of(motion.Model);
            if (rings.All.Count == 0) _unknown.Add("whether a limb is wrung thin: he is made of loose pieces, with no skin round a joint");
            else if (rings.Unseen is { Length: > 0 } bare) _unknown.Add($"whether it is wrung thin at {string.Join(", ", bare)}: no ring of skin there");
            if (motion.Stance == null) _unknown.Add("how he holds himself: its bones are no person's");
            if (_joints.NoPeople.Length > 0) _unknown.Add($"whether it moves as people do: {_joints.NoPeople}");
            if (_joints.Why.Length > 0) _unknown.Add($"whether a joint is folded further than a body's can be: {_joints.Why}");
            else if (_joints.Unknown.Length > 0) _unknown.Add($"how far {Look.Few(_joints.Unknown, 6)} may be bent: no limits are known (art.cfg [skeleton {motion.Model.Name}*] limits)");
            if (Dulls(studio.Game, motion, out var sky) is not { } dulls) _unknown.Add("whether he moves lifelessly: its bones are no person's");
            else
            {
                // The approved ones may be meant so, or be as dull: said, not silent.
                if (!IsPerson(motion)) _unknown.Add("whether he moves lifelessly: its bones are no person's; whether he weighs anything is measured");
                var theirs = them.SelectMany(t => Dulls(studio.Game, t) ?? []).ToArray();
                var meant = Meant(studio.Game, motion);
                _meant = [.. dulls.Where(d => d.Told && meant.Contains(d.Kind))];
                _theirs = [.. dulls.Where(d => d.Told && !_approved && d.As(theirs)).Except(_meant)];
                Dull = [.. dulls.Where(d => d.Told).Except(_theirs).Except(_meant)];
                _lively = string.Join(", ", dulls.Where(d => !d.Told).Select(d => $"{d.Kind} {d.Figure}"));
            }
            if (sky is var (up, down)) _unknown.Add($"whether he falls as a body does: from frame {motion.Course.Call(up)} to {motion.Course.Call(down)} he is in the air and the clip leaves going up and down to the game; a take of it shows it");
            if (motion.Taken) _unknown.Add(motion.Uneven ? "whether a foot sinks or hangs over the ground: it isn't level where he goes" : "how high the ground is under him: it is taken to be level, and as high as his feet stand still");
            if (Unstood(motion) is var (off, on)) _unknown.Add($"whether his feet slide from frame {motion.Course.Call(off)} to {motion.Course.Call(on)}: he goes, and none is on the ground long enough to measure");
            if (FeetAreTheGames(studio.Game, motion)) _unknown.Add("whether the feet slide or sink: the game puts them on the ground itself (art.cfg [motion] feet); a take of the game shows it");
            else if (motion.Feet.Length == 0) _unknown.Add("whether the feet slide: it has none that are called so");
            else if (motion.Guessed) _unknown.Add(FormattableString.Invariant($"whether the game moves him as fast as his feet go, {motion.Belt.Length():0.0#} m/s: the clip has no root_speed"));

            // What at least so many of them have as well.
            void Know(IReadOnlyList<Motion> others, int least, bool seen, string from)
            {
                if (_found.Count == 0) return;
                var theirs = others.Select(o => Find(studio.Game, o)).ToArray();
                if (seen && _found.Exists(f => f.Kind == "through"))
                    foreach (var mesh in others.Select((o, i) => (Motion: o, Index: i)).GroupBy(o => o.Motion.Model))
                        try { foreach (var (o, its) in ClipThrough.Of(mesh.Key, [.. mesh.Select(m => m.Motion)])) theirs[mesh.First(m => m.Motion == o).Index].AddRange(its.Where(f => !f.Advice)); }
                        catch (ArtException e) { _unknown.Add($"whether a limb goes through another {from}: {e.Message}"); }
                var does = _found.Where(f => theirs.Count(t => t.Exists(o => Same(f, others.Count > 1 ? o with { Joint = f.Joint } : o))) >= least).ToList();
                if (does.Count == 0) return;
                _known.AddRange(does);
                _knownFrom = $"it is so {from}";
                _found = [.. _found.Except(does)];
            }
        }

        // skins: how many places of the skin the call names below.
        public string Text(string name, int told, bool several, int skins = 0)
        {
            // The first line is the verdict on all below it: "nothing broken" stands before nothing that one sees.
            string[] first = [.. new[]
            {
                !several && _gripped ? "what it holds lies wrong in the fist" : "",
                _unlike.Count > 0 ? $"unlike its kind in {Steps.Of(_unlike.Count, "things")}" : "", !several && skins > 0 ? $"its skin to look at in {Steps.Of(skins, "places")}" : "", !several && _crossed.Count > 0 ? _crossed.Exists(f => f.Kind != "deep") ? "a hand through what the other holds" : "a hand deep in him" : "",
                !several && Dull.Count > 0 ? $"dull in {Steps.Of(Dull.Count, "things")}" : "", !several && !_since && _joints.Strained.Count > 0 ? $"strained in {Steps.Of(_joints.Strained.Count, "places")}" : "",
            }.Where(s => s.Length > 0)];
            var text = new StringBuilder($"{name}: {(_found.Count == 0 ? first.Length > 0 ? string.Join(", ", first) + "; no fault besides" : "nothing broken" : _found.Count == 1 ? "broken in 1 place" : $"broken in {_found.Count} places")}");
            if (_since) text.Append(_known.Count > 0 ? $" that wasn't before ({_known.Count} there already)" : " that wasn't before");
            else if (_approved) text.Append(", and approved");
            if (_motion.Note.Length > 0) text.Append($" ({_motion.Note})");
            text.Append('\n');
            foreach (var (fault, i) in _found.Take(told).Select((f, i) => (f, i))) text.Append($"{i + 1}. {fault.What}, {When(fault)}\n");
            if (_found.Count > told) text.Append($"and {_found.Count - told} more: check {name} all=true\n");
            if (_unlike.Count > 0) text.Append($"unlike {Look.Few(_names, 6)}: {string.Join("; ", _unlike.Take(several ? 3 : 8))}{(_unlike.Count > (several ? 3 : 8) ? $"; and {_unlike.Count - (several ? 3 : 8)} more" : "")}\n");
            else if (_names.Length > 0 && !_approved) text.Append($"like {Look.Few(_names, 6)}\n");
            if (!_since && _known.Count > 0 && !several) text.Append($"no fault here, {_knownFrom}: {string.Join("; ", _known.Take(6).Select(k => $"{k.What}, {When(k)}"))}{(_known.Count > 6 ? $" and {_known.Count - 6} more" : "")}\n");
            if (!_since && _known.Count > 0 && several) text.Append($"held back, {_knownFrom}: {Steps.Of(_known.Count, "faults")} (check {name})\n");
            if (!several && !_since && _joints.Strained.Count > 0) text.Append($"strained, as advice, no joint of these is broken: {string.Join("; ", _joints.Strained.Take(told).Select(f => $"{f.What}, {When(f)}"))}{(_joints.Strained.Count > told ? $"; and {_joints.Strained.Count - told} more" : "")}\n");
            if (!several && _crossed.Count > 0) text.Append($"as advice: {string.Join("; ", _crossed.Select(f => $"{f.What}, {When(f)}"))} (look from close; a moment beside it on the way mends it, `guide poses`)\n");
            if (!several && _joints.Own.Length > 0) text.Append($"limits of its own (art.cfg [motion] limits): {_joints.Own}\n");
            if (!several && Dull.Count > 0)
            {
                text.Append($"dull, as advice, nothing of it is broken{(_approved ? " and it is approved as it is" : "")}:\n");
                foreach (var d in Dull)
                    text.Append($"- {(d.From == d.To ? $"frame {_motion.Course.Call(d.From)}" : $"frames {_motion.Course.Call(d.From)} to {_motion.Course.Call(d.To)}")}: {d.What}; {d.People}{(d.Mend is { Length: > 0 } mend ? $"; mended by `{mend}`" : "")}\n");
                if (_motion.Taken) text.Append("  a turn or a move that the game's code adds is mended there, no step of `clip` reaches it\n");
            }
            if (!several && _theirs.Count > 0) text.Append($"dull as approved ones of its kind are: {string.Join("; ", _theirs.Select(d => $"{d.What}, {d.People}"))}\n");
            if (!several && _meant.Count > 0) text.Append($"meant so (art.cfg [motion] dull): {string.Join("; ", _meant.Select(d => d.What))}\n");
            if (!several && !_motion.Taken) text.Append($"{new ClipSpot(_motion).Says}\n");
            if (!several && _lively.Length > 0) text.Append($"not dull by: {_lively}\n");
            if (!several) foreach (var what in _unknown) text.Append(what.StartsWith("NOT", StringComparison.Ordinal) ? $"{what}\n" : $"not known: {what}\n");
            return text.ToString();
        }

        // The worst of what is broken as one sees it: when it is, from ahead, from its own side and from behind.
        public string Shots(string clip)
        {
            var shots = new List<string>();
            foreach (var fault in _found.Where(f => f.Kind != "number").Take(3))
            {
                var side = fault.What.Contains("left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
                if (fault.Beside.Length > 0 && !fault.Beside.Contains(' '))
                {
                    var at = FormattableString.Invariant($"{clip}:{(fault.Most ?? fault.From) * _motion.Course.Rate:0.#}");
                    foreach (var view in new[] { side, "front" }) foreach (var pose in new[] { at, fault.Beside }) shots.Add($"{pose} {view}");
                    continue;
                }
                // What comes in time is seen before and after.
                var times = fault.Kind is "slide" or "pop" or "jerk" ? new[] { fault.From, fault.To } : fault.Kind == "seam" ? [0f, fault.To] : [fault.Most ?? (fault.From + fault.To) * 0.5f];
                foreach (var view in times.Length > 1 ? [side] : new[] { "front", side, "back" })
                    foreach (var time in times)
                        shots.Add(FormattableString.Invariant($"{clip}:{time * _motion.Course.Rate:0.#} {view}"));
            }
            return clip.Contains(' ') || clip.Contains(';') ? "" : string.Join("; ", shots.Distinct());
        }

        private string When(ClipFault fault) => ClipFaults.When(_motion, fault);
    }

    // ---- which are its kind ----

    // `zebra:run` for the mesh's own as its file is; of a draft or another version, which nobody approved, its file's name.
    private static string AssetOf(Motion motion)
    {
        var (model, clip) = (motion.Model, motion.Take.Reference);
        if (Filmed.Means(clip.Name)) return $"{model.Name}:{clip.Name}";
        return model.Listed(clip.Name) is { } listed && model.Read(listed) is var own && own.Path == clip.Path && own.Base?.Path == clip.Base?.Path
            ? $"{model.Name}:{clip.Name}" : $"{model.Name}:{Path.GetFileName(clip.Path)}";
    }

    // By name: a word of it the approved one has too. The kind it stands in itself comes first.
    private static (string? Kind, string[] Entries) KindOf(Game game, string name, string[] beside)
    {
        var kinds = Approved.Kinds(game).Select(k => (k.Key, Clips: k.Value.Where(n => n.Contains(':')).ToArray())).Where(k => k.Clips.Length > 0).ToArray();
        if (beside.Length > 0)
            return ("beside=", [.. beside.SelectMany(b => kinds.FirstOrDefault(k => k.Key.Equals(b, StringComparison.OrdinalIgnoreCase)) is { Key: not null } kind ? kind.Clips
                : b.Contains(':') ? [b] : throw new ArtException($"beside: `{b}` is no clip as `lion:run` and no kind of clips in art.cfg [approved]"))]);
        if (kinds.FirstOrDefault(k => k.Clips.Any(c => Approved.Fits(c, name))) is { Key: not null } own) return (own.Key, own.Clips);
        // Not what says only which way, or whose it is: a wait of one character is no rest of the same.
        var whose = game.Meshes().Select(m => Path.GetFileNameWithoutExtension(m).ToLowerInvariant()).ToHashSet();
        string[] ways = ["back", "backward", "forward", "front", "left", "right", "side", "small", "high", "low", "down", "air", "start", "end", "loop", "anim", "fbx", "glb"];
        HashSet<string> Words(string clip) => [.. Approved.Split(clip).Clip[(clip.IndexOf(':') + 1)..].Split('_', '*', '.', ' ', '/', '\\').Select(w => w.ToLowerInvariant()).Where(w => w.Length > 2 && !ways.Contains(w) && !whose.Contains(w))];
        var its = Words(name);
        var alike = kinds.Select(k => (k.Key, k.Clips, Most: Math.Max(k.Clips.Max(c => Words(c).Count(its.Contains)), its.Any(w => k.Key.StartsWith(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 0))).Where(k => k.Most > 0).OrderByDescending(k => k.Most).FirstOrDefault();
        return alike.Key == null ? (null, []) : (alike.Key, alike.Clips);
    }

    // The clips an entry means, without the one that is asked about. Same: on this mesh's bones.
    private static (List<(string Clip, bool Same)> Near, List<string> Failed) Named(Studio studio, string[] entries, string name, Args args)
    {
        var (near, failed) = (new List<(string, bool)>(), new List<string>());
        var its = name[..name.IndexOf(':')];
        foreach (var entry in entries)
        {
            var (clip, revision) = Approved.Split(entry);
            var (mesh, which) = Parse(clip) ?? throw new ArtException($"`{entry}` is no clip as `lion:run`");
            try
            {
                foreach (var c in which.Contains('*') ? studio.Model(mesh, args.From).Clips.Where(c => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(which, c)) : [which])
                    if (!$"{mesh}:{c}".Equals(name, StringComparison.OrdinalIgnoreCase)) near.Add(($"{mesh}:{c}{revision}", mesh.Equals(its, StringComparison.OrdinalIgnoreCase)));
            }
            catch (ArtException e) { failed.Add($"{entry}: {e.Message}"); }
        }
        return (near, failed);
    }

    private static Motion Of(Studio studio, string entry, Args args)
    {
        var (clip, revision) = Approved.Split(entry);
        var (mesh, which) = Parse(clip)!.Value;
        return Motion.Of(studio, studio.Model(mesh, args.From), which + revision, args, entry);
    }
}
