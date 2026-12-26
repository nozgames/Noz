//
//  `join`: static .mesh files on one palette put together as one .mesh, each placed where it goes
//  (`<mesh>@x,y,z[,yaw]`, Placement.cs, as measure and render take it): one vertex list, every input's
//  face groups kept as written with their indices moved (a group without a part gets the input's part
//  name; a part an earlier input has is prefixed with its input's part name), sharp edges moved,
//  sockets, cameras and lights carried and placed with their input, and --socket points added. For a
//  prop made in parts (a staff: its body and the skull floating over it), so the parts are
//  one asset. Rigged meshes, variants and kits are refused: they share bones, not a vertex list.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert;

public static class Join
{
    public const string Usage =
        "MeshConvert join <out.mesh> <a.mesh>[@x,y,z[,yaw]] <b.mesh>@x,y,z[,yaw] ... [--parts nameA,nameB] [--socket \"name x y z [rx ry rz]\"]... [--replace 1]\n" +
        "    static meshes on one palette as one .mesh: each input's face groups kept (a group without a part gets the input's part name, default its file name;\n" +
        "    a part an earlier input has is prefixed with the input's), its sharp edges, sockets, cameras and lights moved with it; RESULT: each input's vertices, faces, box\n";

    // The nodes a static mesh may have; anything else (bones, clips, props, parent, items, ragdoll) is refused by name.
    private static readonly HashSet<string> Carried = ["palette", "vertices", "faces", "edges", "sockets", "cameras", "lights"];

    public sealed record Input(string Path, Placement Place, string Part);

    public sealed record InputReport(string Path, string Part, Placement Place, int Vertices, int Faces, int FirstVertex, Vector3 Min, Vector3 Max);

    public static (KdlDocument Doc, List<InputReport> Inputs) Run(IReadOnlyList<Input> inputs, IReadOnlyList<(string Name, Vector3 Position, Vector3 Rotation)> extraSockets)
    {
        if (inputs.Count < 1) throw new ArgumentException("join: give at least one input mesh");
        var docs = inputs.Select(i => KdlDocument.Load(i.Path)).ToList();
        string? palette = null;
        for (var k = 0; k < docs.Count; k++)
        {
            var doc = docs[k];
            var path = inputs[k].Path;
            doc.ReadVersion(1);
            foreach (var node in doc.Nodes)
            {
                if (node.Name == KdlDocument.VersionNode) continue;
                if (node.Name is "parent" or "items") throw new ArgumentException($"join: {path} is a variant or kit (`{node.Name}`): join takes static meshes only.");
                if (node.Name is "bones" or "clips" or "props" or "ragdoll" or "swing") throw new ArgumentException($"join: {path} is rigged (`{node.Name}`): join takes static meshes only.");
                if (!Carried.Contains(node.Name)) throw new ArgumentException($"join: {path} has a `{node.Name}` node join does not carry: nothing written.");
            }
            if (doc.Node("vertices")?.Children?.Any(v => v.Children is { Count: > 0 }) == true)
                throw new ArgumentException($"join: {path} has vertex weights (rigged): join takes static meshes only.");
            foreach (var s in doc.NodesNamed("sockets").Concat(doc.NodesNamed("cameras")).SelectMany(n => n.Children ?? []))
                if (s.HasProp("bone")) throw new ArgumentException($"join: {path}'s {s.Name} {s.GetString(0)} is on a bone: join takes static meshes only.");
            var p = doc.Node("palette")?.GetString(0) ?? "";
            if (palette == null) palette = p;
            else if (p != palette) throw new ArgumentException($"join: {path} is on palette `{p}`, the first input on `{palette}`: one palette for all.");
        }

        // The part names each input's groups end up with (a group without one: the input's part name).
        var partsOf = docs.Select((d, k) => d.NodesNamed("faces").Select(g => g.Prop("part")?.AsString() ?? inputs[k].Part).ToList()).ToList();
        // A part an earlier input already has: this input's groups of it are prefixed with its part name.
        var used = new HashSet<string>();
        for (var k = 0; k < partsOf.Count; k++)
        {
            var mine = partsOf[k].Distinct().ToList();
            partsOf[k] = partsOf[k].Select(p => used.Contains(p) && p != inputs[k].Part ? inputs[k].Part + "_" + p : p).ToList();
            foreach (var p in partsOf[k].Concat(mine)) used.Add(p);
        }

        var outDoc = new KdlDocument { Version = 1, NewLine = "\n" };
        if (!string.IsNullOrEmpty(palette)) outDoc.Add(new KdlNode("palette", KdlValue.FromString(palette)));
        var vertices = outDoc.Add(new KdlNode("vertices") { Children = [] });
        var groups = new List<KdlNode>();
        var sharps = new List<KdlNode>();
        var sockets = new List<KdlNode>();
        var cameras = new List<KdlNode>();
        var lights = new List<KdlNode>();
        var socketNames = new HashSet<string>();
        var cameraNames = new HashSet<string>();
        var lightNames = new HashSet<string>();
        var reports = new List<InputReport>();
        var offset = 0;
        for (var k = 0; k < docs.Count; k++)
        {
            var doc = docs[k];
            var input = inputs[k];
            var place = input.Place;
            var vs = doc.Node("vertices")?.Children?.Where(v => v.Name == "v").ToList() ?? [];
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (var v in vs)
            {
                var q = place.Apply(new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)));
                q = new Vector3(MeshText.RoundPosition(q.X), MeshText.RoundPosition(q.Y), MeshText.RoundPosition(q.Z));
                lo = Vector3.Min(lo, q);
                hi = Vector3.Max(hi, q);
                vertices.AddChild(new KdlNode("v", Number(q.X), Number(q.Y), Number(q.Z)));
            }
            var faces = 0;
            var gi = 0;
            foreach (var g in doc.NodesNamed("faces"))
            {
                var part = partsOf[k][gi++];
                var group = new KdlNode("faces") { Children = [] };
                group.SetProp("part", part);
                foreach (var prop in g.Props)
                    if (prop.Name != "part") group.SetProp(prop.Name, prop.Value);
                foreach (var f in g.Children ?? [])
                {
                    if (f.Name == "f")
                    {
                        for (var a = 0; a < f.Args.Count; a++)
                        {
                            var index = f.GetInt(a);
                            if (index < 0 || index >= vs.Count) throw f.Error($"face corner {index} is not one of the {vs.Count} vertices");
                            f.Args[a] = KdlValue.FromNumber(index + offset);
                        }
                        faces++;
                    }
                    group.AddChild(f);
                }
                groups.Add(group);
            }
            foreach (var e in doc.NodesNamed("edges").SelectMany(n => n.Children ?? []))
            {
                if (e.Name == "sharp")
                    for (var a = 0; a < e.Args.Count; a++) e.Args[a] = KdlValue.FromNumber(e.GetInt(a) + offset);
                sharps.Add(e);
            }
            foreach (var s in doc.NodesNamed("sockets").SelectMany(n => n.Children ?? []))
                sockets.Add(Placed(s, place, input.Part, socketNames));
            foreach (var c in doc.NodesNamed("cameras").SelectMany(n => n.Children ?? []))
                cameras.Add(Placed(c, place, input.Part, cameraNames));
            foreach (var l in doc.NodesNamed("lights").SelectMany(n => n.Children ?? []))
                lights.Add(Placed(l, place, input.Part, lightNames));
            reports.Add(new InputReport(input.Path, input.Part, place, vs.Count, faces, offset, vs.Count > 0 ? lo : Vector3.Zero, vs.Count > 0 ? hi : Vector3.Zero));
            offset += vs.Count;
        }
        foreach (var (name, position, rotation) in extraSockets)
        {
            if (!socketNames.Add(name)) throw new ArgumentException($"join --socket {name}: an input already has a socket of that name.");
            var s = new KdlNode("socket", KdlValue.FromString(name)) { Children = [], InlineChildren = true };
            s.AddChild(new KdlNode("position", Number(position.X), Number(position.Y), Number(position.Z)));
            if (rotation != Vector3.Zero) s.AddChild(new KdlNode("rotation", Number(rotation.X), Number(rotation.Y), Number(rotation.Z)));
            sockets.Add(s);
        }
        foreach (var g in groups) outDoc.Add(g);
        if (sharps.Count > 0) outDoc.Add(new KdlNode("edges") { Children = sharps });
        if (sockets.Count > 0) outDoc.Add(new KdlNode("sockets") { Children = sockets });
        if (lights.Count > 0) outDoc.Add(new KdlNode("lights") { Children = lights });
        // The editor's order (MeshFile.Write): a static mesh's cameras before its vertices.
        if (cameras.Count > 0) outDoc.Nodes.Insert(outDoc.Nodes.IndexOf(vertices), new KdlNode("cameras") { Children = cameras });
        return (outDoc, reports);
    }

    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);

    // A socket, camera or light moved with its input: its position placed, a socket's or camera's
    // rotation turned by the yaw; its name prefixed with the input's part name when an earlier input has it.
    private static KdlNode Placed(KdlNode node, Placement place, string part, HashSet<string> names)
    {
        node.InlineChildren = true;   // the editor's own form: socket a { position x y z; rotation x y z }
        var name = node.GetString(0);
        if (!names.Add(name))
        {
            name = part + "_" + name;
            if (!names.Add(name)) throw node.Error($"join: two {node.Name}s named {name}");
            node.Args[0] = KdlValue.FromString(name);
        }
        if (node.Child("position") is { } p)
        {
            var q = place.Apply(new Vector3(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)));
            p.Args.Clear();
            p.AddArg(Number(MeshText.RoundPosition(q.X))).AddArg(Number(MeshText.RoundPosition(q.Y))).AddArg(Number(MeshText.RoundPosition(q.Z)));
        }
        else if (!place.IsNone && place.Offset != Vector3.Zero)
            (node.Children ??= []).Insert(0, new KdlNode("position", Number(place.Offset.X), Number(place.Offset.Y), Number(place.Offset.Z)));
        // A light is a point (MeshFile keeps no rotation on it): only sockets and cameras turn.
        if (place.Yaw != 0 && node.Name != "light")
        {
            var r = node.Child("rotation");
            var e = r != null ? new Vector3(r.GetFloat(0), r.GetFloat(1), r.GetFloat(2)) : Vector3.Zero;
            var turned = Turned(e, place.Yaw);
            if (r == null) node.AddChild(r = new KdlNode("rotation"));
            r.Args.Clear();
            r.AddArg(Number(Round3(turned.X))).AddArg(Number(Round3(turned.Y))).AddArg(Number(Round3(turned.Z)));
        }
        return node;
    }

    private static float Round3(float v) => (float)Math.Round(v, 3);

    // XYZ Euler degrees (X first, then Y, then Z: R = Rz Ry Rx) turned by `yaw` degrees about +Y
    // after it (Ry(yaw) R), as XYZ Euler degrees again.
    public static Vector3 Turned(Vector3 euler, float yaw)
    {
        var r = Mul(RotY(yaw), Mul(RotZ(euler.Z), Mul(RotY(euler.Y), RotX(euler.X))));
        var sy = -r[2, 0];
        double x, y, z;
        if (Math.Abs(sy) < 0.99999)
        {
            y = Math.Asin(sy);
            x = Math.Atan2(r[2, 1], r[2, 2]);
            z = Math.Atan2(r[1, 0], r[0, 0]);
        }
        else
        {
            y = Math.PI / 2 * Math.Sign(sy);
            x = Math.Atan2(-r[1, 2], r[1, 1]);
            z = 0;
        }
        return new Vector3((float)(x * 180 / Math.PI), (float)(y * 180 / Math.PI), (float)(z * 180 / Math.PI));
    }

    private static double[,] RotX(double d) { var a = d * Math.PI / 180; double c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { 1, 0, 0 }, { 0, c, -s }, { 0, s, c } }; }
    private static double[,] RotY(double d) { var a = d * Math.PI / 180; double c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { c, 0, s }, { 0, 1, 0 }, { -s, 0, c } }; }
    private static double[,] RotZ(double d) { var a = d * Math.PI / 180; double c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { c, -s, 0 }, { s, c, 0 }, { 0, 0, 1 } }; }

    private static double[,] Mul(double[,] a, double[,] b)
    {
        var m = new double[3, 3];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                for (var k = 0; k < 3; k++) m[i, j] += a[i, k] * b[k, j];
        return m;
    }

    public static JsonObject Json(string output, List<InputReport> reports, KdlDocument doc)
    {
        var inputs = new JsonArray();
        foreach (var r in reports)
            inputs.Add(new JsonObject
            {
                ["mesh"] = Path.GetFullPath(r.Path), ["part"] = r.Part, ["place"] = r.Place.Json(),
                ["vertices"] = r.Vertices, ["faces"] = r.Faces, ["firstVertex"] = r.FirstVertex,
                ["boxMin"] = Measures.J(r.Min), ["boxMax"] = Measures.J(r.Max),
            });
        return new JsonObject
        {
            ["mesh"] = Path.GetFullPath(output),
            ["vertices"] = reports.Sum(r => r.Vertices), ["faces"] = reports.Sum(r => r.Faces),
            ["parts"] = new JsonArray(doc.NodesNamed("faces").Select(g => g.Prop("part")?.AsString()).Distinct().Select(p => (JsonNode)p!).ToArray()),
            ["sockets"] = new JsonArray(doc.NodesNamed("sockets").SelectMany(n => n.Children ?? []).Select(s => (JsonNode)new JsonObject
            {
                ["name"] = s.GetString(0),
                ["position"] = s.Child("position") is { } p ? new JsonArray(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)) : null,
            }).ToArray()),
            ["inputs"] = inputs,
        };
    }

    public static (string Name, Vector3 Position, Vector3 Rotation) ParseSocket(string text)
    {
        var w = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (w.Length is not (4 or 7)) throw new ArgumentException($"join --socket \"{text}\": \"name x y z [rx ry rz]\"");
        var n = new float[w.Length - 1];
        for (var i = 1; i < w.Length; i++)
            if (!float.TryParse(w[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i - 1])) throw new ArgumentException($"join --socket \"{text}\": {w[i]} is not a number");
        return (w[0], new Vector3(n[0], n[1], n[2]), n.Length == 6 ? new Vector3(n[3], n[4], n[5]) : Vector3.Zero);
    }
}

public static partial class Program
{
    private static int JoinCommand(string[] args)
    {
        var positional = new List<string>();
        var sockets = new List<(string, Vector3, Vector3)>();
        string? parts = null;
        var replace = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) { positional.Add(args[i]); continue; }
            if (i + 1 >= args.Length) throw new ArgumentException($"{args[i]} needs a value");
            var value = args[++i];
            switch (args[i - 1])
            {
                case "--socket": sockets.Add(Join.ParseSocket(value)); break;
                case "--parts": parts = value; break;
                case "--replace": replace = value is "1" or "true"; break;
                default: throw new ArgumentException($"join: unknown option {args[i - 1]}\n{Join.Usage}");
            }
        }
        if (positional.Count < 2) throw new ArgumentException(Join.Usage);
        var output = positional[0];
        var names = List(parts);
        var specs = positional.Skip(1).ToList();
        if (names.Count > 0 && names.Count != specs.Count) throw new ArgumentException($"join --parts: {names.Count} names for {specs.Count} meshes");
        var inputs = new List<Join.Input>();
        for (var k = 0; k < specs.Count; k++)
        {
            var (path, place) = Placement.Split(specs[k]);
            if (!File.Exists(path)) throw new ArgumentException($"join: no mesh {path}");
            if (SamePath(path, output)) throw new ArgumentException($"join: {output} is also an input");
            inputs.Add(new Join.Input(path, place ?? Placement.None, names.Count > 0 ? names[k] : System.IO.Path.GetFileNameWithoutExtension(path)));
        }
        if (inputs.Select(i => i.Part).Distinct().Count() != inputs.Count) throw new ArgumentException("join: two inputs with one part name: give --parts");
        Master.Exists(output, "join", replace);
        var (doc, reports) = Join.Run(inputs, sockets);
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(output));
        if (dir != null) Directory.CreateDirectory(dir);
        // Placed and rounded, two vertices of an input can land on one spot: joined, the inputs' ranges with them.
        var text = KdlWriter.Write(doc);
        var file = WeldFile.Parse(text, output);
        var weld = file.Plan();
        if (weld.Joined > 0)
        {
            var (index, faceIndex) = file.Numbering(weld);
            reports = [.. reports.Select((r, k) =>
            {
                var firstFace = reports.Take(k).Sum(x => x.Faces);
                return r with
                {
                    FirstVertex = index.Take(r.FirstVertex).Count(v => v >= 0), Vertices = index.Skip(r.FirstVertex).Take(r.Vertices).Count(v => v >= 0),
                    Faces = faceIndex.Skip(firstFace).Take(r.Faces).Count(kept => kept),
                };
            })];
            text = file.Write(weld);
            Log.Info($"{weld.Joined} vertices on another's spot joined with it (MeshConvert weld)");
        }
        File.WriteAllText(output, text);
        foreach (var r in reports)
            Log.Info($"{r.Part}: {r.Vertices} vertices, {r.Faces} faces from {r.Path}{(r.Place.IsNone ? "" : $" at {r.Place}")} (vertices {r.FirstVertex}..{r.FirstVertex + r.Vertices - 1})");
        Log.Info($"wrote {System.IO.Path.GetFullPath(output)}");
        Log.Info($"RESULT {Join.Json(output, reports, doc).ToJsonString()}");
        return 0;
    }

    private static bool SamePath(string a, string b) => string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
