//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A ragdoll made from a rigged mesh's bones and skin (the mesh editor's Ragdoll mode: Auto-
//  generate, and Shift+A's one body). Nothing here is the file's: it is what an editor proposes,
//  written through the usual edits.
//
//    bones     the major bones, found by name (RagdollSymmetry.BaseName: the namespace and side
//              taken off), else by the hierarchy's shape:
//                hips      hips / pelvis; else the first bone from a root that branches (legs
//                          and spine)
//                legs      upleg / thigh / upperleg, then leg / shin / calf / lowerleg / knee,
//                          then foot / ankle below it; else the hips' children going down, each
//                          followed down its biggest branch
//                spine     every bone between the hips and the neck: a body on the first (spine)
//                          and on the last (chest) when there are two or more
//                head      one body on the neck (it carries the head: neck and head bend as one),
//                          on the head where there is no neck; else up the spine to the bone that
//                          branches three ways (the chest), its most upward child
//                arms      arm / upperarm, then forearm / lowerarm below it; else the chest's
//                          side children (the shoulders), each followed out its biggest branch
//    capsule   from the bone's head along its Y; long enough to reach the farthest of its own
//              tail, its children's tails (the hand for the forearm, the toes for the foot, the
//              skull's top for the neck) and the heads of the bodies below it. The skin around it
//              is the vertices whose strongest weight is on a bone that follows the body (the
//              bone, or one below it without a body of its own), taken along the bone itself (its
//              head to tail: a forearm's radii are the forearm's, not the hand's): the radius at
//              the start is the 40th percentile of their distances from the bone's axis in the
//              first half of the bone, the end radius of those in the second half (a capsule a
//              little inside the skin: on goblin's limbs this is what a person chose by
//              hand). No offset: the capsule is on the bone. A half with fewer than 6 vertices
//              takes the whole capsule's. An end's radius is at most its height above the skin's
//              lowest point (the floor it stands on), but at least a third of the other end's
//              (the foot's capsule runs to the toes on the floor and keeps some thickness).
//    mass      the body's own kg by part, the game's built-in humanoid table (RagdollData's
//              Mixamo*Mass constants, 33 kg in all):
//              pelvis 7, chest 8, head 3, upper arm 1.5, forearm 1.2, thigh 2.6, shin 1.6, foot
//              0.6; a separate spine body takes 3 of the pelvis's 7 (it is the lower torso the
//              built-in pelvis covers). Not scaled by height: the game's pushes are tuned on these
//              masses, and a small goblin falling like a light man is what it wants; the
//              inspector's total rescales them all. Shift+A's one body: its part's mass, else
//              its capsule at the ragdoll's own density (its mass over its volume), else at
//              1000 kg/m^3.
//    joints    by part, the game's built-in humanoid defaults (RagdollData's Mixamo* cones, hip
//              lean and knee range; the twists as its FromMixamo has them): spine and chest balls (swing 35,
//              twist +-30), the neck a ball (swing 50, twist +-60), shoulders balls (swing 120,
//              twist +-80), elbows balls (swing 135, twist +-80), hips balls whose cone leans
//              about 37 degrees forward (down + 0.75 forward; swing 72, twist +-40), knees hinges
//              bending the shin back (0..130), ankles balls (swing 40, twist +-20). Forward is
//              where the feet point (+Z without feet).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum RagdollPart { None, Hips, Spine, Chest, Head, UpperArm, Forearm, Thigh, Shin, Foot }

public static class RagdollAuto
{
    public const float Percentile = 0.4f;
    // The game's built-in humanoid (RagdollData.FromMixamo) is the table; a separate spine body
    // is the editor's own (the built-in pelvis covers the lower torso).
    public const float SpineMass = 3f;
    public const float DefaultDensity = 1000f;

    public sealed class Result
    {
        public required MeshRagdoll Ragdoll;
        public required Dictionary<string, RagdollPart> Parts;
        public required List<string> Notes;
        public float Height;
        public float TotalMass;
        public Vector3 Forward;
    }

    // ---- by name ----

    public static RagdollPart PartByName(string bone)
    {
        var name = RagdollSymmetry.BaseName(bone);
        if (name.Contains("end") || name.Contains("top") || name.Contains("nub") || name.Contains("tip")) return RagdollPart.None;
        var bare = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        var side = RagdollSymmetry.Side(bone) != 0;
        if (!side)
        {
            if (bare is "hips" or "hip" or "pelvis") return RagdollPart.Hips;
            if (bare is "chest" or "upperchest") return RagdollPart.Chest;
            if (bare is "spine" or "torso" or "abdomen" or "waist" or "spinelower" or "spineupper") return RagdollPart.Spine;
            if (bare is "neck" or "head") return RagdollPart.Head;
        }
        return bare switch
        {
            "arm" or "upperarm" or "uparm" => RagdollPart.UpperArm,
            "forearm" or "lowerarm" => RagdollPart.Forearm,
            "upleg" or "thigh" or "upperleg" => RagdollPart.Thigh,
            "leg" or "shin" or "calf" or "lowerleg" or "knee" => RagdollPart.Shin,
            "foot" or "ankle" => RagdollPart.Foot,
            _ => RagdollPart.None,
        };
    }

    // ---- the whole ragdoll ----

    public static Result Generate(MeshFile mesh, Rig rig)
    {
        var notes = new List<string>();
        var n = rig.JointCount;
        var children = Children(rig);
        var size = SubtreeSizes(rig, children);
        var height = Height(mesh, rig);
        var floor = Floor(mesh);
        var parts = new Dictionary<int, RagdollPart>();

        // Hips.
        var hips = First(rig, j => PartByName(rig.BoneNames[j]) == RagdollPart.Hips);
        if (hips >= 0) notes.Add($"hips: {rig.BoneNames[hips]} (by name)");
        else
        {
            var root = -1;
            for (var j = 0; j < n; j++)
                if (rig.Parents[j] < 0 && (root < 0 || size[j] > size[root])) root = j;
            hips = root;
            while (hips >= 0 && children[hips].Count == 1) hips = children[hips][0];
            if (hips >= 0) notes.Add($"hips: {rig.BoneNames[hips]} (the first bone that branches)");
        }
        if (hips < 0)
        {
            notes.Add("no hips: the rig has no bones");
            return new Result { Ragdoll = new MeshRagdoll(), Parts = [], Notes = notes, Height = height };
        }
        parts[hips] = RagdollPart.Hips;
        var hipsHead = rig.Head(hips);

        // Feet first (forward is where they point), so legs first.
        var legs = new List<(int Thigh, int Shin, int Foot, int Side)>();
        foreach (var side in (int[])[1, -1])
        {
            var thigh = First(rig, j => PartByName(rig.BoneNames[j]) == RagdollPart.Thigh && RagdollSymmetry.Side(rig.BoneNames[j]) == side && IsBelow(rig, j, hips));
            var how = "by name";
            if (thigh < 0)
            {
                thigh = SideChild(rig, children[hips], hipsHead, side, down: true);
                how = "the hips' child going down on that side";
            }
            if (thigh < 0) continue;
            var shin = Below(rig, children, thigh, RagdollPart.Shin);
            var foot = shin >= 0 ? Below(rig, children, shin, RagdollPart.Foot) : -1;
            legs.Add((thigh, shin, foot, side));
            notes.Add($"{(side > 0 ? "left" : "right")} leg ({how}): {rig.BoneNames[thigh]}, {Name(rig, shin)}, {Name(rig, foot)}");
        }

        var forward = Forward(rig, legs.Select(l => l.Foot).Where(f => f >= 0));

        // Spine and head.
        var neck = First(rig, j => RagdollSymmetry.BaseName(rig.BoneNames[j]).TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') == "neck" && IsBelow(rig, j, hips));
        var head = First(rig, j => RagdollSymmetry.BaseName(rig.BoneNames[j]) == "head" && IsBelow(rig, j, hips));
        var top = neck >= 0 ? neck : head;
        var chestBranch = -1;
        if (top < 0)
        {
            // Up the spine: the bone that branches three ways is the chest, its most upward child the neck.
            var at = UpChild(rig, children[hips], hipsHead);
            while (at >= 0 && children[at].Count > 0 && children[at].Count < 3) at = UpChild(rig, children[at], rig.Head(at));
            if (at >= 0 && children[at].Count >= 3)
            {
                chestBranch = at;
                top = UpChild(rig, children[at], rig.Head(at));
                notes.Add($"neck: {Name(rig, top)} (the chest's most upward child)");
            }
        }
        else notes.Add($"{(neck >= 0 ? "neck" : "head")}: {rig.BoneNames[top]} (by name)");
        var path = new List<int>();
        if (top >= 0)
            for (var p = rig.Parents[top]; p >= 0 && p != hips; p = rig.Parents[p]) path.Insert(0, p);
        if (path.Count > 0) parts[path[0]] = RagdollPart.Spine;
        if (path.Count > 1) parts[path[^1]] = RagdollPart.Chest;
        if (top >= 0) parts[top] = RagdollPart.Head;
        notes.Add(path.Count == 0 ? "no spine bones between the hips and the neck" :
            $"spine: {rig.BoneNames[path[0]]}{(path.Count > 1 ? $", chest: {rig.BoneNames[path[^1]]}" : "")} ({path.Count} bones between the hips and the neck)");
        var chest = path.Count > 0 ? path[^1] : chestBranch >= 0 ? chestBranch : hips;

        // Arms.
        foreach (var side in (int[])[1, -1])
        {
            var upper = First(rig, j => PartByName(rig.BoneNames[j]) == RagdollPart.UpperArm && RagdollSymmetry.Side(rig.BoneNames[j]) == side && IsBelow(rig, j, hips));
            var how = "by name";
            if (upper < 0)
            {
                var shoulder = SideChild(rig, children[chest], rig.Head(chest), side, down: false);
                upper = shoulder >= 0 ? MainChild(children[shoulder], size) : -1;
                how = "the chest's side child, out its biggest branch";
            }
            if (upper < 0) continue;
            var fore = Below(rig, children, upper, RagdollPart.Forearm);
            parts[upper] = RagdollPart.UpperArm;
            if (fore >= 0) parts[fore] = RagdollPart.Forearm;
            notes.Add($"{(side > 0 ? "left" : "right")} arm ({how}): {rig.BoneNames[upper]}, {Name(rig, fore)}");
        }
        foreach (var (thigh, shin, foot, _) in legs)
        {
            parts[thigh] = RagdollPart.Thigh;
            if (shin >= 0) parts[shin] = RagdollPart.Shin;
            if (foot >= 0) parts[foot] = RagdollPart.Foot;
        }

        // The bodies, skeleton order.
        var hasBody = new bool[n];
        foreach (var j in parts.Keys) hasBody[j] = true;
        var ragdoll = new MeshRagdoll();
        var hasSpine = parts.ContainsValue(RagdollPart.Spine);
        for (var j = 0; j < n; j++)
        {
            if (!hasBody[j]) continue;
            var body = Fit(mesh, rig, j, hasBody, children, floor);
            DefaultJoint(body, parts[j], rig, j, forward);
            body.Mass = PartMass(parts[j], hasSpine);
            ragdoll.Bodies.Add(body);
        }
        var total = ragdoll.TotalMass;
        notes.Add(FormattableString.Invariant($"height {height:0.###} m: masses from the built-in humanoid table, {total:0.##} kg in all (not scaled by height)"));
        var names = new Dictionary<string, RagdollPart>();
        foreach (var (j, part) in parts) names[rig.BoneNames[j]] = part;
        return new Result { Ragdoll = ragdoll, Parts = names, Notes = notes, Height = height, TotalMass = total, Forward = forward };
    }

    // A part's own kg (the game's built-in humanoid table); 0 for no part. With a separate spine
    // body the pelvis gives it 3 kg.
    public static float PartMass(RagdollPart part, bool hasSpine) => part switch
    {
        RagdollPart.Hips => hasSpine ? RagdollData.MixamoPelvisMass - SpineMass : RagdollData.MixamoPelvisMass,
        RagdollPart.Spine => SpineMass,
        RagdollPart.Chest => RagdollData.MixamoChestMass,
        RagdollPart.Head => RagdollData.MixamoHeadMass,
        RagdollPart.UpperArm => RagdollData.MixamoUpperArmMass,
        RagdollPart.Forearm => RagdollData.MixamoForeArmMass,
        RagdollPart.Thigh => RagdollData.MixamoThighMass,
        RagdollPart.Shin => RagdollData.MixamoShinMass,
        RagdollPart.Foot => RagdollData.MixamoFootMass,
        _ => 0f,
    };

    // ---- one body (Shift+A) ----

    // A body on `joint` fitted to its skin, with the joint and mass its name suggests (a bone of
    // no known part: its capsule at the ragdoll's density, or 1000 kg/m^3). `ragdoll`: the bodies already there (they bound it).
    public static MeshRagdollBody FitOne(MeshFile mesh, Rig rig, int joint, MeshRagdoll? ragdoll)
    {
        var children = Children(rig);
        var hasBody = new bool[rig.JointCount];
        if (ragdoll != null)
            foreach (var b in ragdoll.Bodies)
                if (rig.FindJoint(b.Bone) is var j and >= 0) hasBody[j] = true;
        hasBody[joint] = true;
        var body = Fit(mesh, rig, joint, hasBody, children, Floor(mesh));
        var feet = new List<int>();
        for (var j = 0; j < rig.JointCount; j++)
            if (PartByName(rig.BoneNames[j]) == RagdollPart.Foot) feet.Add(j);
        var part = PartByName(rig.BoneNames[joint]);
        // A root body has no joint; Spine by name is the spine or the chest alike.
        var isRoot = true;
        for (var p = rig.Parents[joint]; p >= 0 && isRoot; p = rig.Parents[p]) isRoot = !hasBody[p];
        if (!isRoot) DefaultJoint(body, part == RagdollPart.Hips ? RagdollPart.Spine : part, rig, joint, Forward(rig, feet));
        // By name a spine bone at the root is the pelvis, a hips bone under a body the spine.
        var massPart = part == RagdollPart.Spine && isRoot ? RagdollPart.Hips : part == RagdollPart.Hips && !isRoot ? RagdollPart.Spine : part;
        if (PartMass(massPart, false) is var known and > 0f)
        {
            body.Mass = known;
            return body;
        }
        var density = DefaultDensity;
        if (ragdoll is { Bodies.Count: > 0 })
        {
            var volume = 0f;
            foreach (var b in ragdoll.Bodies)
                if (rig.FindJoint(b.Bone) >= 0) volume += RagdollEdit.Volume(b, rig);
            if (volume > 0 && ragdoll.TotalMass > 0) density = ragdoll.TotalMass / volume;
        }
        body.Mass = MathF.Max(0.001f, RagdollEdit.RoundMass(density * RagdollEdit.Volume(body, rig)));
        return body;
    }

    // ---- the capsule from the skin ----

    private static MeshRagdollBody Fit(MeshFile mesh, Rig rig, int joint, bool[] hasBody, List<int>[] children, float floor)
    {
        var m = rig.RestModel[joint];
        var (_, ay, _) = RagdollEdit.Axes(m);
        var head = m.Translation;
        var boneLength = rig.Lengths[joint];

        // Length: the farthest of its tail, its children's tails and the bodies' heads below it.
        var length = Along(rig.Tail(joint));
        foreach (var c in children[joint])
        {
            length = MathF.Max(length, Along(rig.Head(c)));
            if (!hasBody[c] && rig.Deform[c]) length = MathF.Max(length, Along(rig.Tail(c)));
        }
        if (!(length > 0.25f * boneLength)) length = boneLength;
        length = RagdollEdit.RoundLength(length);

        // The skin that follows this body.
        var follow = new int[rig.JointCount];
        for (var j = 0; j < rig.JointCount; j++)
        {
            var p = rig.Parents[j];
            follow[j] = hasBody[j] || p < 0 ? j : follow[p];
        }
        // Distances from the bone's axis, of the skin along the bone itself (its own head to tail:
        // a forearm's radii are the forearm's, not the hand's it runs on to cover).
        var segment = MathF.Max(boneLength, 1e-4f);
        var first = new List<float>();
        var second = new List<float>();
        var along = new List<float>();
        for (var v = 0; v < mesh.Vertices.Count; v++)
        {
            var strongest = -1;
            var best = 0f;
            var w = rig.VertexWeights[v];
            for (var k = 0; k < 4; k++)
            {
                var weight = k switch { 0 => w.X, 1 => w.Y, 2 => w.Z, _ => w.W };
                if (weight > best)
                {
                    best = weight;
                    strongest = rig.VertexJoints[v * 4 + k];
                }
            }
            if (strongest < 0 || follow[strongest] != joint) continue;
            var rel = mesh.Vertices[v] - head;
            var t = Vector3.Dot(rel, ay);
            if (t < 0 || t > length) continue;
            var d = (rel - ay * t).Length();
            along.Add(d);
            if (t <= segment) (t < segment * 0.5f ? first : second).Add(d);
        }

        var body = new MeshRagdollBody { Bone = rig.BoneNames[joint] };
        if (along.Count == 0)
        {
            body.Radius = MathF.Max(0.005f, RagdollEdit.RoundLength(0.2f * MathF.Max(length, 0.02f)));
        }
        else
        {
            const int enough = 6;
            var r0 = Quantile(first.Count >= enough ? first : along, Percentile);
            var r1 = Quantile(second.Count >= enough ? second : along, Percentile);
            // Not through the floor the skin stands on (a foot's toes): an end's radius at most its
            // height above it, but at least a third of the other end's (a toe tip on the floor
            // keeps some thickness).
            var c0 = MathF.Min(r0, head.Y - floor);
            var c1 = MathF.Min(r1, head.Y + ay.Y * length - floor);
            r0 = MathF.Max(c0, c1 / 3f);
            r1 = MathF.Max(c1, c0 / 3f);
            body.Radius = MathF.Max(0.005f, RagdollEdit.RoundLength(r0));
            var end = MathF.Max(0.005f, RagdollEdit.RoundLength(r1));
            if (end != body.Radius) body.EndRadius = end;
        }
        if (MathF.Abs(length - boneLength) > 0.00005f) body.Length = length;
        return body;

        float Along(Vector3 p) => Vector3.Dot(p - head, ay);
    }

    // ---- joints ----

    // The joint a part gets (none for the hips: the root).
    public static void DefaultJoint(MeshRagdollBody body, RagdollPart part, Rig rig, int joint, Vector3 forward)
    {
        var m = rig.RestModel[joint];
        var (_, dir, _) = RagdollEdit.Axes(m);
        var fwd = Across(forward, dir, Vector3.UnitY);
        body.Joint = MeshJointType.None;
        body.Axis = null;
        body.Swing = body.Min = body.Max = null;
        // The built-in's cones and hinge (RagdollData.Mixamo*); its twists are literals there too.
        switch (part)
        {
            case RagdollPart.Spine or RagdollPart.Chest:
                Ball(RagdollData.MixamoWaistCone, RagdollData.MixamoWaistTwist);
                break;
            case RagdollPart.Head:
                Ball(RagdollData.MixamoHeadCone, 60);
                break;
            case RagdollPart.UpperArm:
                Ball(RagdollData.MixamoShoulderCone, 80);
                break;
            case RagdollPart.Forearm:
                Ball(RagdollData.MixamoElbowCone, 80);
                break;
            case RagdollPart.Thigh:
                // The cone's centre down the leg and MixamoHipConeForward of that forward (the built-in's).
                Ball(RagdollData.MixamoHipCone, 40);
                body.Axis = RagdollEdit.RoundAxis(RagdollEdit.ToLocal(Vector3.Normalize(dir + RagdollData.MixamoHipConeForward * fwd), m));
                break;
            case RagdollPart.Shin:
                Hinge(Vector3.Cross(dir, -fwd), RagdollData.MixamoKneeMin, RagdollData.MixamoKneeMax);
                break;
            case RagdollPart.Foot:
                Ball(RagdollData.MixamoAnkleCone, 20);
                break;
        }

        void Ball(float swing, float twist)
        {
            body.Joint = MeshJointType.Ball;
            body.Swing = swing;
            body.Min = -twist;
            body.Max = twist;
        }

        // A hinge whose positive turn moves the bone's tip toward where `axis` = dir x toward says.
        void Hinge(Vector3 axis, float min, float max)
        {
            body.Joint = MeshJointType.Hinge;
            body.Axis = RagdollEdit.RoundAxis(RagdollEdit.ToLocal(Vector3.Normalize(axis), m));
            body.Min = min;
            body.Max = max;
        }
    }

    // `v` with its part along `dir` taken out, unit (else `fallback` the same way).
    private static Vector3 Across(Vector3 v, Vector3 dir, Vector3 fallback)
    {
        var a = v - dir * Vector3.Dot(v, dir);
        if (a.LengthSquared() < 1e-6f) a = fallback - dir * Vector3.Dot(fallback, dir);
        if (a.LengthSquared() < 1e-6f) a = Vector3.Cross(dir, Vector3.UnitX);
        return Vector3.Normalize(a);
    }

    // Where the feet point, level (+Z without feet).
    public static Vector3 Forward(Rig rig, IEnumerable<int> feet)
    {
        var sum = Vector3.Zero;
        foreach (var foot in feet)
        {
            var d = rig.Tail(foot) - rig.Head(foot);
            sum += new Vector3(d.X, 0f, d.Z);
        }
        return sum.LengthSquared() > 1e-8f ? Vector3.Normalize(sum) : Vector3.UnitZ;
    }

    // The skin's lowest point (where it stands).
    public static float Floor(MeshFile mesh)
    {
        var min = float.MaxValue;
        foreach (var v in mesh.Vertices) min = MathF.Min(min, v.Y);
        return min == float.MaxValue ? float.MinValue / 4 : min;
    }

    // The skin from its lowest vertex to its highest (the bones' when it has none).
    public static float Height(MeshFile mesh, Rig rig)
    {
        var min = float.MaxValue;
        var max = float.MinValue;
        foreach (var v in mesh.Vertices)
        {
            min = MathF.Min(min, v.Y);
            max = MathF.Max(max, v.Y);
        }
        if (max < min)
            for (var j = 0; j < rig.JointCount; j++)
            {
                min = MathF.Min(min, MathF.Min(rig.Head(j).Y, rig.Tail(j).Y));
                max = MathF.Max(max, MathF.Max(rig.Head(j).Y, rig.Tail(j).Y));
            }
        return max > min ? max - min : 0f;
    }

    // ---- the hierarchy ----

    private static List<int>[] Children(Rig rig)
    {
        var children = new List<int>[rig.JointCount];
        for (var j = 0; j < children.Length; j++) children[j] = [];
        for (var j = 0; j < children.Length; j++)
            if (rig.Parents[j] >= 0) children[rig.Parents[j]].Add(j);
        return children;
    }

    private static int[] SubtreeSizes(Rig rig, List<int>[] children)
    {
        var size = new int[rig.JointCount];
        for (var j = rig.JointCount - 1; j >= 0; j--)
        {
            size[j] = 1;
            foreach (var c in children[j]) size[j] += size[c];
        }
        return size;
    }

    private static int First(Rig rig, Func<int, bool> match)
    {
        for (var j = 0; j < rig.JointCount; j++)
            if (rig.Deform[j] && match(j)) return j;
        return -1;
    }

    private static bool IsBelow(Rig rig, int joint, int ancestor)
    {
        for (var p = rig.Parents[joint]; p >= 0; p = rig.Parents[p])
            if (p == ancestor) return true;
        return false;
    }

    // Below `from`: the first bone of that part by name, else down the biggest branch one step.
    private static int Below(Rig rig, List<int>[] children, int from, RagdollPart part)
    {
        var stack = new Stack<int>(children[from]);
        var byName = -1;
        while (stack.Count > 0)
        {
            var j = stack.Pop();
            if (rig.Deform[j] && PartByName(rig.BoneNames[j]) == part && (byName < 0 || j < byName)) byName = j;
            foreach (var c in children[j]) stack.Push(c);
        }
        if (byName >= 0) return byName;
        var size = SubtreeSizes(rig, children);
        return MainChild(children[from], size);
    }

    private static int MainChild(List<int> children, int[] size)
    {
        var best = -1;
        foreach (var c in children)
            if (best < 0 || size[c] > size[best]) best = c;
        return best;
    }

    // The child heading most upward from `at`.
    private static int UpChild(Rig rig, List<int> children, Vector3 at)
    {
        var best = -1;
        var bestUp = float.MinValue;
        foreach (var c in children)
        {
            var d = rig.Tail(c) - at;
            if (d.LengthSquared() < 1e-10f) continue;
            var upness = Vector3.Normalize(d).Y;
            if (upness > bestUp)
            {
                bestUp = upness;
                best = c;
            }
        }
        return bestUp > 0.3f ? best : -1;
    }

    // The child on a side (+1: +X, the left of a figure facing +Z), heading down (legs) or not.
    private static int SideChild(Rig rig, List<int> children, Vector3 at, int side, bool down)
    {
        var best = -1;
        var bestX = 0f;
        foreach (var c in children)
        {
            var d = rig.Tail(c) - at;
            var dy = MathF.Abs(d.Y) > 1e-6f ? d.Y : 0f;
            if (down != (dy < 0f && MathF.Abs(dy) > MathF.Abs(d.X))) continue;
            var x = (rig.Head(c).X - at.X + d.X) * side;
            if (x > bestX)
            {
                bestX = x;
                best = c;
            }
        }
        return best;
    }

    private static string Name(Rig rig, int joint) => joint >= 0 ? rig.BoneNames[joint] : "none";

    // ---- numbers ----

    private static float Quantile(List<float> values, float q)
    {
        if (values.Count == 0) return 0f;
        var sorted = values.ToArray();
        Array.Sort(sorted);
        var at = q * (sorted.Length - 1);
        var lo = (int)MathF.Floor(at);
        var hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (at - lo);
    }
}
