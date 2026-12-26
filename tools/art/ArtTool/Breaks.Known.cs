//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a rig breaks, for the next program (OnDisk): the approved ones beside a mesh are the same for every program, and to look at them
//  takes longer than to look at the mesh. What is found goes by all of the mesh with what it holds, its clips and the cameras.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Breaks
{
    private static readonly string[] Ways = ["left arm up", "left arm ahead", "left leg up", "left leg back", "right arm up", "right arm ahead", "right leg up", "right leg back"];

    // default: not to be kept.
    private UInt128 KeyOf(IReadOnlyList<MeshBacks.Sight> sights, IEnumerable<Played>? poses, bool alone, Near? near)
    {
        if (near != null || OnDisk.Folder == null || !Model.Unaltered) return default;
        var key = new KeyOf().Add(Model.Drawn).Add(KeptOf.Sights(sights)).Add(alone ? 1 : 0).Add(_test == null ? 0 : 1).Add(_takes.Count);
        foreach (var (name, take) in _takes) key.Add(name).Add(TakeKey.Of(take)).Add(take.Last);
        foreach (var pose in poses ?? []) key.Add(pose.Clip).Add(pose.Frame);
        return key.Done;
    }

    private bool Read(UInt128 key)
    {
        if (OnDisk.Read("breaks", key) is not [var there]) return false;
        var (all, at, clips) = (there.Value, 0, _takes.Keys.ToArray());
        int Next() => all[at++];
        float Number() => BitConverter.Int32BitsToSingle(all[at++]);
        Vector3 Place() => new(Number(), Number(), Number());
        Played Pose() => new(clips[Next()], Number());
        Looked = Next();
        for (var i = Next(); i > 0; i--) Furthest.Add((Ways[Next()], Pose()));
        for (var i = Next(); i > 0; i--)
        {
            var (what, joint, pose) = (Kinds[Next()], Next(), Pose());
            var its = new Break
            {
                What = what, Joint = joint, Place = Skin.Names[joint], In = pose, Test = IsTest(pose.Clip), Much = Number(), Area = Number(), Share = Number(), Lines = Number(), Folds = Number(), Open = Number(), At = Place(), Rest = Place(), From = Place(),
                Clips = [.. Enumerable.Range(0, Next()).Select(_ => clips[Next()])], Faces = [.. Enumerable.Range(0, Next()).Select(_ => Next())],
            };
            if (what == Pinched)
            {
                Skin.At(_takes[pose.Clip], pose.Frame, out _, out var joints, []);
                its.Why = _rings.Turned(joint, joints);
            }
            Found.Add(its);
        }
        return true;
    }

    private void Write(UInt128 key)
    {
        var (all, clips) = (new List<int>(), _takes.Keys.ToArray());
        void Number(float n) => all.Add(BitConverter.SingleToInt32Bits(n));
        void Place(Vector3 p) { Number(p.X); Number(p.Y); Number(p.Z); }
        void Pose(Played p) { all.Add(Array.IndexOf(clips, p.Clip)); Number(p.Frame); }
        all.Add(Looked);
        all.Add(Furthest.Count);
        foreach (var (name, pose) in Furthest) { all.Add(Array.IndexOf(Ways, name)); Pose(pose); }
        all.Add(Found.Count);
        foreach (var its in Found)
        {
            all.Add(Array.IndexOf(Kinds, its.What));
            all.Add(its.Joint);
            Pose(its.In);
            foreach (var n in new[] { its.Much, its.Area, its.Share, its.Lines, its.Folds, its.Open }) Number(n);
            foreach (var p in new[] { its.At, its.Rest, its.From }) Place(p);
            all.Add(its.Clips.Count);
            foreach (var clip in its.Clips) all.Add(Array.IndexOf(clips, clip));
            all.Add(its.Faces.Length);
            all.AddRange(its.Faces);
        }
        OnDisk.Write("breaks", key, [new(key, [.. all])]);
    }
}
