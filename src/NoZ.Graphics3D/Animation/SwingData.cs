//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh's own numbers for what swings on it: the `swing` block of its .mesh (docs/MeshFormat.md, "Swing"), carried by the
//  SkinnedMesh asset (SkinnedMesh.Swing) and made a rig of by SwingRig.Authored. Said once, so the game and the art tool swing by
//  the same ones.
//
//  In the asset, the last of its chunks, since an older reader stops at one it doesn't know:
//      "SWNG" (uint FourCC), bytes that follow (int), the chunk's own number (int, 1; the rest of another is passed over),
//      body count (int), then per body: name (string), joint (int), from, to (3 + 3 floats), radius (float), pushes (byte)
//      bone count (int), then per bone, parents first: joint (int), rate, damp, weight, follows, most, thick (floats),
//      past (uint, a bit a body), firm (byte), drawn, hinge (3 + 3 floats)
//

using System.Numerics;

namespace NoZ;

public sealed class SwingData(SwingBody[] bodies, string[] bodyNames, SwingBone[] bones)
{
    internal const uint Tag = 0x474E5753;       // "SWNG" little-endian
    private const int Number = 1;

    public readonly SwingBody[] Bodies = bodies;        // From, To and a bone's Hinge along the .mesh's axes
    public readonly string[] BodyNames = bodyNames;
    public readonly SwingBone[] Bones = bones;

    // Its rows into a rig without any. bone: the first that found no place in it, -1; body: the same.
    public void Into(SwingRig rig, out int body, out int bone)
    {
        (body, bone) = (-1, -1);
        // A half or a quarter turn is kept with a rounded sine: exact here, or a body would lie a hair elsewhere than its numbers say.
        var turn = rig.RootTurn;
        var (x, y, z) = (Exact(Vector3.Transform(Vector3.UnitX, turn)), Exact(Vector3.Transform(Vector3.UnitY, turn)), Exact(Vector3.Transform(Vector3.UnitZ, turn)));
        for (var i = 0; i < Bodies.Length; i++)
        {
            var its = Bodies[i];
            (its.From, its.To) = (Turned(its.From), Turned(its.To));
            if (!rig.AddBody(its) && body < 0) body = i;
        }
        for (var i = 0; i < Bones.Length; i++)
            if (!rig.Add(Bones[i] with { Hinge = Turned(Bones[i].Hinge) }) && bone < 0) bone = i;

        Vector3 Turned(Vector3 v) => x * v.X + y * v.Y + z * v.Z;
        static Vector3 Exact(Vector3 v) => new(Whole(v.X), Whole(v.Y), Whole(v.Z));
        static float Whole(float f) => MathF.Abs(f - MathF.Round(f)) < 1e-6f ? MathF.Round(f) : f;
    }

    internal static void Write(BinaryWriter writer, SwingData swing, int jointCount)
    {
        using var bytes = new MemoryStream();
        using (var w = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Number);
            w.Write(swing.Bodies.Length);
            for (var i = 0; i < swing.Bodies.Length; i++)
            {
                ref readonly var b = ref swing.Bodies[i];
                Joint(b.Joint);
                w.Write(swing.BodyNames[i]);
                w.Write(b.Joint);
                Vector(b.From);
                Vector(b.To);
                w.Write(b.Radius);
                w.Write(b.Pushes);
            }
            w.Write(swing.Bones.Length);
            foreach (ref readonly var b in swing.Bones.AsSpan())
            {
                Joint(b.Joint);
                w.Write(b.Joint);
                w.Write(b.Rate);
                w.Write(b.Damp);
                w.Write(b.Weight);
                w.Write(b.Follows);
                w.Write(b.Most);
                w.Write(b.Thick);
                w.Write(b.Past);
                w.Write(b.Firm);
                Vector(b.Drawn);
                Vector(b.Hinge);
            }

            void Vector(Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        }
        writer.Write(Tag);
        writer.Write((int)bytes.Length);
        writer.Write(bytes.GetBuffer(), 0, (int)bytes.Length);

        void Joint(int joint)
        {
            if ((uint)joint >= (uint)jointCount) throw new InvalidDataException($"The swing names joint {joint}; the mesh has {jointCount}.");
        }
    }

    // After the tag. null: of a number this reader doesn't know, passed over.
    internal static SwingData? Read(BinaryReader reader, int jointCount)
    {
        var length = reader.ReadInt32();
        var number = length >= 4 ? reader.ReadInt32() : throw new InvalidDataException($"The swing is {length} bytes long.");
        if (number != Number)
        {
            reader.BaseStream.Seek(length - 4, SeekOrigin.Current);
            return null;
        }
        var bodies = new SwingBody[Count(SwingRig.MostBodies, "bodies")];
        var names = new string[bodies.Length];
        for (var i = 0; i < bodies.Length; i++)
        {
            names[i] = reader.ReadString();
            bodies[i] = new SwingBody { Joint = Joint(), From = Vector(), To = Vector(), Radius = reader.ReadSingle(), Pushes = reader.ReadBoolean() };
        }
        var bones = new SwingBone[Count(SwingRig.MostBones, "bones")];
        for (var i = 0; i < bones.Length; i++)
            bones[i] = new SwingBone
            {
                Joint = Joint(), Rate = reader.ReadSingle(), Damp = reader.ReadSingle(), Weight = reader.ReadSingle(), Follows = reader.ReadSingle(),
                Most = reader.ReadSingle(), Thick = reader.ReadSingle(), Past = reader.ReadUInt32(), Firm = reader.ReadBoolean(), Drawn = Vector(), Hinge = Vector(),
            };
        return new SwingData(bodies, names, bones);

        Vector3 Vector() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        int Count(int most, string what)
        {
            var count = reader.ReadInt32();
            return count >= 0 && count <= most ? count : throw new InvalidDataException($"The swing has {count} {what}.");
        }

        int Joint()
        {
            var joint = reader.ReadInt32();
            return (uint)joint < (uint)jointCount ? joint : throw new InvalidDataException($"The swing names joint {joint}; the mesh has {jointCount}.");
        }
    }
}
