//
//  Body keys (README "Body keys"): a clip as a person would key it. In memory only: a clip a person
//  writes or edits as text is a pose file of the art tool (`do="pose <file>"`, `words=<file>`).
//
//  The tracks, each key a frame and its numbers:
//
//    hips             x y z  yaw pitch roll
//    chest            yaw pitch roll                 share: how the spine's joints divide it
//    head             yaw pitch roll                 share: the neck's part of it
//    shoulder_l|r     yaw pitch roll                 on the chest
//    hand_l|r         x y z  yaw pitch roll          the wrist, the hand's turn
//    elbow_l|r        x y z  roll twist              where it points; the bones' roll and twist
//    fingers_l|r      thumb index middle ring pinky  curls, degrees, added to each joint's shape
//    foot_l|r         x y z  yaw pitch roll  toe     and when it is planted
//    knee_l|r         x y z  roll twist
//    bone "<joint>"   x y z [tx ty tz]               any other joint: its own turn, the .anim's
//
//  Metres and degrees in the body's model space (x his left, y up, z forward); turns from rest.
//  Between keys each number follows a monotone cubic (a loop's across its seam).
//

using System.Numerics;

namespace MeshConvert.Body;

public sealed class BodyTrack
{
    public string Name = "", Arg = "";
    public string Kinds = "";               // per number: p position (m), a angle, d direction, f finger curl, b bone turn, t bone offset
    public Dictionary<string, string> Props = new(StringComparer.Ordinal);
    public List<int> Frames = [];
    public List<float[]> Values = [];
    public List<(int From, int To)> Plants = [];
    public List<(string Joint, Vector3 Turn)> Shapes = [];      // fingers: each joint's own turn before its curl (x y z, as the .anim)

    public float[] At(float frame, float period)
    {
        var n = Kinds.Length;
        var o = new float[n];
        var xs = Frames.Select(f => (float)f).ToList();
        for (var c = 0; c < n; c++)
        {
            var ys = Values.Select(v => v[c]).ToList();
            o[c] = BodyMath.Curve(xs, ys, frame, period);
        }
        return o;
    }

    public static string KindsOf(string name, int bones = 3) => name switch
    {
        "hips" => "pppaaa",
        "chest" or "head" or "shoulder_l" or "shoulder_r" => "aaa",
        "hand_l" or "hand_r" => "pppaaa",
        "elbow_l" or "elbow_r" or "knee_l" or "knee_r" => "dddaa",
        "fingers_l" or "fingers_r" => "fffff",
        "foot_l" or "foot_r" => "pppaaaa",
        "bone" => bones == 6 ? "bbbttt" : "bbb",
        _ => throw new ArgumentException($"no track `{name}` (hips, chest, head, shoulder_l|r, hand_l|r, elbow_l|r, fingers_l|r, foot_l|r, knee_l|r, bone)"),
    };
}

public sealed class BodyKeys
{
    public double Fps = 24;
    public int End;
    public bool? Loop;
    public bool Open;                       // a loop whose last frame isn't its first: its curves don't wrap
    public double RootSpeed;
    public string? Direction;
    public List<(string Name, double Frame)> Markers = [];
    public List<BodyTrack> Tracks = [];

    public BodyTrack? Track(string name, string arg = "") => Tracks.Find(t => t.Name == name && t.Arg == arg);

    // Frames of a loop: the curves wrap at `End` (frame End is frame 0 again).
    public float Period => Loop == true && !Open ? End : 0;

    // ---- choosing keys ----

    public static int Decimals(char kind) => kind switch { 'p' or 't' => 4, 'd' => 3, _ => 2 };

    public static float Round(float v, char kind) => (float)Math.Round(v, Decimals(kind));

    public static float Tolerance(char kind) => kind switch
    {
        'p' => 0.003f, 't' => 0.002f, 'd' => 0.012f, 'f' => 2.5f, 'b' => 1f, _ => 0.8f,
    };

    // The fewest frames whose curve stays within each number's tolerance of every frame: the
    // first, the last and `forced` always, then the worst frame added until none is off.
    public static List<int> Reduce(float[][] values, string kinds, ICollection<int> forced, float period)
    {
        var n = values.Length;
        var keys = new SortedSet<int> { 0, n - 1 };
        foreach (var f in forced) if (f >= 0 && f < n) keys.Add(f);
        var still = true;
        for (var c = 0; c < kinds.Length && still; c++)
            for (var f = 1; f < n && still; f++)
                if (MathF.Abs(values[f][c] - values[0][c]) > Tolerance(kinds[c])) still = false;
        if (still && forced.Count == 0) return period > 0 ? [0] : [0];
        while (keys.Count < n)
        {
            var xs = keys.Select(k => (float)k).ToList();
            float worst = 1;
            var at = -1;
            for (var c = 0; c < kinds.Length; c++)
            {
                var ys = keys.Select(k => values[k][c]).ToList();
                var tol = Tolerance(kinds[c]);
                for (var f = 0; f < n; f++)
                {
                    if (keys.Contains(f)) continue;
                    var e = MathF.Abs(BodyMath.Curve(xs, ys, f, period) - values[f][c]) / tol;
                    if (e > worst) { worst = e; at = f; }
                }
            }
            if (at < 0) break;
            keys.Add(at);
        }
        return [.. keys];
    }
}
