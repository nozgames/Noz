//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;

namespace MeshConvert.Fbx;

// The animation of an FBX file of version 6 (ASCII or binary) as version 7 has the same, so
// that a model's clips are read from it as from any other (FbxImporter.ReadClips). Version 6
// keeps it apart from the objects, under Takes:
//
//   Take: "name"            a take: version 7's AnimationStack of that name, with one
//                           AnimationLayer
//     LocalTime             its start and its stop, in ticks: the stack's LocalStart and
//                           LocalStop, which a clip Unity makes of the whole take spans
//     Model: "Model::Name"  what the take moves of an object
//       Channel: "Transform" { Channel: "T" | "R" | "S" { Channel: "X" | "Y" | "Z" { ... } } }
//                           the object's Lcl Translation, Lcl Rotation (degrees) or Lcl
//                           Scaling: an AnimationCurveNode on that property, and on it an
//                           AnimationCurve for each part ("d|X")
//         Default           the part's value where it has no key
//         KeyCount, Key     the keys: `time, value, kind` one after another, the time in the
//                           ticks of version 7, then what the kind needs: L (linear) nothing,
//                           C (constant) a letter, U (cubic) its tangents' mode and that
//                           mode's numbers, then the weights' letter: `a n` (auto), `s <out>
//                           <next's in> n` (user's slopes, a value a second), `b ...` (the
//                           same, broken), `t <tension> <continuity> <bias> n` (TCB)
//
// A cubic key is version 7's (flag 0x8), with the slopes the file gives, or for an auto or a
// TCB key the slope through its two neighbours (the first's and the last's: towards the one
// beside it). A curve with a key of a kind this does not read (a cubic key with weights) is
// left out, and the part is as the object has it at rest. A clip is made of a take at its
// frames (FbxImporter.ReadClips): where the keys are on the frames, as every take of the projects
// read so far has them, the slopes do not count.
public sealed partial class FbxFile
{
    // A second in the ticks of a key's time.
    private const double Ticks = 46186158000.0;

    private static void Takes(FbxFile file, Dictionary<string, long> ids, List<FbxRecord> objects, List<FbxRecord> links, ref long next)
    {
        foreach (var take in file.Root.Child("Takes")?.All("Take") ?? [])
        {
            var stack = new FbxRecord { Name = "AnimationStack", Values = [next++, $"{take.Text(0)}\0\u0001AnimStack", ""] };
            if (take.Child("LocalTime") is { Values.Count: >= 2 } span)
            {
                var properties = new FbxRecord { Name = "Properties70" };
                properties.Children.Add(new FbxRecord { Name = "P", Values = ["LocalStart", "KTime", "Time", "", span.Whole(0)] });
                properties.Children.Add(new FbxRecord { Name = "P", Values = ["LocalStop", "KTime", "Time", "", span.Whole(1)] });
                stack.Children.Add(properties);
            }

            var layer = new FbxRecord { Name = "AnimationLayer", Values = [next++, "BaseLayer\0\u0001AnimLayer", ""] };
            objects.Add(stack);
            objects.Add(layer);
            links.Add(new FbxRecord { Name = "C", Values = ["OO", layer.Id, stack.Id] });

            foreach (var model in take.All("Model"))
            {
                if (!ids.TryGetValue(model.Text(0), out var owner)) continue;

                foreach (var channel in model.All("Channel").Where(channel => channel.Text(0) == "Transform").SelectMany(transform => transform.All("Channel")))
                {
                    var property = channel.Text(0) switch { "T" => "Lcl Translation", "R" => "Lcl Rotation", "S" => "Lcl Scaling", _ => null };
                    if (property == null) continue;

                    var node = new FbxRecord { Name = "AnimationCurveNode", Values = [next++, $"{channel.Text(0)}\0\u0001AnimCurveNode", ""] };
                    objects.Add(node);
                    links.Add(new FbxRecord { Name = "C", Values = ["OO", node.Id, layer.Id] });
                    links.Add(new FbxRecord { Name = "C", Values = ["OP", node.Id, owner, property] });

                    foreach (var part in channel.All("Channel"))
                    {
                        if (part.Text(0) is not ("X" or "Y" or "Z") || Curve(part, next) is not { } curve) continue;

                        next++;
                        objects.Add(curve);
                        links.Add(new FbxRecord { Name = "C", Values = ["OP", curve.Id, node.Id, "d|" + part.Text(0)] });
                    }
                }
            }
        }
    }

    // A part's keys as version 7's AnimationCurve: KeyTime, KeyValueFloat, and the kind of
    // each key with its data (KeyAttrFlags and KeyAttrDataFloat, a run of keys of one kind and
    // data kept once, KeyAttrRefCount: 0x4 linear, 0x2 constant, 0x8 cubic with its slope out
    // and the next key's slope in). A part with no key is one key, at the start, of its Default.
    private static FbxRecord? Curve(FbxRecord part, long id)
    {
        var count = (int)(part.Child("KeyCount")?.Whole(0) ?? 0);
        var written = part.Child("Key")?.Values ?? [];
        var times = new List<long>();
        var values = new List<double>();
        var kinds = new List<int>();

        // A cubic key's slopes as the file gives them (out, the next's in), or NaN for one the
        // neighbours give.
        var slopes = new List<(double Out, double In)>();
        var at = 0;
        while (times.Count < count && at + 2 < written.Count)
        {
            if (written[at] is not long time) return null;

            var kind = written[at + 2] as string;
            var (flag, size, slope) = kind switch
            {
                "L" => (0x4, 3, (double.NaN, double.NaN)),
                "C" => (0x2, 4, (double.NaN, double.NaN)),
                "U" => Cubic(written, at + 3),
                _ => (0, 0, (double.NaN, double.NaN))
            };
            if (size == 0) return null;

            times.Add(time);
            values.Add(NumberOf(written[at + 1]));
            kinds.Add(flag);
            slopes.Add(slope);
            at += size;
        }

        if (times.Count == 0)
        {
            times.Add(0);
            values.Add(part.Child("Default")?.Number(0) ?? 0);
            kinds.Add(0x4);
            slopes.Add((double.NaN, double.NaN));
        }

        // The slope through a key's two neighbours, in value a second.
        double Through(int key)
        {
            int before = Math.Max(0, key - 1), after = Math.Min(times.Count - 1, key + 1);
            return after == before ? 0 : (values[after] - values[before]) / ((times[after] - times[before]) / Ticks);
        }

        var flags = new List<long>();
        var data = new List<double>();
        var runs = new List<long>();
        for (var key = 0; key < kinds.Count; key++)
        {
            double[] said = [0, 0, 0, 0];
            if (kinds[key] == 0x8)
            {
                var next = Math.Min(times.Count - 1, key + 1);
                said[0] = double.IsNaN(slopes[key].Out) ? Through(key) : slopes[key].Out;
                said[1] = double.IsNaN(slopes[key].In) ? Through(next) : slopes[key].In;
            }

            if (flags.Count > 0 && flags[^1] == kinds[key] && data.Skip(data.Count - 4).SequenceEqual(said))
            {
                runs[^1]++;
                continue;
            }

            flags.Add(kinds[key]);
            data.AddRange(said);
            runs.Add(1);
        }

        var curve = new FbxRecord { Name = "AnimationCurve", Values = [id, "\0\u0001AnimCurve", ""] };
        curve.Children.Add(new FbxRecord { Name = "KeyTime", Values = [times.ToArray()] });
        curve.Children.Add(new FbxRecord { Name = "KeyValueFloat", Values = [values.ToArray()] });
        curve.Children.Add(new FbxRecord { Name = "KeyAttrFlags", Values = [flags.ToArray()] });
        curve.Children.Add(new FbxRecord { Name = "KeyAttrDataFloat", Values = [data.ToArray()] });
        curve.Children.Add(new FbxRecord { Name = "KeyAttrRefCount", Values = [runs.ToArray()] });
        return curve;
    }

    // What a cubic key says after its kind, from `at`: its flag, how many values the key
    // takes in all, and the slopes the file gives (NaN where the neighbours give them). A
    // size of 0 for a key this does not read (weighted tangents, an unknown mode).
    private static (int Flag, int Size, (double Out, double In) Slopes) Cubic(List<object> written, int at)
    {
        static bool Unweighted(List<object> written, int at) => at < written.Count && written[at] is "n";

        var mode = at < written.Count ? written[at] as string : null;
        return mode switch
        {
            "a" when Unweighted(written, at + 1) => (0x8, 5, (double.NaN, double.NaN)),
            "s" or "b" when Unweighted(written, at + 3) => (0x8, 7, (NumberOf(written[at + 1]), NumberOf(written[at + 2]))),
            "t" when Unweighted(written, at + 4) => (0x8, 8, (double.NaN, double.NaN)),
            _ => (0, 0, (double.NaN, double.NaN))
        };
    }

    private static double NumberOf(object value) => value switch
    {
        double number => number,
        long whole => whole,
        _ => 0
    };

    // The frame rate Version5's Settings says, as GlobalSettings' custom rate (TimeMode 14),
    // where GlobalSettings does not say one of its own.
    private static void FrameRate(FbxFile file)
    {
        var written = file.Root.Child("Version5")?.Child("Settings")?.Child("FrameRate")?.Values.FirstOrDefault();
        var rate = written switch
        {
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            double number => number,
            long whole => whole,
            _ => 0
        };
        if (rate <= 0) return;

        var global = file.Root.Child("GlobalSettings");
        if (global == null)
        {
            global = new FbxRecord { Name = "GlobalSettings" };
            file.Root.Children.Add(global);
        }

        if (global.Property("TimeMode") != null) return;

        var properties = global.Child("Properties70");
        if (properties == null)
        {
            properties = new FbxRecord { Name = "Properties70" };
            global.Children.Add(properties);
        }

        properties.Children.Add(new FbxRecord { Name = "P", Values = ["TimeMode", "enum", "", "", 14L] });
        properties.Children.Add(new FbxRecord { Name = "P", Values = ["CustomFrameRate", "double", "Number", "", rate] });
    }
}
