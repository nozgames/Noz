//
//  The other hand through what a hand holds: a staff, a bow, a gun. How deep the two are in each other doesn't tell
//  it from a grip, a fist closed on a haft is as deep in it. The bones do: what a hand holds lies on its palm's side of
//  them and never where they are. So it goes through when the held thing crosses the plate from wrist to knuckles a
//  little behind the bones, or the line from elbow to wrist. A hand without finger joints is a line too. Between two
//  frames as well, in steps of a hundredth of his height: a hand is past a staff in less than a frame.
//

using System.Numerics;
using MeshConvert.Garment;
using MeshConvert.Hands;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

// Frames from the clip's start; Arm: the forearm, not the hand.
public sealed record HandThrough(string Side, bool Arm, string Prop, float From, float To)
{
    private const float Behind = 0.07f;     // of the way from wrist to knuckles: the plate lies this far behind the bones
    private const float Step = 0.01f;       // of the height: how far hand and prop move on each other between two looks
    private const int MostSteps = 12;

    public static List<HandThrough> Of(ThroughScan.Scene scene, ClipPlayback play, string clip)
    {
        var found = new List<HandThrough>();
        var rig = scene.Rig;
        var bones = rig.Bones;
        var weld = rig.Mesh.Weld;
        var kit = Path.GetFileNameWithoutExtension(rig.Path);
        var hands = HandRig.Find(bones).Hands;
        var height = scene.Body.File.Vertices.Max(v => v.Y) - scene.Body.File.Vertices.Min(v => v.Y);
        foreach (var prop in scene.Props.Where(p => p.Hand))
        {
            var own = prop.Joint;
            while (!rig.Short[own].EndsWith("Hand", StringComparison.Ordinal)) own = bones[own].ParentIndex;
            var held = new List<(int A, int B, int C)>();
            foreach (var face in prop.Faces)
                for (var k = 1; k + 1 < face.Length; k++)
                {
                    int a = weld[face[0] + prop.Start], b = weld[face[k] + prop.Start], c = weld[face[k + 1] + prop.Start];
                    if (a != b && b != c && a != c) held.Add((a, b, c));
                }
            if (held.Count == 0) continue;
            // The prop in its hand's frame, where it keeps still: the other hand is brought there.
            var tris = held.ToArray();
            if (!Matrix4x4.Invert(bones[prop.Joint].Model, out var toProp)) continue;
            var points = rig.Mesh.P.Select(p => Vector3.Transform(p, toProp)).ToArray();
            var surface = new TriSurface(points, tris);
            var edges = tris.SelectMany(t => new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }).Select(e => e.Item1 < e.Item2 ? e : (e.Item2, e.Item1)).Distinct().ToArray();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var (a, b) in edges) { lo = Vector3.Min(lo, Vector3.Min(points[a], points[b])); hi = Vector3.Max(hi, Vector3.Max(points[a], points[b])); }

            for (var hand = 0; hand < bones.Count; hand++)
            {
                if (hand == own || bones[hand].ParentIndex is not (>= 0 and var fore) || rig.Short[hand] is not ("LeftHand" or "RightHand")) continue;
                var side = rig.Short[hand][..^4].ToLowerInvariant();
                var plate = Plate(bones, hands.Find(x => x.Bone == hand), hand, fore);
                var arm = Vector3.Distance(bones[hand].Model.Translation, bones[fore].Model.Translation);
                float handFrom = -1, handTo = 0, armFrom = -1, armTo = 0;
                void Close(ref float from, float to, bool isArm) { if (from >= 0) found.Add(new(side, isArm, prop.Name, from, to)); from = -1; }
                for (var f = 0; f < play.Frames; f++)
                {
                    if (prop.Thrown && Held.Away(kit, clip, play.Markers, f, play.Frames - 1)) { Close(ref handFrom, handTo, false); Close(ref armFrom, armTo, true); continue; }
                    var g = Math.Min(f + 1, play.Frames - 1);
                    if (!Matrix4x4.Invert(play.World[f][prop.Joint], out var there) || !Matrix4x4.Invert(play.World[g][prop.Joint], out var next)) continue;
                    Matrix4x4 handA = play.World[f][hand] * there, handB = play.World[g][hand] * next, foreA = play.World[f][fore] * there, foreB = play.World[g][fore] * next;
                    // The wrist far from it at both frames: neither hand nor forearm reaches it.
                    Vector3 a = handA.Translation, b = handB.Translation;
                    var gone = Vector3.Distance(a, b);
                    if (Off(a, lo, hi) > arm + gone && Off(b, lo, hi) > arm + gone) { Close(ref handFrom, handTo, false); Close(ref armFrom, armTo, true); continue; }
                    var steps = g == f ? 1 : Math.Clamp((int)MathF.Ceiling(MathF.Max(gone, Vector3.Distance(foreA.Translation, foreB.Translation)) / (Step * height)), 1, MostSteps);
                    for (var s = 0; s < steps; s++)
                    {
                        var (u, time) = (s / (float)steps, f + s / (float)steps);
                        Vector3 At(Vector3 v) => Vector3.Lerp(Vector3.Transform(v, handA), Vector3.Transform(v, handB), u);
                        var (elbow, wrist) = (Vector3.Lerp(foreA.Translation, foreB.Translation, u), At(Vector3.Zero));
                        if (Crosses(surface, points, edges, [.. plate.Select(At)])) { if (handFrom < 0) handFrom = time; handTo = time; }
                        else Close(ref handFrom, handTo, false);
                        if (surface.Segment(Vector3.Lerp(elbow, wrist, 0.15f), wrist) >= 0) { if (armFrom < 0) armFrom = time; armTo = time; }
                        else Close(ref armFrom, armTo, true);
                    }
                }
                Close(ref handFrom, handTo, false);
                Close(ref armFrom, armTo, true);
            }
        }
        return found;
    }

    // In the hand's frame: four corners from wrist to knuckles, or the two ends of a line.
    private static Vector3[] Plate(IReadOnlyList<RigBone> bones, Hand? hand, int bone, int fore)
    {
        Matrix4x4.Invert(bones[bone].Model, out var inverse);
        if (hand == null || hand.Long.Count() < 2)
        {
            var way = bones[bone].Model.Translation - bones[fore].Model.Translation;
            return [Vector3.Zero, Vector3.TransformNormal(way * 0.35f, inverse)];
        }
        var knuckles = hand.Long.Select(f => Vector3.Transform(bones[f.Bones[0]].Model.Translation, inverse)).ToList();
        var length = knuckles.Average(k => Vector3.Dot(k, hand.Along));
        float first = knuckles.Min(k => Vector3.Dot(k, hand.Radial)), last = knuckles.Max(k => Vector3.Dot(k, hand.Radial)), in_ = 0.1f * (last - first);
        Vector3 At(float along, float across) => hand.Along * (along * length) + hand.Radial * across - hand.Volar * (Behind * length);
        return [At(0.1f, first + in_), At(0.9f, first + in_), At(0.9f, last - in_), At(0.1f, last - in_)];
    }

    private static bool Crosses(TriSurface surface, Vector3[] points, (int A, int B)[] edges, Vector3[] plate)
    {
        for (var i = 0; i < plate.Length; i++)
            for (var j = i + 1; j < plate.Length; j++)
                if (surface.Segment(plate[i], plate[j]) >= 0) return true;
        if (plate.Length < 3) return false;
        var sheet = new TriSurface(plate, [(0, 1, 2), (0, 2, 3)]);
        foreach (var (a, b) in edges)
            if (sheet.Segment(points[a], points[b]) >= 0) return true;
        return false;
    }

    private static float Off(Vector3 p, Vector3 lo, Vector3 hi) => Vector3.Max(Vector3.Max(lo - p, p - hi), Vector3.Zero).Length();
}
