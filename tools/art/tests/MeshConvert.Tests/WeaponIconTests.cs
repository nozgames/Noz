//
//  The weapon icon (MeshConvert weapon-icon): a gun made of boxes here (a tall stock at the back,
//  a thin barrel to the muzzle at -Z, a sight as a prop on a rail socket, a magazine attached on a
//  bone) rendered as a silhouette and traced to a .sprite.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.Icon;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class WeaponIconTests
{
    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    // Boxes (min, max) as vertices and quad faces of a .mesh.
    private static void Boxes(StringBuilder sb, params (Vector3 Min, Vector3 Max)[] boxes)
    {
        sb.Append("vertices {\n");
        foreach (var (lo, hi) in boxes)
            for (var i = 0; i < 8; i++)
                sb.Append($"    v {F((i & 1) == 0 ? lo.X : hi.X)} {F((i & 2) == 0 ? lo.Y : hi.Y)} {F((i & 4) == 0 ? lo.Z : hi.Z)}\n");
        sb.Append("}\nfaces {\n");
        int[][] quads = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
        for (var b = 0; b < boxes.Length; b++)
            foreach (var q in quads)
                sb.Append($"    f {string.Join(' ', q.Select(i => i + b * 8))} gradient=metal_dark\n");
        sb.Append("}\n");
    }

    private static string Gun()
    {
        var dir = Path.GetDirectoryName(TestPaths.Scratch("gun.mesh"))!;
        var gun = new StringBuilder("version 1\npalette palette\nbones {\n    bone weapon { head 0 0 0; length 0.1 }\n" +
                                    "    bone mag parent=weapon { head 0 0 -0.2; length 0.05 }\n}\n" +
                                    "props {\n    prop sight \"sight.mesh\" socket=rail\n    prop light \"sight.mesh\" socket=rail { position 0 0 -0.1 }\n}\n");
        Boxes(gun,
            (new Vector3(-0.02f, -0.1f, 0f), new Vector3(0.02f, 0.1f, 0.2f)),         // stock, 0.2 tall, at the back
            (new Vector3(-0.01f, -0.01f, -0.6f), new Vector3(0.01f, 0.01f, 0f)));     // barrel to the muzzle at -Z
        gun.Append("sockets {\n    socket rail bone=weapon { position 0 0.01 -0.3 }\n}\n");
        File.WriteAllText(Path.Combine(dir, "gun.mesh"), gun.ToString());

        var sight = new StringBuilder("version 1\npalette palette\n");
        Boxes(sight, (new Vector3(-0.01f, 0f, -0.02f), new Vector3(0.01f, 0.06f, 0.02f)));
        File.WriteAllText(Path.Combine(dir, "sight.mesh"), sight.ToString());

        var mag = new StringBuilder("version 1\npalette palette\n");
        Boxes(mag, (new Vector3(-0.01f, -0.15f, -0.02f), new Vector3(0.01f, 0f, 0.02f)));
        File.WriteAllText(Path.Combine(dir, "mag.mesh"), mag.ToString());
        return Path.Combine(dir, "gun.mesh");
    }

    private static Image<Rgba32> Silhouette(string mesh, WeaponIconOptions o) =>
        WeaponIcon.Silhouette(WeaponIcon.Triangles(mesh, o.Props, o.Attach, [], o.HideBones), o, 1);

    private static (int MinX, int MinY, int MaxX, int MaxY) Ink(Image<Rgba32> image, int fromX = 0, int toX = int.MaxValue)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (var y = 0; y < image.Height; y++)
            for (var x = Math.Max(0, fromX); x < Math.Min(image.Width, toX); x++)
                if (image[x, y].A > 127)
                    (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
        return (minX, minY, maxX, maxY);
    }

    [Fact]
    public void Euler_IsXThenYThenZ()
    {
        // Blender's XYZ: +Y about X by 90 is +Z, then about Y by 90 is +X.
        var v = Vector3.Transform(Vector3.UnitY, WeaponIcon.Euler(new Vector3(90, 90, 0)));
        Assert.True(Vector3.Distance(v, Vector3.UnitX) < 1e-5f, v.ToString());
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitX, WeaponIcon.Euler(new Vector3(0, 0, 90))), Vector3.UnitY) < 1e-5f);
    }

    [Fact]
    public void SideView_PutsTheMuzzleRight_FramedTight()
    {
        var o = new WeaponIconOptions();
        using var image = Silhouette(Gun(), o);
        Assert.Equal((512, 238), (image.Width, image.Height));
        var all = Ink(image);
        // The gun is 0.8 m by 0.2 m: the width is the tight axis, 8 px each side.
        Assert.InRange(all.MinX, 7, 9);
        Assert.InRange(all.MaxX, 502, 504);
        Assert.InRange((all.MinY + all.MaxY) / 2, 116, 121);
        // The tall stock on the left, the thin barrel (the muzzle) on the right.
        var left = Ink(image, 0, 100);
        var right = Ink(image, 400);
        Assert.True(left.MaxY - left.MinY > 100);
        Assert.True(right.MaxY - right.MinY < 20);

        using var mirrored = Silhouette(Gun(), new WeaponIconOptions { View = "left" });
        Assert.True(Ink(mirrored, 412).MaxY - Ink(mirrored, 412).MinY > 100);   // the stock now on the right
    }

    [Fact]
    public void PropsAndAttachments_GoWhereTheirMountsAre()
    {
        var gun = Gun();
        using var bare = Silhouette(gun, new WeaponIconOptions());
        using var fitted = Silhouette(gun, new WeaponIconOptions { Props = ["sight"], Attach = ["mag.mesh@mag"] });

        // The sight stands on the rail (z -0.3: halfway along, 0.8 m long gun) above the barrel,
        // the magazine hangs under the bone at z -0.2; the frame grows to hold them.
        var sight = Ink(fitted, 306, 330);
        var bareRail = Ink(bare, 306, 330);
        Assert.True(sight.MaxY - sight.MinY > bareRail.MaxY - bareRail.MinY + 20);
        Assert.True(sight.MinY < bareRail.MinY - 20);             // above the barrel
        var magazine = Ink(fitted, 250, 262);
        var bareMag = Ink(bare, 250, 262);
        Assert.True(magazine.MaxY > bareMag.MaxY + 40);           // below it
        var notes = new List<string>();
        var triangles = WeaponIcon.Triangles(gun, ["all"], [], notes);
        Assert.Equal(4 * 12 * 3, triangles.Count);                // two boxes of the gun, both props
        Assert.Contains(notes, n => n.StartsWith("prop light"));
        // The second prop's offset moves it 0.1 m toward the muzzle.
        var light = triangles.Skip(3 * 12 * 3).Take(36).Average(p => p.Z);
        Assert.InRange(light, -0.401f, -0.399f);

        Assert.Throws<ArgumentException>(() => WeaponIcon.Triangles(gun, ["scope"], [], []));
        Assert.Throws<ArgumentException>(() => WeaponIcon.Triangles(gun, [], ["mag.mesh@nowhere"], []));
    }

    [Fact]
    public void HideBones_HidesAccessoryTreeAndItsMounts_AndKeepsMixedFaces()
    {
        var gun = Gun(); // Also makes a box in mag.mesh and one in sight.mesh.
        File.WriteAllText(gun, """
            version 1
            palette palette
            bones {
                bone weapon { head 0 0 0; length 0.1 }
                bone round parent=loader { head 0 0 0; length 0.01 }
                bone loader parent=weapon { head 0 0 0; length 0.02 }
            }
            sockets {
                socket pin bone=round { position 0 0 0 }
            }
            props {
                prop primer "sight.mesh" socket=pin
                prop handle "mag.mesh" bone=loader
            }
            vertices {
                v 0 0 0 { w loader 1 }
                v 0 1 0 { w round 1 }
                v 0 1 1 { w round 1; w weapon 0 }
                v 0 0 1 { w weapon 0.5; w loader 0.5 }
                v 0 -1 -1
            }
            faces {
                f 0 1 2 gradient=metal_dark
                f 0 2 3 gradient=metal_dark
                f 0 3 4 gradient=metal_dark
            }
            """);
        string[] attach = ["mag.mesh@round", "mag.mesh@pin"];
        Assert.Equal((3 + 4 * 12) * 3, WeaponIcon.Triangles(gun, ["all"], attach, []).Count);
        var notes = new List<string>();
        var visible = WeaponIcon.Triangles(gun, ["all"], attach, notes, ["loader"]);
        Assert.Equal(2 * 3, visible.Count);
        Assert.Contains("hidden bones: loader, round", notes);
        Assert.Equal(visible, WeaponIcon.Triangles(gun, ["all"], attach, [], ["loader", "round"]));
        var missing = Assert.Throws<ArgumentException>(() => WeaponIcon.Triangles(gun, [], [], [], ["loader", "bad"]));
        Assert.Contains("no bone `bad`", missing.Message);
    }

    [Fact]
    public void Run_TracesTheSilhouetteIntoASprite()
    {
        var gun = Gun();
        var sprite = Path.Combine(Path.GetDirectoryName(gun)!, "out", "icon_gun.sprite");
        var png = Path.Combine(Path.GetDirectoryName(gun)!, "out", "icon_gun.png");
        var (stats, points, triangles, _) = WeaponIcon.Run(gun, sprite, png, new WeaponIconOptions { Props = ["sight"] }, new IconOptions());

        Assert.Equal(36, triangles);
        Assert.True(stats.Contours >= 1);
        Assert.True(points > 4);
        Assert.Contains("path fill", File.ReadAllText(sprite));
        Assert.Contains("constrained_size = 512x238", File.ReadAllText(sprite + ".meta"));
        using var image = Image.Load<Rgba32>(png);
        Assert.Equal((1024, 476), (image.Width, image.Height));   // twice the canvas: the tracer's source
        Assert.True(image[512, 238].A > 127);
    }
}
