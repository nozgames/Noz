//
//  The first-person arms' tools (README "First-person arms"): arms check,
//  arms style, arms shot, arms strip, arms key.
//

using System.Text.Json.Nodes;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static int ArmsCommand(string[] args) => args.Length == 0
        ? throw new ArgumentException("arms check|style|shot|strip|key|grip <arms.mesh> ...")
        : args[0] switch
        {
            "check" => ArmsCheckCommand(args[1..]),
            "style" => ArmsStyleCommand(args[1..]),
            "shot" => ArmsShotCommand(args[1..]),
            "strip" => ArmsStripCommand(args[1..]),
            "key" => ArmsKeyCommand(args[1..]),
            "grip" => ArmsGripCommand(args[1..]),
            _ => throw new ArgumentException($"no arms {args[0]}: check, style, shot, strip, key, grip"),
        };

    // The guns looked at when none are named: art.cfg's [arms] guns, else every gun the arms have clips for.
    private static string[] ArmsGuns(string arms)
    {
        var guns = Project.Current.Words("arms", "guns");
        if (guns.Length == 0) guns = [.. ArmsScene.Guns(arms)];
        return guns.Length > 0 ? guns : throw new ArgumentException($"{arms}: no clip named <gun>_<clip> with a ../weapon/<gun>/<gun>.mesh; name them with --guns");
    }

    private static int ArmsStyleCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "arms style <arms.mesh> [--body <the player's body .mesh>] [--against a.mesh,b.mesh] [--guns a,b] [--all 1] [--json file]   (do the arms match the game's characters: facets, build, tones, folds at wrist and fingers through the clips, the hands' seat on each gun; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var guns = Take(opts, "guns")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? ArmsGuns(positional[0]);
        // Of the project, not beside the mesh: a draft lies elsewhere.
        var project = Project.Current;
        var body = Take(opts, "body") ?? project.At(project.Need("arms", "body", "arms style without --body"));
        var against = Take(opts, "against")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [.. project.Need("arms", "against", "arms style without --against").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(project.At)];
        var all = Take(opts, "all") != null;
        var json = Take(opts, "json");
        NoMore(opts);
        foreach (var file in against.Prepend(body)) if (!File.Exists(file)) throw new ArgumentException($"no {file}: name --body and --against, or in {Project.FileName} [arms] body and against");
        var rows = ArmsStyle.Run(positional[0], body, against, guns, Log.Info);
        Log.Info(ArmsStyle.Table(rows, all));
        var fails = rows.Count(r => r.Level == "fail");
        if (json != null) File.WriteAllText(json, new JsonObject { ["mesh"] = positional[0], ["fail"] = fails, ["warn"] = rows.Count(r => r.Level == "warn"), ["rows"] = ArmsStyle.Json(rows) }.ToJsonString(Indented));
        return fails > 0 ? 2 : 0;
    }

    private static int ArmsCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "arms check <arms.mesh> [--clips a,b] [--guns a,b] [--from <folder of .anim files>] [--trace <clip>] [--only arms,hands,joints,hold,inside,carry,moves,motion,aim] [--aim-sheet out.png] [--light-sheet <out.png>] [--inside-sheet out.png] [--json file]   (each arm of every first-person clip against what an arm can do: the wrist's bend, the wringing at wrist and elbow, jumps; the fingers' joints and skin, hand check's rows; how the hands hold the gun in its idles, aim and fire, and the part a hand carries; whether a forearm is inside the gun; each move between two contacts; whether the gun shakes or stops in its own motion; whether the gun points at the crosshair; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips")?.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var guns = Take(opts, "guns")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? ArmsGuns(positional[0]);
        var from = Take(opts, "from");
        var trace = Take(opts, "trace");
        var json = Take(opts, "json");
        var parts = (Take(opts, "only") ?? "arms,hands,joints,hold,inside,carry,moves,motion,aim").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var aimSheet = Take(opts, "aim-sheet");
        var insideSheet = Take(opts, "inside-sheet");
        var lightSheet = Take(opts, "light-sheet");
        NoMore(opts);
        if (parts.Except(["arms", "hands", "joints", "hold", "inside", "carry", "moves", "motion", "aim"]).FirstOrDefault() is { } unknown) throw new ArgumentException($"--only {unknown}: arms, hands, joints, hold, inside, carry, moves, motion, aim");
        if (trace != null) (only, guns) = ([trace], [ArmsScene.GunOf(trace)]);
        if (only != null) guns = [.. guns.Where(g => only.Any(c => ArmsScene.GunOf(c) == g))];
        var rows = new List<ArmRow>();
        var hands = new List<Hands.HandRow>();     // the fingers' own joints (Hands/, README "Fingers")
        var joints = new List<Hands.HandRow>();    // the elbow's, forearm's and wrist's beyond ArmScan's (Joints/, README "Joints")
        var holds = new List<HoldRow>();            // how the hands hold the gun in its idles, aim and fire (README "The hold")
        var inside = new List<ThroughRow>();        // the wrist and forearm in the gun (README "The arm in the gun")
        var moves = new List<MoveRow>();            // from one contact to the next (README "Moves")
        var carried = new List<CarryRow>();         // how a hand holds the part it carries (README "What a hand carries")
        var motions = new List<MotionRow>();        // the gun's shake, a kick's stops (README "The gun's motion")
        var aims = new List<AimRow>();              // the bore on the crosshair (README "The aim")
        var aimTiles = new List<Canvas>();
        var lightTiles = new List<Canvas>();
        // The gun with its attachments on, for the inside rows.
        var fittings = new Dictionary<(string, string), ArmsScene>();
        ArmsScene Worn(string gun, string clip)
        {
            var with = ArmsThrough.Attachments(clip);
            var key = (gun, string.Join(",", with));
            if (!fittings.TryGetValue(key, out var worn)) fittings[key] = worn = ArmsScene.Load(positional[0], gun, with: with);
            return worn;
        }
        foreach (var gun in guns)
        {
            var scene = ArmsScene.Load(positional[0], gun);
            var trigger = ArmsHold.FindTrigger(scene);
            Log.Info(trigger == null ? $"{gun}: no trigger found (name it: `socket trigger {{ position x y z }}` in its sockets)"
                : FormattableString.Invariant($"{gun}: trigger from the {trigger.Found}, x {trigger.Lo.X * 1000:0.0}..{trigger.Hi.X * 1000:0.0} y {trigger.Lo.Y * 1000:0.0}..{trigger.Hi.Y * 1000:0.0} z {trigger.Lo.Z * 1000:0.0}..{trigger.Hi.Z * 1000:0.0} mm, the guard's sides {trigger.Near * 1000:0.0} right and {trigger.Far * 1000:0.0} left of its middle"));
            var tracks = ArmsMoves.Tracks(scene);
            var carries = parts.Contains("carry") ? ArmsCarry.Carries(scene) : [];
            var fits = new Dictionary<string, ArmsScene>();      // the gun as a hold's clips have it (ArmsScene.Wears)
            var idleFile = ArmsFile(scene, gun + "_idle", from);
            if (parts.Contains("aim") && (only == null || only.Contains(gun + "_idle")) && File.Exists(idleFile))
            {
                var aimFile = ArmsFile(scene, gun + "_aim", from);
                var idle = scene.Clip(idleFile);
                if (ArmsAim.Gun(scene, idle, File.Exists(aimFile) ? scene.Clip(aimFile) : null) is { } aimRow)
                {
                    aims.Add(aimRow);
                    if (aimSheet != null) aimTiles.Add(ArmsAim.Picture(scene, idle, aimRow, 640, 360));
                }
                else Log.Info($"{gun}: no muzzle socket, no aim row");
            }
            // The skin's rows at rest and each joint bent alone, once a mesh (Hands/HandSkin.cs).
            if (only == null && gun == guns[0] && parts.Contains("hands")) hands.AddRange(Hands.HandCheck.ArmsRest(scene));
            ArmsScene Fit(string name)
            {
                if (ArmsScene.Wears(name) is not { } wears) return scene;
                if (!fits.TryGetValue(wears[0], out var fit)) fits[wears[0]] = fit = ArmsScene.Load(positional[0], gun, with: wears);
                return fit;
            }
            foreach (var name in scene.Clips())
            {
                if (only != null && !only.Contains(name)) continue;
                var clip = scene.Clip(ArmsFile(scene, name, from));
                if (ArmsHold.Judged(name, gun) && parts.Contains("hold"))
                {
                    // A clip of a hold on a fitted part is judged with the part on the gun.
                    var fitted = Fit(name);
                    holds.AddRange(ArmsHold.Clip(fitted, name, fitted.Clip(ArmsFile(fitted, name, from)), fitted == scene ? trigger : ArmsHold.FindTrigger(fitted), trace != null ? Log.Info : null));
                }
                if (parts.Contains("hold"))
                {
                    var worn = Worn(gun, name);
                    var light = ArmsLight.Clip(worn, name, worn.Clip(ArmsFile(worn, name, from)), ArmsIdle(worn, name, from), trace != null ? Log.Info : null);
                    holds.AddRange(light);
                    if (name.EndsWith("_idle", StringComparison.Ordinal)) holds.AddRange(ArmsThumb.Clip(worn, name, worn.Clip(ArmsFile(worn, name, from)), trace != null ? Log.Info : null));
                    if (lightSheet != null) lightTiles.AddRange(light.Select(row => ArmsLight.Picture(worn, worn.Clip(ArmsFile(worn, name, from)), row, 480, 400)));
                }
                if (parts.Contains("inside"))
                {
                    var worn = Worn(gun, name);
                    inside.AddRange(ArmsThrough.Clip(worn, name, worn.Clip(ArmsFile(worn, name, from)), ArmsIdle(worn, name, from), trace != null ? Log.Info : null));
                }
                if (parts.Contains("moves"))
                    foreach (var track in tracks.Where(t => t.Clip == name)) moves.AddRange(ArmsMoves.Clip(scene, clip, track, trace != null ? Log.Info : null));
                foreach (var carry in (Fit(name) == scene || !parts.Contains("carry") ? carries : ArmsCarry.Carries(Fit(name))).Where(c => c.Clip == name)) carried.AddRange(ArmsCarry.Clip(Fit(name), clip, carry, trace != null ? Log.Info : null));
                if (parts.Contains("motion")) motions.AddRange(ArmsMotion.Clip(scene, name, clip, trace != null ? Log.Info : null));
                if (!parts.Overlaps(["arms", "hands", "joints"])) continue;
                var (left, right) = ArmScan.Clip(scene, clip, ArmsIdle(scene, name, from), trace != null);
                if (parts.Contains("arms"))
                {
                    rows.AddRange(ArmScan.Rows(name, "left", left));
                    rows.AddRange(ArmScan.Rows(name, "right", right));
                }
                if (parts.Contains("hands")) hands.AddRange(Hands.HandCheck.Arms(scene, name, clip));
                if (parts.Contains("joints"))
                {
                    var armJoints = Joints.PoseCheck.Arms(scene, name, Hands.HandCheck.ArmsClip(scene, name, clip));     // elbow, forearm, wrist (Joints/, README "Joints")
                    Joints.PoseCheck.MarkSeen(armJoints, left, right);
                    joints.AddRange(armJoints);
                }
                if (trace == null || !parts.Contains("arms")) continue;
                foreach (var (side, frames) in new[] { ("left", left), ("right", right) })
                {
                    Log.Info($"{name} {side}: frame  flex  dev  wring  elbow  roll  turn  hand cm  deg  kink cm  deg  blend cm  gap mm  curl  tips off the gun mm (thumb index middle ring pinky)");
                    for (var f = 0; f < frames.Length; f++)
                    {
                        var x = frames[f];
                        Log.Info($"{f,4}{(x.Seen ? " " : "-")}{x.Flex,7:0}{x.Dev,6:0}{x.Wring,7:0}{x.Elbow,7:0}{x.Roll,6:0}{x.Turn,6:0}{x.HandCm,8:0.0}{x.HandDeg,6:0}{x.KinkCm,8:0.0}{x.KinkDeg,6:0}{x.BlendCm,10:0.0}{x.Gap,8:0.0}{x.Curl,6:0}  {string.Join(' ', x.Tips.Select(t => $"{t,5:0}"))}");
                    }
                }
            }
        }
        if (parts.Contains("arms")) Log.Info(ArmScan.Table(rows).TrimEnd());
        hands = Hands.HandScan.Rank(hands);
        if (parts.Contains("hands")) Log.Info("fingers (hand check):\n" + Hands.HandScan.Table(hands, 12).TrimEnd());
        if (parts.Contains("joints")) Log.Info("elbow, forearm, wrist (pose check; a table per clip from the fingertips: pose check <arms.mesh>):\n" + Joints.PoseScan.Table(Hands.HandScan.Rank(joints), 12).TrimEnd());
        if (holds.Count > 0) Log.Info("the hold (idles, aim, fire; mm but the thumb's shares):\n" + ArmsHold.Table(holds));
        if (inside.Count > 0) Log.Info("the arm in the gun (wrist to elbow, worst first):\n" + ArmsThrough.Table(inside));
        if (insideSheet != null && inside.Count > 0)
        {
            // The worst moment of each clip and arm, at most twelve.
            var tiles = new List<Canvas>();
            foreach (var row in ArmsThrough.Rank(inside).DistinctBy(r => (r.Clip, r.Side)).Take(12))
            {
                var worn = Worn(ArmsScene.GunOf(row.Clip), row.Clip);
                tiles.AddRange(ArmsThrough.Picture(worn, worn.Clip(ArmsFile(worn, row.Clip, from)), ArmsIdle(worn, row.Clip, from), row, 480, 270));
            }
            if (tiles.Count > 0) RigRender.Sheet("the arm in the gun, worst first", tiles, 4).Save(insideSheet);
            Log.Info(tiles.Count > 0 ? $"wrote {insideSheet}" : "no arm in a gun: no sheet");
        }
        if (carried.Count > 0) Log.Info("what a hand carries (against the part alone):\n" + ArmsCarry.Table(carried));
        if (moves.Count > 0) Log.Info("moves (from one contact to the next, the recipe's):\n" + ArmsMoves.Table(moves));
        if (motions.Count > 0) Log.Info("the gun's motion (its shake as the game plays it; a shot's way home):\n" + ArmsMotion.Table(motions));
        if (aims.Count > 0) Log.Info("the aim (each gun's idle at the hip, from the player's eye, 16:9):\n" + ArmsAim.Table(aims));
        if (lightSheet != null && lightTiles.Count > 0)
        {
            RigRender.Sheet("the air shut in between the support hand and the gun (yellow), each clip's worst moment", lightTiles, 5).Save(lightSheet);
            Log.Info($"wrote {lightSheet}");
        }
        if (aimSheet != null && aimTiles.Count > 0)
        {
            RigRender.Sheet("the bore (yellow; red: fails) and the crosshair (white), at the hip", aimTiles, 3).Save(aimSheet);
            Log.Info($"wrote {aimSheet}");
        }
        var holdFails = holds.Count(r => r.Level == "fail") + moves.Count(r => r.Level == "fail") + aims.Count(r => r.Level == "fail") + carried.Count(r => r.Level == "fail") + inside.Count(r => r.Level == "fail") + motions.Count(r => r.Level == "fail");
        var result = new JsonObject { ["mesh"] = positional[0], ["fail"] = rows.Count(r => r.Level == "fail") + Hands.HandCheck.ArmsFails(hands) + Joints.PoseCheck.ArmsFails(joints) + holdFails, ["warn"] = rows.Count(r => r.Level == "warn"), ["rows"] = ArmScan.Json(rows), ["hands"] = Hands.HandScan.Json(hands), ["joints"] = Hands.HandScan.Json(joints), ["holds"] = ArmsHold.Json(holds), ["inside"] = ArmsThrough.Json(inside), ["carry"] = ArmsCarry.Json(carried), ["moves"] = ArmsMoves.Json(moves), ["motion"] = ArmsMotion.Json(motions), ["aim"] = ArmsAim.Json(aims) };
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        return rows.Any(r => r.Level == "fail") || Hands.HandCheck.ArmsFails(hands) + Joints.PoseCheck.ArmsFails(joints) + holdFails > 0 ? 2 : 0;
    }

    // The grip a clip starts from and is cut back to: its hold's own idle, else the gun's.
    private static Rig.GameClip? ArmsIdle(ArmsScene scene, string clip, string? from)
    {
        var own = ArmsFile(scene, $"{ArmsScene.GunOf(clip)}_idle_{clip[(clip.LastIndexOf('_') + 1)..]}", from);
        var idle = File.Exists(own) ? own : ArmsFile(scene, $"{ArmsScene.GunOf(clip)}_idle", from);
        return File.Exists(idle) ? scene.Clip(idle) : null;
    }

    private static string ArmsFile(ArmsScene scene, string clip, string? from) =>
        from != null && File.Exists(Path.Combine(from, clip + ".anim")) ? Path.Combine(from, clip + ".anim") : scene.ClipFile(clip);

    // Views of one frame, side by side.
    private static int ArmsShotCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "arms shot <arms.mesh> <out.png> --clip <name>@<frame> [--views eye,left:left,top:right] [--from <folder>] [--size 480] [--hide gun|left|right]";
        if (positional.Count != 2) throw new ArgumentException(usage);
        var spot = Take(opts, "clip") ?? throw new ArgumentException(usage);
        var views = (Take(opts, "views") ?? "eye,left34:left,left:left,top:left").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var from = Take(opts, "from");
        var size = (int)Num(opts, "size", 480);
        var hide = Take(opts, "hide") ?? "";
        NoMore(opts);
        var tiles = new List<Canvas>();
        foreach (var one in spot.Split('+'))
        {
            var (name, frame) = one.Contains('@') ? (one[..one.IndexOf('@')], one[(one.IndexOf('@') + 1)..]) : (one, "0");
            var scene = ArmsScene.Load(positional[0], ArmsScene.GunOf(name), with: ArmsScene.Wears(name));
            var pose = scene.Skin(scene.Clip(ArmsFile(scene, name, from)).World(double.Parse(frame, System.Globalization.CultureInfo.InvariantCulture)));
            foreach (var view in views) tiles.Add(ArmsView.Shot(scene, pose, view, size * 16 / 10, size, $"{name}@{frame} {view}", hide));
        }
        RigRender.Sheet("", tiles, Math.Min(views.Length, 4)).Save(positional[1]);
        Log.Info($"wrote {positional[1]}");
        return 0;
    }

    // A clip start to end from the player's camera (or another view).
    private static int ArmsStripCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "arms strip <arms.mesh> <out.png> --clip <name>[@<from>-<to>] [--count 24] [--columns 6] [--view eye] [--from <folder>] [--size 200] [--hide gun|left|right] [--played 1]   (--played: as the game plays it, blended between its 30 samples a second, not as keyed)";
        if (positional.Count != 2) throw new ArgumentException(usage);
        var spot = Take(opts, "clip") ?? throw new ArgumentException(usage);
        var count = (int)Num(opts, "count", 24);
        var columns = (int)Num(opts, "columns", 6);
        var view = Take(opts, "view") ?? "eye";
        var played = Num(opts, "played", 0) != 0;
        var from = Take(opts, "from");
        var size = (int)Num(opts, "size", 200);
        var hide = Take(opts, "hide") ?? "";
        NoMore(opts);
        var name = spot.Split('@')[0];
        var scene = ArmsScene.Load(positional[0], ArmsScene.GunOf(name), with: ArmsScene.Wears(name));
        var clip = scene.Clip(ArmsFile(scene, name, from));
        double first = 0, last = clip.Anim.End ?? 0;
        if (spot.Contains('@'))
        {
            var range = spot.Split('@')[1].Split('-');
            (first, last) = (double.Parse(range[0]), double.Parse(range[1]));
        }
        count = Math.Max(1, Math.Min(count, (int)(last - first) + 1));
        var tiles = new Canvas[count];
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
        {
            var frame = count == 1 ? first : Math.Round(first + (last - first) * k / (count - 1));
            Rig.GameClip mine;
            lock (scene) mine = scene.Clip(clip.Path);
            tiles[k] = ArmsView.Shot(scene, scene.Skin(played ? ArmsMotion.Played(scene, mine, frame) : mine.World(frame)), view, size * 16 / 9, size, $"{frame:0}", hide);
        });
        RigRender.Sheet($"{name} {view}", tiles, columns).Save(positional[1]);
        Log.Info($"wrote {positional[1]}");
        return 0;
    }

    // A better hold near a place of a recipe.
    private static int ArmsGripCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "arms grip <arms.mesh> <gun.keys> <place> [--hand left|right] [--clip <the clip whose parts the gun wears, e.g. gun_idle_drum>] [--reach 4] [--turn 20]   (tries the hand within reach cm and turn degrees of the place, fingers closed, and prints the hold with the most palm on the gun, the fingertips across from the thumb and an easy wrist: a line for the recipe)";
        if (positional.Count != 3) throw new ArgumentException(usage);
        var left = (Take(opts, "hand") ?? "left") == "left";
        var reach = Num(opts, "reach", 4);
        var turn = Num(opts, "turn", 20);
        var clip = Take(opts, "clip");
        NoMore(opts);
        foreach (var line in new ArmsKeys(positional[0], positional[1], "").Grip(positional[2], left, (float)reach, (float)turn, clip).Split('\n')) Log.Info(line);
        return 0;
    }

    // A keyed clip says so on its first line, with the sum of what follows: a clip changed since by
    // hand no longer has it (README "First-person arms": such a clip is a master and is never written over).
    public const string KeyedLine = "// keyed by `arms key`, ";

    public static string KeyedSum(string body) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body.Replace("\r\n", "\n"))))[..16].ToLowerInvariant();

    public static bool KeyedUntouched(string text)
    {
        text = text.Replace("\r\n", "\n");
        var line = text.IndexOf('\n');
        return line > 0 && text.StartsWith(KeyedLine, StringComparison.Ordinal) && text[KeyedLine.Length..line].Trim() == KeyedSum(text[(line + 1)..]);
    }

    private static int ArmsKeyCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "arms key <arms.mesh> <gun.keys> [--out <folder>] [--clips a,b] [--install 1 [--replace 1]]   (bakes the recipe's clips into the folder, artifacts/art/arms by default, and checks them; --install copies them beside the mesh, never over a clip changed by hand: --replace 1 where there is an older one)";
        if (positional.Count != 2) throw new ArgumentException(usage);
        var folder = Take(opts, "out") ?? Path.Combine("artifacts", "art", "arms");
        var only = Take(opts, "clips")?.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var install = Num(opts, "install", 0) != 0;
        var replace = Num(opts, "replace", 0) != 0;
        NoMore(opts);
        var keys = new ArmsKeys(positional[0], positional[1], folder);
        if (install && keys.Trying)
        {
            Log.Error($"{positional[1]}: its `hold` is a trial (`move`, `turn` or a finger's `same`), measured from the clips it would be written into: installed twice it moves twice. Bake it without --install, then write the `at= palm= along=` and the angles it prints");
            return 3;
        }
        var rows = new List<ArmRow>();
        var made = new List<string>();
        foreach (var clip in keys.Clips)
        {
            if (only != null && !only.Contains(clip.Name)) continue;
            var (path, told, _) = keys.Bake(clip, folder);
            var body = File.ReadAllText(path).Replace("\r\n", "\n");
            File.WriteAllText(path, $"{KeyedLine}{KeyedSum(body)}\n{body}");
            made.Add(path);
            Log.Info($"{clip.Name}: {path}");
            foreach (var line in told) Log.Info(line);
            var (left, right) = ArmScan.Clip(keys.Scene, keys.Scene.Clip(path), ArmsIdle(keys.Scene, clip.Name, folder), false);
            rows.AddRange(ArmScan.Rows(clip.Name, "left", left));
            rows.AddRange(ArmScan.Rows(clip.Name, "right", right));
        }
        Log.Info(ArmScan.Table(rows).TrimEnd());
        if (!install) return 0;
        foreach (var path in made)
        {
            var target = keys.Scene.ClipFile(Path.GetFileNameWithoutExtension(path));
            if (File.Exists(target) && !replace && !KeyedUntouched(File.ReadAllText(target)))
            {
                Log.Error($"{target}: not as `arms key` wrote it (made or changed by hand since): left alone. Its changes are the master now; --replace 1 only where that is meant");
                return 3;
            }
        }
        foreach (var path in made) File.Copy(path, keys.Scene.ClipFile(Path.GetFileNameWithoutExtension(path)), true);
        Log.Info($"installed {made.Count} clips in {keys.Scene.Folder}");
        return 0;
    }
}
