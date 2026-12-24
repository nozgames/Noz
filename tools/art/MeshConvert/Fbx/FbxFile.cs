//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MeshConvert.Fbx;

// One record of an FBX file: a name, its values in the order written, and the records
// inside it. A value is one of short, bool, int, float, double, long, string, byte[]
// (the file's types Y C I F D L S R) or an array of float, double, long, int or bool
// (f d l i b).
public sealed class FbxRecord
{
    public string Name = "";
    public List<object> Values = [];
    public List<FbxRecord> Children = [];

    // The first record inside this one of a name, or null.
    public FbxRecord? Child(string name)
    {
        foreach (var child in Children)
            if (child.Name == name) return child;

        return null;
    }

    public IEnumerable<FbxRecord> All(string name) => Children.Where(child => child.Name == name);

    // A value as a whole number, a number or a text, whichever of the file's types it was
    // written as; `otherwise` where there is none at that place or it is not of the kind.
    public long Whole(int at, long otherwise = 0) => at >= Values.Count ? otherwise : Values[at] switch
    {
        long value => value,
        int value => value,
        short value => value,
        bool value => value ? 1 : 0,
        double value => (long)value,
        float value => (long)value,
        _ => otherwise
    };

    public double Number(int at, double otherwise = 0) => at >= Values.Count ? otherwise : Values[at] switch
    {
        double value => value,
        float value => value,
        long value => value,
        int value => value,
        short value => value,
        bool value => value ? 1 : 0,
        _ => otherwise
    };

    public string Text(int at, string otherwise = "") => at < Values.Count && Values[at] is string text ? text : otherwise;

    // The one array a record such as Vertices or PolygonVertexIndex holds, as numbers or
    // whole numbers whatever it was written as. Null where the record has no array.
    public double[]? Numbers() => Values.Count == 0 ? null : Values[0] switch
    {
        double[] values => values,
        float[] values => Array.ConvertAll(values, value => (double)value),
        int[] values => Array.ConvertAll(values, value => (double)value),
        long[] values => Array.ConvertAll(values, value => (double)value),
        _ => null
    };

    public int[]? Wholes() => Values.Count == 0 ? null : Values[0] switch
    {
        int[] values => values,
        long[] values => Array.ConvertAll(values, value => (int)value),
        bool[] values => Array.ConvertAll(values, value => value ? 1 : 0),
        _ => null
    };

    // An object's id, name and class. An object's record is (id, "name\0\x01Class", "kind"):
    // the name is what is before the two bytes, the class what is after.
    public long Id => Whole(0);
    public string ObjectName => Split(Text(1)).Name;
    public string ObjectClass => Split(Text(1)).Class;
    public string Kind => Text(2);

    public static (string Name, string Class) Split(string written)
    {
        var at = written.IndexOf("\0\u0001", StringComparison.Ordinal);
        return at < 0 ? (written, "") : (written[..at], written[(at + 2)..]);
    }

    // A property of the record's Properties70 by its name: its `P` record, whose values
    // are (name, type, label, flags, value...), so the value starts at 4. Null where the
    // record does not say it; the file's own default for the object's class is
    // FbxFile.Property.
    public FbxRecord? Property(string name)
    {
        if (Child("Properties70") is not { } properties) return null;

        foreach (var property in properties.Children)
            if (property.Name == "P" && property.Text(0) == name) return property;

        return null;
    }

    public override string ToString() => $"{Name} ({Values.Count} values, {Children.Count} records)";
}

// A link of the file's Connections: `Child` is connected to `Parent` (an object to an
// object, "OO"), or to the property `Property` of it ("OP"). An id of 0 is the scene's root.
public readonly record struct FbxLink(long Child, long Parent, string Property);

// A binary FBX file as its tree of records, and no more: what the records mean is
// FbxImporter's. Versions 6.0 to 7.4 keep a record's offsets in 32 bits, 7.5 and later in 64.
//
//   file      "Kaydara FBX Binary  \0" 0x1A 0x00, the version (7400 for 7.4), then records
//             to a null record, then a footer nothing here reads
//   record    where it ends in the file, how many values, how many bytes the values take,
//             the name (a byte of length, then the bytes), the values, then the records
//             inside it up to a null record (one whose every field is zero)
//   value     a byte of type, then: Y int16, C a byte that is 0 or 1 (in version 6 a letter),
//             I int32, F float32,
//             D float64, L int64; S and R a length in 32 bits and so many bytes (text,
//             raw); f d l i b an array: how many, an encoding, how many bytes, and the
//             bytes, which are the numbers themselves (encoding 0) or zlib of them (1)
//
// An ASCII file is read into the same tree (FbxFile.Ascii.cs). A file of version 6, binary or
// ASCII, is then turned into the records version 7 has for the same scene (AsVersion7).
public sealed partial class FbxFile
{
    private const string Magic = "Kaydara FBX Binary  ";

    public int Version;

    // The records at the top of the file, as the children of a record with no name.
    public FbxRecord Root = new();

    public static FbxFile Read(string path) => Read(File.ReadAllBytes(path));

    public static FbxFile Read(byte[] data)
    {
        if (data.Length < 27 || Encoding.ASCII.GetString(data, 0, Magic.Length) != Magic)
        {
            // An ASCII file starts with a comment ("; FBX 7.4.0 project file") or a record.
            var start = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 64)).TrimStart('﻿', ' ', '\t', '\r', '\n');
            if (start.StartsWith(';') || start.StartsWith("FBXHeaderExtension", StringComparison.Ordinal)) return ReadAscii(data);

            throw new InvalidDataException("is not an FBX file (it does not start with 'Kaydara FBX Binary', nor as an ASCII one does)");
        }

        var file = new FbxFile { Version = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(23)) };
        if (file.Version < 6000)
            throw new InvalidDataException($"is an FBX file of version {(file.Version / 1000).ToString(CultureInfo.InvariantCulture)}.{(file.Version % 1000 / 100).ToString(CultureInfo.InvariantCulture)}, and this reads 6.0 and later");

        var at = 27;
        var wide = file.Version >= 7500;
        while (at < data.Length && ReadRecord(data, ref at, wide, file.Version < 7000, data.Length) is { } record) file.Root.Children.Add(record);
        if (file.Version < 7000)
        {
            ClassFirst(file.Root);
            AsVersion7(file);
        }

        return file;
    }

    // A binary file of version 6 writes a name as version 7 does ("Name\0\x01Class"), where
    // an ASCII one writes "Class::Name", which is what its turning into version 7 reads
    // (AsVersion7): the names as an ASCII file has them, all through the file.
    private static void ClassFirst(FbxRecord record)
    {
        for (var i = 0; i < record.Values.Count; i++)
            if (record.Values[i] is string written && written.Contains("\0\u0001", StringComparison.Ordinal))
            {
                var (name, objectClass) = FbxRecord.Split(written);
                record.Values[i] = $"{objectClass}::{name}";
            }

        foreach (var child in record.Children) ClassFirst(child);
    }

    // The record at `at`, which is left after it; null for the null record that ends a list.
    private static FbxRecord? ReadRecord(byte[] data, ref int at, bool wide, bool letters, int limit)
    {
        var head = wide ? 25 : 13;
        if (at + head > limit) throw new InvalidDataException($"is cut short: a record starts at byte {at} and the file has no room for it");

        long end, count, length;
        if (wide)
        {
            end = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at));
            count = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at + 8));
            length = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at + 16));
        }
        else
        {
            end = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4));
            length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8));
        }

        var nameLength = data[at + head - 1];
        if (end == 0)
        {
            at += head;
            return null;
        }

        if (end > limit || end < at + head + nameLength + length)
            throw new InvalidDataException($"does not read: the record at byte {at} says it ends at {end}, which cannot be");

        var record = new FbxRecord { Name = Encoding.UTF8.GetString(data, at + head, nameLength) };
        at += head + nameLength;

        var valuesEnd = at + (int)length;
        for (var i = 0; i < count; i++) record.Values.Add(ReadValue(data, ref at, letters, valuesEnd));
        at = valuesEnd;

        // What is left of the record is the records inside it and the null record after them.
        while (at < end)
        {
            if (ReadRecord(data, ref at, wide, letters, (int)end) is not { } child) break;

            record.Children.Add(child);
        }

        at = (int)end;
        return record;
    }

    private static object ReadValue(byte[] data, ref int at, bool letters, int limit)
    {
        void Need(int bytes, int from)
        {
            if (from + bytes > limit) throw new InvalidDataException($"is cut short: a value at byte {from} runs past the end of its record");
        }

        Need(1, at);
        var type = (char)data[at++];
        switch (type)
        {
            case 'Y': Need(2, at); at += 2; return BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at - 2));
            // (In version 6 a C is a letter, as an ASCII file's bare word is: T, Y, F, N a bool,
            // any other a key's kind or the like, L C U a n; in 7 a bool.)
            case 'C':
                Need(1, at);
                at += 1;
                if (!letters) return data[at - 1] != 0;
                return (char)data[at - 1] switch { 'T' or 'Y' => true, 'F' or 'N' => false, var letter => letter.ToString() };
            case 'I': Need(4, at); at += 4; return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at - 4));
            case 'F': Need(4, at); at += 4; return BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at - 4));
            case 'D': Need(8, at); at += 8; return BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(at - 8));
            case 'L': Need(8, at); at += 8; return BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(at - 8));

            case 'S' or 'R':
            {
                Need(4, at);
                var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
                at += 4;
                Need(length, at);
                at += length;
                return type == 'S' ? Encoding.UTF8.GetString(data, at - length, length) : data.AsSpan(at - length, length).ToArray();
            }

            case 'f' or 'd' or 'l' or 'i' or 'b':
            {
                Need(12, at);
                var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
                var encoding = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4));
                var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8));
                at += 12;
                Need(length, at);

                var size = type switch { 'f' or 'i' => 4, 'd' or 'l' => 8, _ => 1 };
                var bytes = new byte[count * size];
                if (encoding == 0)
                {
                    if (length != bytes.Length) throw new InvalidDataException($"does not read: an array of {count} '{type}' at byte {at} is {length} bytes");

                    data.AsSpan(at, length).CopyTo(bytes);
                }
                else if (encoding == 1)
                {
                    using var packed = new ZLibStream(new MemoryStream(data, at, length), CompressionMode.Decompress);
                    packed.ReadExactly(bytes);
                }
                else
                {
                    throw new InvalidDataException($"has an array in encoding {encoding} at byte {at}, and this knows 0 (plain) and 1 (zlib)");
                }

                at += length;
                switch (type)
                {
                    case 'f':
                    {
                        var values = new float[count];
                        for (var i = 0; i < count; i++) values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * 4));
                        return values;
                    }

                    case 'd':
                    {
                        var values = new double[count];
                        for (var i = 0; i < count; i++) values[i] = BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(i * 8));
                        return values;
                    }

                    case 'l':
                    {
                        var values = new long[count];
                        for (var i = 0; i < count; i++) values[i] = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(i * 8));
                        return values;
                    }

                    case 'i':
                    {
                        var values = new int[count];
                        for (var i = 0; i < count; i++) values[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * 4));
                        return values;
                    }

                    default:
                        return Array.ConvertAll(bytes, value => value != 0);
                }
            }

            default:
                throw new InvalidDataException($"has a value of type '{type}' at byte {at - 1}, which this does not know");
        }
    }

    // ---- what the records are, as far as finding one goes ----

    // The objects of the file (the records inside Objects), by id and in the file's order.
    public IReadOnlyList<FbxRecord> Objects => _objects ??= Root.Child("Objects")?.Children ?? [];

    public FbxRecord? Object(long id)
    {
        if (_byId == null)
        {
            _byId = [];
            foreach (var made in Objects) _byId.TryAdd(made.Id, made);
        }

        return _byId.GetValueOrDefault(id);
    }

    // The links of Connections, in the file's order.
    public IReadOnlyList<FbxLink> Links
    {
        get
        {
            if (_links != null) return _links;

            _links = [];
            foreach (var link in Root.Child("Connections")?.All("C") ?? [])
            {
                var kind = link.Text(0);
                if (kind == "OO") _links.Add(new FbxLink(link.Whole(1), link.Whole(2), ""));
                else if (kind == "OP") _links.Add(new FbxLink(link.Whole(1), link.Whole(2), link.Text(3)));
            }

            return _links;
        }
    }

    // What is connected to an object (its children: a node's nodes, its geometry, its
    // materials; a geometry's deformers), in the order the file connects them, and what an
    // object is connected to.
    public IReadOnlyList<FbxLink> Under(long id)
    {
        if (_under == null)
        {
            _under = [];
            foreach (var link in Links)
            {
                if (!_under.TryGetValue(link.Parent, out var list)) _under[link.Parent] = list = [];
                list.Add(link);
            }
        }

        return _under.TryGetValue(id, out var found) ? found : [];
    }

    public IReadOnlyList<FbxLink> Over(long id)
    {
        if (_over == null)
        {
            _over = [];
            foreach (var link in Links)
            {
                if (!_over.TryGetValue(link.Child, out var list)) _over[link.Child] = list = [];
                list.Add(link);
            }
        }

        return _over.TryGetValue(id, out var found) ? found : [];
    }

    // A property of an object: the object's own where it says it, or else what the file's
    // Definitions give every object of that kind (the PropertyTemplate of its ObjectType,
    // which is the object's record name: Model, Geometry, Material). Null where neither says.
    public FbxRecord? Property(FbxRecord made, string name)
    {
        if (made.Property(name) is { } own) return own;

        if (_templates == null)
        {
            _templates = [];
            foreach (var type in Root.Child("Definitions")?.All("ObjectType") ?? [])
                if (type.Child("PropertyTemplate") is { } template) _templates.TryAdd(type.Text(0), template);
        }

        return _templates.TryGetValue(made.Name, out var defaults) ? defaults.Property(name) : null;
    }

    // A property's numbers (a vector's three, a number's one) and whole number.
    public double[] Vector(FbxRecord made, string name, double x, double y, double z) =>
        Property(made, name) is { Values.Count: >= 7 } property ? [property.Number(4), property.Number(5), property.Number(6)] : [x, y, z];

    public double Number(FbxRecord made, string name, double otherwise) => Property(made, name) is { Values.Count: >= 5 } property ? property.Number(4, otherwise) : otherwise;

    public long Whole(FbxRecord made, string name, long otherwise) => Property(made, name) is { Values.Count: >= 5 } property ? property.Whole(4, otherwise) : otherwise;

    // The file's GlobalSettings, which has the axes and the unit as properties.
    public FbxRecord? Settings => Root.Child("GlobalSettings");

    private IReadOnlyList<FbxRecord>? _objects;
    private Dictionary<long, FbxRecord>? _byId;
    private List<FbxLink>? _links;
    private Dictionary<long, List<FbxLink>>? _under, _over;
    private Dictionary<string, FbxRecord>? _templates;
}
