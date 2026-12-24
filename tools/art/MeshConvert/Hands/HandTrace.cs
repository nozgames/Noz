//
//  `hand check --trace <clip>`: every frame of a clip, each finger's joints as flex/side/twist
//  (degrees: flex + toward the palm, side + toward the thumb, twist against the rest).
//

using System.Text;

namespace MeshConvert.Hands;

public static class HandTrace
{
    public static string Text(HandRig rig, HandClip clip)
    {
        var sb = new StringBuilder();
        foreach (var hand in rig.Hands)
        {
            sb.AppendLine($"{clip.Name}, {hand.Side} hand: per finger knuckle/middle/end (thumb: base out/wide, knuckle, end) as flex,side,twist degrees");
            sb.Append("frame");
            foreach (var f in hand.Fingers) sb.Append($"  {f.Name,-36}");
            sb.AppendLine();
            for (var t = 0; t < clip.World.Length; t++)
            {
                var r = HandMeasure.Read(rig, hand, clip.World[t]);
                sb.Append($"{t,5}");
                for (var i = 0; i < hand.Fingers.Count; i++)
                    sb.Append("  " + string.Join(" ", r.Joints[i].Select(j => $"{j.Flex,4:0},{j.Side,3:0},{j.Twist,3:0}")).PadRight(36));
                sb.AppendLine();
            }
            if (clip.Skin == null) continue;
            // The skin at each joint (HandSkin): thickness lost %, skin turned over %, edge stretched %; - off the screen.
            sb.AppendLine($"{clip.Name}, {hand.Side} hand, the skin: per finger joint thickness lost/turned over/stretched, % (- off the screen)");
            var joints = clip.Skin.JointsOf(hand).OrderBy(x => x.Finger).ThenBy(x => x.K).ToList();
            sb.Append("frame");
            foreach (var (i, k, _) in joints) sb.Append($" {hand.Fingers[i].Name[..Math.Min(3, hand.Fingers[i].Name.Length)]}.{hand.Fingers[i].Joint(k)[..3],-9}");
            sb.AppendLine();
            for (var t = 0; t < clip.World.Length; t++)
            {
                var r = HandMeasure.Read(rig, hand, clip.World[t]);
                var hits = new List<HandHit>();
                clip.Skin.Frame(hand, r, clip.World[t], hits, clip.Seen);
                sb.Append($"{t,5}");
                foreach (var (i, k, _) in joints)
                {
                    var f = hand.Fingers[i];
                    string V(string rule) => hits.Find(h => h.Rule == rule && h.Finger == f.Name && h.Joint == f.Joint(k)) is { } h ? $"{h.Value:0}" : "-";
                    sb.Append($" {V("skin.thick") + "/" + V("skin.fold") + "/" + V("skin.stretch"),-13}");
                }
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }
}
