//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using System.Text;

namespace MeshConvert.Fbx;

// An ASCII FBX file, read into the same tree of records a binary one is (FbxFile), so that
// what the records mean is FbxImporter's whichever form the file is in. Versions 7.0 and later:
//
//   comment   `;` to the end of the line
//   record    `Name: value, value, ...` and, where it has records inside it, `{ ... }`; a
//             value list goes on across lines after a comma
//   value     a number (a whole number unless it has a point or an exponent), a text in
//             double quotes (`&quot;` for a quote), a bare word (T, Y, F, N: a bool), or an
//             array, `*count { a: v, v, ... }`
//
// What differs from a binary file of the same scene is undone here: an object's name is
// written "Class::Name" where a binary file writes "Name\0\x01Class", and an array is of
// whole numbers (long) or numbers (double), which the records' readers take as either.
public sealed partial class FbxFile
{
    private static FbxFile ReadAscii(byte[] data)
    {
        var reader = new AsciiReader(Encoding.UTF8.GetString(data));
        var file = new FbxFile();
        reader.Records(file.Root, top: true);

        var version = file.Root.Child("FBXHeaderExtension")?.Child("FBXVersion")?.Whole(0) ?? 0;
        if (version < 6000)
            throw new InvalidDataException($"is an ASCII FBX file of version {(version / 1000).ToString(CultureInfo.InvariantCulture)}.{(version % 1000 / 100).ToString(CultureInfo.InvariantCulture)}, and this reads 6.0 and later");

        file.Version = (int)version;
        if (version < 7000)
        {
            AsVersion7(file);
            return file;
        }

        // An object's name as a binary file writes it.
        foreach (var made in file.Root.Child("Objects")?.Children ?? [])
        {
            if (made.Values.Count < 2 || made.Values[1] is not string written) continue;

            var at = written.IndexOf("::", StringComparison.Ordinal);
            if (at >= 0) made.Values[1] = $"{written[(at + 2)..]}\0\u0001{written[..at]}";
        }

        return file;
    }

    // The records of a file of version 6 that are an array in version 7, where version 6
    // writes the numbers as the record's values.
    private static readonly HashSet<string> s_arrays = new(StringComparer.Ordinal)
    {
        "Vertices", "PolygonVertexIndex", "Edges", "Normals", "NormalsW", "NormalsIndex", "Binormals", "BinormalsIndex", "Tangents", "TangentsIndex",
        "UV", "UVIndex", "Materials", "Smoothing", "Colors", "ColorIndex", "TextureId", "Indexes", "Weights", "Transform", "TransformLink", "Matrix"
    };

    // The records of a mesh's model of version 6 that are its geometry's in version 7.
    private static bool OfGeometry(string name) => name is "Vertices" or "PolygonVertexIndex" or "Edges" or "GeometryVersion" or "Layer" || name.StartsWith("LayerElement", StringComparison.Ordinal);

    // A file of version 6 as the same scene is in version 7, as far as FbxImporter reads it:
    //
    //   objects    named "Class::Name", with no id: each is given an id, and its name is
    //              written as version 7 writes it
    //   a mesh     one Model that holds its vertices: a Model, and a Geometry of kind
    //              "Mesh" connected to it, which the vertices and layers go to; the mesh's
    //              skin, connected to the model, is connected to the geometry
    //   a bone     a Model of kind "Limb": "LimbNode"
    //   properties Properties60, `Property: name, type, flags, values`: Properties70,
    //              `P: name, type, label, flags, values`
    //   arrays     the numbers as the record's values: one array
    //   links      Connections' `Connect: "OO", "child's name", "parent's name"`, the
    //              scene's root being "Model::Scene": `C: "OO", child id, parent id`
    //   settings   GlobalSettings, among the objects: at the top; the frame rate, which
    //              Version5's Settings says (`FrameRate: "30"`), as its custom rate
    //   animation  Takes (FbxFile.Takes.cs): each take an AnimationStack of one layer
    private static void AsVersion7(FbxFile file)
    {
        Properties(file.Root);

        var objects = file.Root.Child("Objects") ?? new FbxRecord { Name = "Objects" };
        var ids = new Dictionary<string, long>(StringComparer.Ordinal) { ["Model::Scene"] = 0 };
        var geometryOf = new Dictionary<long, long>();
        var made = new List<FbxRecord>();
        var next = 1_000_000L;
        foreach (var record in objects.Children)
        {
            if (record.Name == "GlobalSettings")
            {
                if (file.Root.Child("GlobalSettings") == null) file.Root.Children.Add(record);
                continue;
            }

            var written = record.Text(0);
            var kind = record.Text(1);
            var at = written.IndexOf("::", StringComparison.Ordinal);
            var (objectClass, name) = at >= 0 ? (written[..at], written[(at + 2)..]) : (record.Name, written);
            var id = next++;
            ids.TryAdd(written, id);

            if (record.Name == "Model" && kind == "Limb") kind = "LimbNode";
            record.Values = [id, $"{name}\0\u0001{objectClass}", kind];
            made.Add(record);

            if (record.Name == "Model" && kind == "Mesh")
            {
                var geometry = new FbxRecord { Name = "Geometry", Values = [next++, $"{name}\0\u0001Geometry", "Mesh"] };
                geometry.Children.AddRange(record.Children.Where(child => OfGeometry(child.Name)));
                record.Children.RemoveAll(child => OfGeometry(child.Name));
                geometryOf[id] = geometry.Id;
                made.Add(geometry);
            }
        }

        objects.Children.Clear();
        objects.Children.AddRange(made);

        FrameRate(file);

        var connections = file.Root.Child("Connections");
        if (connections == null)
        {
            connections = new FbxRecord { Name = "Connections" };
            file.Root.Children.Add(connections);
        }

        var links = new List<FbxRecord>();
        foreach (var link in connections.Children)
        {
            if (link.Name != "Connect" || !ids.TryGetValue(link.Text(1), out var child) || !ids.TryGetValue(link.Text(2), out var parent)) continue;

            // A mesh's skin is its geometry's.
            if (geometryOf.TryGetValue(parent, out var geometry) && file.Object(child) is { Name: "Deformer", Kind: "Skin" }) parent = geometry;

            var kind = link.Text(0);
            links.Add(new FbxRecord { Name = "C", Values = kind == "OP" ? [kind, child, parent, link.Text(3)] : [kind, child, parent] });
        }

        foreach (var (model, geometry) in geometryOf) links.Add(new FbxRecord { Name = "C", Values = ["OO", geometry, model] });

        Takes(file, ids, objects.Children, links, ref next);
        connections.Children.Clear();
        connections.Children.AddRange(links);
        file._objects = null;
        file._byId = null;
    }

    // Properties60 as Properties70, and a record of numbers that is an array in version 7
    // as one, all through the file.
    private static void Properties(FbxRecord record)
    {
        if (record.Name == "Properties60")
        {
            record.Name = "Properties70";
            foreach (var property in record.Children.Where(property => property.Name == "Property"))
            {
                property.Name = "P";
                property.Values.Insert(Math.Min(2, property.Values.Count), "");
            }
        }
        else if (s_arrays.Contains(record.Name) && record.Children.Count == 0 && record.Values.TrueForAll(value => value is long or double))
        {
            record.Values = [AsciiReader.Array(record.Values)];
        }

        foreach (var child in record.Children) Properties(child);
    }

    private sealed class AsciiReader(string text)
    {
        private int _at;

        // The records up to the `}` that closes the one they are in, or to the end.
        public void Records(FbxRecord into, bool top)
        {
            while (true)
            {
                SkipBlank(newlines: true);
                if (_at >= text.Length)
                {
                    if (!top) throw Error("is cut short: a record's `{` is not closed");
                    return;
                }

                if (text[_at] == '}')
                {
                    if (top) throw Error("has a `}` that closes nothing");
                    _at++;
                    return;
                }

                into.Children.Add(Record());
            }
        }

        private FbxRecord Record()
        {
            var start = _at;
            while (_at < text.Length && text[_at] != ':' && !char.IsWhiteSpace(text[_at])) _at++;
            var record = new FbxRecord { Name = text[start.._at] };
            SkipBlank(newlines: false);
            if (_at >= text.Length || text[_at] != ':') throw Error($"has a record ({record.Name}) with no `:` after its name");
            _at++;

            // (The FBX SDK writes a picture a file carries as `Content: ,` and its base64 text
            // on the lines after.)
            SkipBlank(newlines: false);
            if (_at < text.Length && text[_at] == ',')
            {
                _at++;
                SkipBlank(newlines: true);
            }

            // (A file of version 6 may start a record's values on the next line: `Key:`
            // alone, then the numbers. A record's name starts with a letter, a number not.)
            SkipBlank(newlines: false);
            if (_at < text.Length && text[_at] is '\n' or '\r')
            {
                var at = _at;
                while (at < text.Length && text[at] is ' ' or '\t' or '\n' or '\r') at++;
                if (at < text.Length && (char.IsAsciiDigit(text[at]) || text[at] is '-' or '"')) _at = at;
            }

            while (true)
            {
                SkipBlank(newlines: false);

                // (A file of version 6 goes on with a list on the next line, which starts
                // with the comma.)
                if (_at < text.Length && text[_at] is '\n' or '\r' && NextLineStartsWithComma())
                {
                    SkipBlank(newlines: true);
                    _at++;
                    SkipBlank(newlines: true);
                    continue;
                }

                if (_at >= text.Length || text[_at] is '\n' or '\r' or '}') return record;

                if (text[_at] == '{')
                {
                    _at++;
                    Records(record, top: false);
                    return record;
                }

                record.Values.Add(Value());
                SkipBlank(newlines: false);
                if (_at < text.Length && text[_at] == ',')
                {
                    _at++;
                    SkipBlank(newlines: true);
                }
            }
        }

        private object Value()
        {
            var c = text[_at];
            if (c == '"')
            {
                var end = text.IndexOf('"', _at + 1);
                if (end < 0) throw Error("has a text that is not closed");
                var value = text[(_at + 1)..end].Replace("&quot;", "\"", StringComparison.Ordinal);
                _at = end + 1;
                return value;
            }

            if (c == '*')
            {
                // An array: its count, then `{ a: values }`.
                _at++;
                Word();
                SkipBlank(newlines: true);
                if (_at >= text.Length || text[_at] != '{') throw Error("has an array with no `{` after its count");
                _at++;
                var holder = new FbxRecord();
                Records(holder, top: false);
                return Array(holder.Child("a")?.Values ?? []);
            }

            var word = Word();
            if (word.Length == 0) throw Error($"has a value that does not read ('{c}')");

            if (long.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)) return whole;
            if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return number;

            return word switch { "T" or "Y" => true, "F" or "N" => false, _ => word };
        }

        // An array's values as whole numbers where all are, else as numbers.
        public static object Array(List<object> values)
        {
            if (values.TrueForAll(value => value is long)) return values.ConvertAll(value => (long)value).ToArray();

            return values.ConvertAll(value => value switch { long whole => whole, double number => number, bool flag => flag ? 1.0 : 0.0, _ => 0.0 }).ToArray();
        }

        private string Word()
        {
            var start = _at;
            while (_at < text.Length && text[_at] is not (',' or '{' or '}' or ';' or '\n' or '\r' or ' ' or '\t')) _at++;
            return text[start.._at];
        }

        private bool NextLineStartsWithComma()
        {
            var at = _at;
            while (at < text.Length && text[at] is ' ' or '\t' or '\n' or '\r') at++;
            return at < text.Length && text[at] == ',';
        }

        // Spaces and comments, and line ends too where `newlines`.
        private void SkipBlank(bool newlines)
        {
            while (_at < text.Length)
            {
                var c = text[_at];
                if (c == ';')
                {
                    while (_at < text.Length && text[_at] != '\n') _at++;
                    if (!newlines) return;
                }
                else if (c is ' ' or '\t' || newlines && c is '\n' or '\r')
                {
                    _at++;
                }
                else
                {
                    return;
                }
            }
        }

        private InvalidDataException Error(string what)
        {
            var line = 1;
            for (var i = 0; i < Math.Min(_at, text.Length); i++)
                if (text[i] == '\n') line++;

            return new InvalidDataException($"{what}, at line {line.ToString(CultureInfo.InvariantCulture)}");
        }
    }
}
