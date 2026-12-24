//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `<level>.lighting`, the baked light of the .level beside it (docs/BakedLight.md "The
//  `.lighting` file"): a source file like the level itself, written by the bake and packed by the import.
//
//  It holds the layers (BakeResult), not colours: the level's sky, sun and lamp settings apply to
//  it afterwards. Each piece's texels are under that piece's key (its shape and place), so a file
//  still lights every piece that did not change since: Fit gives a level's charts their light, from
//  the file where the key is there and from the file's probes where it is not (a piece moved or
//  added since), and says how many of each.
//
//  Values are display values in 1/1024, in luma and two colour differences, each less what its
//  left, upper and upper left neighbours say it should be: smooth light leaves mostly zeros,
//  which Brotli packs. The same bake writes the same bytes. The last 32 are the SHA-256 of all
//  before them: Brotli alone decodes a damaged file into other light without a word.
//

using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;

namespace NoZ.Editor.Graphics3D;

// Unreadable: there is a file, but no lighting file (a Git LFS pointer, damaged, another format).
public enum LevelBakeState { Missing, Unreadable, Stale, Current }

public sealed class LevelBakeFile
{
    public const string Extension = ".lighting";
    public const uint Magic = 0x4B425A4E;       // NZBK
    public const int FormatVersion = 2;
    private const float Steps = 1024f;
    private const int ProbeBytes = 1 + 3 * 2 + 4 + BakeProbes.DepthSize * BakeProbes.DepthSize + 3 * 6 * 3 * 2;       // in the file
    private const int HashSize = SHA256.HashSizeInBytes;

    public sealed class Piece
    {
        public ulong Key;
        public string Name = "";
        public byte[] Levels = [];
        public (int Width, int Height)[] Sizes = [];
        public int FirstTexel;
    }

    public int BakerVersion;
    public byte[] Key = [];
    public float Texel;
    public bool IsDraft;        // BakeSettings.IsDraft: for looking at, not for keeping
    public Piece[] Pieces = [];
    public Vector3[] Sky = [], Sun = [], Lamp = [];
    public uint[] Mask = [];
    public (Vector3 Position, int Channel)[] Lamps = [];
    public BakeProbes Probes = new();

    // ch1_x.level: ch1_x.lighting beside it.
    public static string PathFor(string level) => Path.ChangeExtension(level, Extension);

    public LevelBakeState StateFor(BakeScene scene) =>
        BakerVersion == LightBaker.Version && Key.AsSpan().SequenceEqual(scene.Key) ? LevelBakeState.Current : LevelBakeState.Stale;

    // ---- writing ----

    public static long Write(Stream stream, BakeScene scene, BakeResult result)
    {
        var file = new MemoryStream();
        using var w = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(FormatVersion);
        w.Write(LightBaker.Version);
        w.Write((byte)scene.Key.Length);
        w.Write(scene.Key);
        w.Write(result.Settings.Texel);
        w.Write(result.Settings.IsDraft);

        Section(w, b =>
        {
            b.Write(scene.Lamps.Length);
            for (var l = 0; l < scene.Lamps.Length; l++)
            {
                WriteVector(b, scene.Lamps[l].Position);
                b.Write((sbyte)result.LampChannel[l]);
            }
            b.Write(scene.Instances.Length);
            var c = 0;
            for (var i = 0; i < scene.Instances.Length; i++)
            {
                var first = c;
                while (c < result.Charts.Charts.Length && result.Charts.Charts[c].Instance == i) c++;
                b.Write(scene.Instances[i].Key);
                b.Write(scene.Instances[i].Name);
                b.Write7BitEncodedInt(c - first);
                for (var k = first; k < c; k++)
                {
                    var chart = result.Charts.Charts[k];
                    b.Write(chart.Level);
                    b.Write7BitEncodedInt(chart.Width);
                    b.Write7BitEncodedInt(chart.Height);
                }
            }
        });
        Layer(w, result.Charts, result.Sky);
        Layer(w, result.Charts, result.Sun);
        Layer(w, result.Charts, result.Lamp);
        Section(w, b =>
        {
            for (var k = 0; k < 4; k++)
                foreach (var chart in result.Charts.Charts)
                {
                    byte last = 255;
                    for (var i = chart.FirstTexel; i < chart.FirstTexel + chart.Width * chart.Height; i++)
                    {
                        var v = result.Charts.TexelTriangle[i] >= 0 ? (byte)(result.Mask[i] >> (k * 8)) : last;
                        b.Write((byte)(v - last));
                        last = v;
                    }
                }
        });

        var p = result.Probes;
        Section(w, b =>
        {
            WriteVector(b, p.Origin);
            b.Write(p.Spacing);
            b.Write(p.X);
            b.Write(p.Y);
            b.Write(p.Z);
            foreach (var v in p.Valid) b.Write(v);
            for (var k = 0; k < 3; k++)
                foreach (var o in p.Offset) b.Write((short)MathF.Round(o[k] * 1000f));
            for (var k = 0; k < 4; k++)
                foreach (var m in p.Mask) b.Write((byte)(m >> (k * 8)));
            for (var k = 0; k < BakeProbes.DepthSize * BakeProbes.DepthSize; k++)
                for (var i = 0; i < p.Count; i++) b.Write(p.Depth[i * BakeProbes.DepthSize * BakeProbes.DepthSize + k]);
            foreach (var layer in (Vector3[][])[p.Sky, p.Sun, p.Lamp])
                for (var side = 0; side < 6; side++)
                    for (var k = 0; k < 3; k++)
                    {
                        var last = 0;
                        for (var i = 0; i < p.Count; i++)
                        {
                            var v = Quantise(BakeScene.Display(layer[i * 6 + side][k]));
                            b.Write((short)(v - last));
                            last = v;
                        }
                    }
        });
        w.Flush();
        w.Write(SHA256.HashData(file.GetBuffer().AsSpan(0, (int)file.Length)));
        w.Flush();
        stream.Write(file.GetBuffer(), 0, (int)file.Length);
        return file.Length;
    }

    private static int Quantise(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 8f) * Steps);

    private static void WriteVector(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }

    private static Vector3 ReadVector(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    private static void Section(BinaryWriter w, Action<BinaryWriter> fill)
    {
        var raw = new MemoryStream();
        using (var b = new BinaryWriter(raw, System.Text.Encoding.UTF8, leaveOpen: true)) fill(b);
        var packed = new MemoryStream();
        using (var brotli = new BrotliStream(packed, new BrotliCompressionOptions { Quality = 9 }, leaveOpen: true))
            brotli.Write(raw.GetBuffer(), 0, (int)raw.Length);
        w.Write((int)raw.Length);
        w.Write((int)packed.Length);
        w.Write(packed.GetBuffer(), 0, (int)packed.Length);
    }

    // A section, of at most max bytes.
    private static BinaryReader Open(BinaryReader r, long max)
    {
        int length = r.ReadInt32(), packedLength = r.ReadInt32();
        if (length < 0 || length > max || packedLength < 0 || packedLength > r.BaseStream.Length - r.BaseStream.Position)
            throw new InvalidDataException($"a section of {length} bytes in {packedLength}");
        var raw = new byte[length];
        var packed = r.ReadBytes(packedLength);
        using var brotli = new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress);
        brotli.ReadExactly(raw);
        return new BinaryReader(new MemoryStream(raw), System.Text.Encoding.UTF8);
    }

    // Three channels (luma, orange, green differences), each a plane of low bytes and one of high.
    private static void Layer(BinaryWriter w, BakeCharts charts, Vector3[] layer)
    {
        var count = charts.TexelCount;
        var value = new int[3][];
        for (var k = 0; k < 3; k++) value[k] = new int[count];
        Parallel.For(0, (count + 4095) / 4096, block =>
        {
            for (var i = block * 4096; i < Math.Min(count, (block + 1) * 4096); i++)
            {
                if (charts.TexelTriangle[i] < 0) continue;
                int r = Quantise(BakeScene.Display(layer[i].X)), g = Quantise(BakeScene.Display(layer[i].Y)), b = Quantise(BakeScene.Display(layer[i].Z));
                var co = r - b;
                var t = b + (co >> 1);
                var cg = g - t;
                value[0][i] = t + (cg >> 1);
                value[1][i] = co;
                value[2][i] = cg;
            }
        });
        Section(w, s =>
        {
            for (var k = 0; k < 3; k++)
            {
                var v = value[k];
                var low = new byte[count];
                var high = new byte[count];
                foreach (var chart in charts.Charts)
                    for (var y = 0; y < chart.Height; y++)
                        for (var x = 0; x < chart.Width; x++)
                        {
                            var i = chart.FirstTexel + y * chart.Width + x;
                            var guess = Guess(v, i, x, y, chart.Width);
                            var d = 0;
                            if (charts.TexelTriangle[i] >= 0) d = v[i] - guess;
                            else v[i] = guess;
                            var z = (uint)((d << 1) ^ (d >> 31));
                            low[i] = (byte)z;
                            high[i] = (byte)(z >> 8);
                        }
                s.Write(low);
                s.Write(high);
            }
        });
    }

    private static int Guess(int[] v, int i, int x, int y, int width)
    {
        if (x == 0) return y == 0 ? 0 : v[i - width];
        if (y == 0) return v[i - 1];
        int a = v[i - 1], b = v[i - width], c = v[i - width - 1];
        return c >= Math.Max(a, b) ? Math.Min(a, b) : c <= Math.Min(a, b) ? Math.Max(a, b) : a + b - c;
    }

    // ---- reading ----

    // null: no file. Anything that isn't one, or is damaged: InvalidDataException.
    public static LevelBakeFile? Load(string level, string? path = null)
    {
        path ??= PathFor(level);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static LevelBakeFile Read(Stream stream)
    {
        var bytes = new byte[stream.Length - stream.Position];
        stream.ReadExactly(bytes);
        if (bytes.Length < 8 || BitConverter.ToUInt32(bytes) != Magic)
            throw new InvalidDataException("not a lighting file (a Git LFS pointer in its place? `git lfs pull` fetches the real one)");
        var format = BitConverter.ToInt32(bytes, 4);
        if (format != FormatVersion) throw new InvalidDataException($"a lighting file of format {format}, not {FormatVersion}: bake again");
        var length = bytes.Length - HashSize;
        if (length < 8 || !SHA256.HashData(bytes.AsSpan(0, length)).AsSpan().SequenceEqual(bytes.AsSpan(length)))
            throw new InvalidDataException("a damaged lighting file (cut short or changed): take it from git again, or bake again");
        try
        {
            return Read(new BinaryReader(new MemoryStream(bytes, 8, length - 8), System.Text.Encoding.UTF8));
        }
        catch (Exception e)     // whatever its numbers led to: it is no lighting file
        {
            throw new InvalidDataException($"a damaged lighting file ({e.Message}): bake again", e);
        }
    }

    // A count of things of at least `each` bytes: they must be there.
    private static int Count(BinaryReader r, int count, int each) =>
        count >= 0 && (long)count * each <= r.BaseStream.Length - r.BaseStream.Position ? count : throw new InvalidDataException($"a count of {count}");

    private static LevelBakeFile Read(BinaryReader r)
    {
        var file = new LevelBakeFile { BakerVersion = r.ReadInt32() };
        file.Key = r.ReadBytes(r.ReadByte());
        file.Texel = r.ReadSingle();
        if (!(file.Texel is >= 0.001f and <= 100f)) throw new InvalidDataException($"texels of {file.Texel} m");
        file.IsDraft = r.ReadBoolean();

        const long maxTexels = (long)LevelBakedLight.MaxSide * LevelBakedLight.MaxSide;
        using (var b = Open(r, 1 << 28))
        {
            file.Lamps = new (Vector3, int)[Count(b, b.ReadInt32(), 13)];
            for (var l = 0; l < file.Lamps.Length; l++)
            {
                file.Lamps[l] = (ReadVector(b), b.ReadSByte());
                if (file.Lamps[l].Channel is < -1 or > 3) throw new InvalidDataException($"lamp channel {file.Lamps[l].Channel}");
            }
            file.Pieces = new Piece[Count(b, b.ReadInt32(), 10)];
            var texel = 0;
            for (var i = 0; i < file.Pieces.Length; i++)
            {
                var piece = new Piece { Key = b.ReadUInt64(), Name = b.ReadString(), FirstTexel = texel };
                var charts = Count(b, b.Read7BitEncodedInt(), 3);
                piece.Levels = new byte[charts];
                piece.Sizes = new (int, int)[charts];
                for (var c = 0; c < charts; c++)
                {
                    piece.Levels[c] = b.ReadByte();
                    var (width, height) = piece.Sizes[c] = (b.Read7BitEncodedInt(), b.Read7BitEncodedInt());
                    if (piece.Levels[c] > 30 || width is < 1 or > LevelBakedLight.MaxSide || height is < 1 or > LevelBakedLight.MaxSide || texel + (long)width * height > maxTexels)
                        throw new InvalidDataException($"a chart of {width} x {height} texels, level {piece.Levels[c]}");
                    texel += width * height;
                }
                file.Pieces[i] = piece;
            }
            file.Mask = new uint[texel];
        }
        file.Sky = ReadLayer(r, file);
        file.Sun = ReadLayer(r, file);
        file.Lamp = ReadLayer(r, file);
        using (var b = Open(r, file.Mask.Length * 4L))
        {
            var bytes = b.ReadBytes(file.Mask.Length * 4);
            var at = 0;
            for (var k = 0; k < 4; k++)
                foreach (var piece in file.Pieces)
                {
                    var i = piece.FirstTexel;
                    foreach (var (width, height) in piece.Sizes)
                    {
                        byte last = 255;
                        for (var n = 0; n < width * height; n++)
                        {
                            last += bytes[at++];
                            file.Mask[i++] |= (uint)last << (k * 8);
                        }
                    }
                }
        }
        using (var b = Open(r, 1 << 28))
        {
            var p = new BakeProbes { Origin = ReadVector(b), Spacing = b.ReadSingle(), X = b.ReadInt32(), Y = b.ReadInt32(), Z = b.ReadInt32() };
            if (LevelBakedLight.ProbesProblem(p.X, p.Y, p.Z, p.Spacing) is { } problem) throw new InvalidDataException(problem);
            Count(b, p.Count, ProbeBytes);
            p.Allocate();
            for (var i = 0; i < p.Count; i++) p.Valid[i] = b.ReadBoolean();
            for (var k = 0; k < 3; k++)
                for (var i = 0; i < p.Count; i++) p.Offset[i][k] = b.ReadInt16() / 1000f;
            for (var k = 0; k < 4; k++)
                for (var i = 0; i < p.Count; i++) p.Mask[i] |= (uint)b.ReadByte() << (k * 8);
            for (var k = 0; k < BakeProbes.DepthSize * BakeProbes.DepthSize; k++)
                for (var i = 0; i < p.Count; i++) p.Depth[i * BakeProbes.DepthSize * BakeProbes.DepthSize + k] = b.ReadByte();
            foreach (var layer in (Vector3[][])[p.Sky, p.Sun, p.Lamp])
                for (var side = 0; side < 6; side++)
                    for (var k = 0; k < 3; k++)
                    {
                        var last = 0;
                        for (var i = 0; i < p.Count; i++)
                        {
                            last += b.ReadInt16();
                            layer[i * 6 + side][k] = BakeScene.Linear(last / Steps);
                        }
                    }
            file.Probes = p;
        }
        return file;
    }

    private static Vector3[] ReadLayer(BinaryReader r, LevelBakeFile file)
    {
        var count = file.Mask.Length;
        var value = new int[3][];
        using (var b = Open(r, count * 6L))
            for (var k = 0; k < 3; k++)
            {
                var low = b.ReadBytes(count);
                var high = b.ReadBytes(count);
                var v = value[k] = new int[count];
                var i = 0;
                foreach (var piece in file.Pieces)
                    foreach (var (width, height) in piece.Sizes)
                        for (var y = 0; y < height; y++)
                            for (var x = 0; x < width; x++, i++)
                            {
                                var z = (uint)(low[i] | high[i] << 8);
                                v[i] = Guess(v, i, x, y, width) + ((int)(z >> 1) ^ -(int)(z & 1));
                            }
            }
        var linear = new float[(int)(8 * Steps) + 1];
        for (var i = 0; i < linear.Length; i++) linear[i] = BakeScene.Linear(i / Steps);
        var layer = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            int co = value[1][i], cg = value[2][i];
            var t = value[0][i] - (cg >> 1);
            int g = cg + t, b = t - (co >> 1), red = b + co;
            layer[i] = new Vector3(linear[Math.Clamp(red, 0, linear.Length - 1)], linear[Math.Clamp(g, 0, linear.Length - 1)], linear[Math.Clamp(b, 0, linear.Length - 1)]);
        }
        return layer;
    }

    // ---- a level lit by it ----

    public sealed class Fitted
    {
        public required BakeCharts Charts;
        public Vector3[] Sky = [], Sun = [], Lamp = [];
        public uint[] Mask = [];
        public int[] LampChannel = [];
        public LevelBakeState State;
        public List<string> Plain = [];     // pieces lit from the probes: moved or new since the bake
        public int Gone;                    // pieces the bake has that the level no longer does

        public BakedLight Light(BakeProbes probes, BakeLook look) => BakedLight.Make(Charts, Sky, Sun, Lamp, Mask, probes, LampChannel, look);
    }

    // anyBaker: another baker's light is taken as it is (LevelBakeCompare), not as stale.
    public Fitted Fit(BakeScene scene, CancellationToken token = default, bool anyBaker = false)
    {
        var byKey = new Dictionary<ulong, Piece>();
        foreach (var piece in Pieces) byKey.TryAdd(piece.Key, piece);
        var usable = anyBaker || BakerVersion == LightBaker.Version;
        var charts = BakeCharts.Build(scene, Texel, token, i => usable && byKey.TryGetValue(scene.Instances[i].Key, out var piece) ? piece.Levels : null, all: true);
        var count = charts.TexelCount;
        var result = new Fitted
        {
            Charts = charts, State = StateFor(scene), Sky = new Vector3[count], Sun = new Vector3[count], Lamp = new Vector3[count], Mask = new uint[count],
            // A lamp moved or added since shines as it does without a bake: through walls.
            LampChannel = scene.Lamps.Select(l =>
            {
                foreach (var (position, channel) in Lamps)
                    if (Vector3.DistanceSquared(position, l.Position) < 1e-4f) return channel;
                return -1;
            }).ToArray(),
        };
        Array.Fill(result.Mask, uint.MaxValue);
        var used = new HashSet<ulong>();
        Vector3[]? point = null, normal = null;
        for (int i = 0, c = 0; i < scene.Instances.Length; i++)
        {
            var first = c;
            while (c < charts.Charts.Length && charts.Charts[c].Instance == i) c++;
            var texels = scene.Instances[i].Receive == BakeReceive.Texels;
            if (texels && usable && byKey.TryGetValue(scene.Instances[i].Key, out var piece) && Same(piece, charts.Charts.AsSpan(first, c - first)))
            {
                used.Add(piece.Key);
                if (c == first) continue;
                int from = piece.FirstTexel, to = charts.Charts[first].FirstTexel;
                var length = charts.Charts[c - 1].FirstTexel + charts.Charts[c - 1].Width * charts.Charts[c - 1].Height - to;
                Array.Copy(Sky, from, result.Sky, to, length);
                Array.Copy(Sun, from, result.Sun, to, length);
                Array.Copy(Lamp, from, result.Lamp, to, length);
                Array.Copy(Mask, from, result.Mask, to, length);
                continue;
            }
            if (texels) result.Plain.Add(scene.Instances[i].Name);       // cloth always is
            point ??= new Vector3[count];
            normal ??= new Vector3[count];
            for (var k = first; k < c; k++)
            {
                LightBaker.PlaceFlat(scene, charts, charts.Charts[k], point, normal);
                LightBaker.FillFromProbes(charts, charts.Charts[k], Probes, point, normal, result.Sky, result.Sun, result.Lamp, result.Mask);
            }
        }
        result.Gone = byKey.Keys.Count(k => !used.Contains(k));
        return result;
    }

    private static bool Same(Piece piece, ReadOnlySpan<BakeChart> charts)
    {
        if (piece.Sizes.Length != charts.Length) return false;
        for (var i = 0; i < charts.Length; i++)
            if (piece.Sizes[i] != (charts[i].Width, charts[i].Height)) return false;
        return true;
    }
}
