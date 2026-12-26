//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A native mesh's `swing` (MeshFile.Swing.cs) -> the runtime SwingData the SkinnedMesh carries: each row's bones by name, `past`
//  as bits, degrees as radians. A name that is nothing in the mesh is an error at its line.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static partial class RigImporter
{
    // Null when the mesh has none. Throws InvalidDataException with every error.
    public static SwingData? BuildSwing(MeshFile mesh, Rig rig)
    {
        if (mesh.Swing is not { IsEmpty: false } swing) return null;
        var errors = new List<MeshDiagnostic>();
        void Error(string? file, int line, int column, string message) => errors.Add(new MeshDiagnostic(file ?? mesh.File, line, column, message));

        var bodies = new List<SwingBody>();
        foreach (var body in swing.Bodies)
        {
            var joint = rig.FindJoint(body.Bone);
            if (joint < 0) Error(body.File, body.Line, body.Column, $"swing body `{body.Name}`: the mesh has no bone `{body.Bone}`");
            bodies.Add(new SwingBody { Joint = Math.Max(joint, 0), From = body.From, To = body.To, Radius = body.Radius, Pushes = body.Pushes });
        }
        if (bodies.Count > SwingRig.MostBodies)
            Error(swing.Bodies[SwingRig.MostBodies].File, swing.Bodies[SwingRig.MostBodies].Line, swing.Bodies[SwingRig.MostBodies].Column, $"swing has {bodies.Count} bodies; a mesh can have {SwingRig.MostBodies}");

        // The first row that fits is a bone's.
        var rows = new MeshSwingBone?[rig.BoneNames.Length];
        foreach (var row in swing.Bones)
        {
            void Wrong(string message) => Error(row.File, row.Line, row.Column, $"swing bone `{row.Bone}`: {message}");
            var fits = Enumerable.Range(0, rows.Length).Where(j => row.Fits(rig.BoneNames[j])).ToArray();
            if (fits.Length == 0) Wrong(row.Bone.EndsWith('*') ? "the mesh has no bone whose name begins so" : "the mesh has no such bone");
            // A parent's row that a variant's own took all of is as it should be.
            else if (fits.All(j => rows[j] is { } first && first.File == row.File)) Wrong($"all it fits have a row above it already, `{rows[fits[0]]!.Bone}`: the first that fits is a bone's");
            foreach (var j in fits)
            {
                if (rig.Parents[j] < 0) Wrong($"{rig.BoneNames[j]} hangs on no other bone, so it can't swing");
                rows[j] ??= row;
            }
            foreach (var name in row.Past)
                if (!swing.Bodies.Exists(b => b.Name == name))
                    Wrong($"past= names `{name}`, and there is no such body{(swing.Bodies.Count == 0 ? "" : $" ({string.Join(", ", swing.Bodies.Select(b => b.Name))})")}");
        }
        var swings = Enumerable.Range(0, rows.Length).Where(j => rows[j] != null).ToArray();
        if (swings.Length > SwingRig.MostBones)
        {
            var row = rows[swings[SwingRig.MostBones]]!;
            Error(row.File, row.Line, row.Column, $"swing: {swings.Length} bones swing; a mesh can have {SwingRig.MostBones}");
        }
        if (errors.Count == 0 && swings.Select(j => rig.Parents[j]).Where(p => rows[p] == null).Concat(bodies.Select(b => b.Joint)).Distinct().Count() is > SwingRig.MostHolds and var holds)
            Error(null, swing.Line, swing.Column, $"swing: its bones hang on {holds} different bones, those of its bodies among them; a mesh can have {SwingRig.MostHolds}");
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));

        const float Radians = MathF.PI / 180f;
        return new SwingData([.. bodies], [.. swing.Bodies.Select(b => b.Name)], [.. swings.Select(j =>
        {
            var row = rows[j]!;
            return new SwingBone
            {
                Joint = j, Rate = row.Rate, Damp = row.Damp, Weight = row.Weight, Follows = row.Follows, Most = row.Most * Radians, Thick = row.Thick,
                Past = row.Past.Aggregate(0u, (bits, name) => bits | 1u << swing.Bodies.FindIndex(b => b.Name == name)),
                Firm = row.Firm, Drawn = row.Drawn * Radians, Hinge = row.Hinge,
            };
        })]);
    }
}
