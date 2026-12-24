//
//  `rig rom` (AutoRig/RigRom.cs) on the generated biped: the test poses as one clip, a pose a
//  frame in the poses' order, one marker a pose on its frame; read back, every frame holds its
//  pose; a second run writes the same bytes and leaves the mesh alone; the editor's stretch
//  overlay is counted by its own rule (EditorStretch.cs: the file's vertices and polygon edges,
//  not the welded triangles) and the editor script asserts those counts marker by marker.
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class RigRomTests(BipedFixture biped) : IClassFixture<BipedFixture>
{
    [Fact]
    public void APoseAFrameAMarkerAPoseAndTheFramesHoldThePoses()
    {
        var mesh = biped.Copy("rom_markers");
        var poses = PoseSet.Load(null);
        var rom = RigRom.Run(mesh, poses);
        Assert.Equal(poses.Count, rom.Markers.Count);
        for (var k = 0; k < poses.Count; k++)
        {
            Assert.Equal(poses[k].Name, rom.Markers[k].Name);
            Assert.Equal(k, rom.Markers[k].Frame);
        }
        Assert.True(rom.MeshChanged);
        Assert.Contains("clip rom \"rom_markers/rom.anim\"", File.ReadAllText(mesh));
        // Read back as the editor and the game read it: the markers, a frame each, every vertex where the pose put it.
        var play = ClipPlayback.Load(Rigged.Load(mesh), rom.AnimPath);
        Assert.Equal(poses.Count, play.Frames);
        Assert.Equal(poses.Select(p => p.Name), play.Markers.Select(m => m.Name));
        Assert.Equal(Enumerable.Range(0, poses.Count).Select(f => (double)f), play.Markers.Select(m => m.Frame));
        Assert.InRange(rom.Error, 0, 0.0001f);
    }

    [Fact]
    public void ARunAgainWritesTheSameBytes()
    {
        var mesh = biped.Copy("rom_again");
        var first = RigRom.Run(mesh, PoseSet.Load(null));
        var anim = File.ReadAllBytes(first.AnimPath);
        var text = File.ReadAllText(mesh);
        var second = RigRom.Run(mesh, PoseSet.Load(null));
        Assert.False(second.MeshChanged);
        Assert.Equal(anim, File.ReadAllBytes(second.AnimPath));
        Assert.Equal(text, File.ReadAllText(mesh));
        Assert.Equal(first.Overlay.Select(c => (c.Squashed, c.Stretched)), second.Overlay.Select(c => (c.Squashed, c.Stretched)));
    }

    [Fact]
    public void TheOverlayIsCountedByTheEditorsRule()
    {
        var mesh = biped.Copy("rom_overlay");
        var rig = Rigged.Load(mesh);
        // The polygons' edges, a quad's four sides: on the closed all-quad figure, two per face, no diagonal;
        // the figure has no seam, so the pose test's welded edges are the same ones.
        var edges = EditorStretch.Edges(rig.File);
        Assert.Equal(2 * rig.File.Faces.Count, edges.Length);
        Assert.Equal(rig.Mesh.Adj.Sum(a => a.Count) / 2, edges.Length);

        var rom = RigRom.Run(mesh, PoseSet.Load(null));
        var rest = rom.Markers.FindIndex(m => m.Name == "rest");
        Assert.Equal(0, rom.Overlay[rest].Marked);
        Assert.Equal(rig.File.Vertices.Count, rom.Overlay[rest].Vertices);
        var overhead = rom.Markers.FindIndex(m => m.Name == "arms_overhead");
        Assert.NotEqual(1f, rom.Overlay[overhead].Worst);
        Assert.True(rom.Overlay[overhead].WorstVertex >= 0);
        // The clip's frame and the pose agree within the vertices that sit on a mark.
        for (var k = 0; k < rom.Markers.Count; k++)
        {
            Assert.InRange(rom.Overlay[k].Squashed, rom.Posed[k].Squashed - rom.Posed[k].Near, rom.Posed[k].Squashed + rom.Posed[k].Near);
            Assert.InRange(rom.Overlay[k].Stretched, rom.Posed[k].Stretched - rom.Posed[k].Near, rom.Posed[k].Stretched + rom.Posed[k].Near);
        }
        // `rig pose --json` carries the same counts for each pose.
        var run = PoseTest.Run(Rigged.Load(mesh), PoseSet.Load(null));
        var pose = run["poses"]!.AsArray().Single(p => (string)p!["name"]! == "arms_overhead")!;
        Assert.Equal(rom.Posed[overhead].Squashed, (int)pose["overlay"]!["squashed"]!);
        Assert.Equal(rom.Posed[overhead].Stretched, (int)pose["overlay"]!["stretched"]!);
    }

    [Fact]
    public void TheEditorScriptHoldsEachMarkerAndAssertsItsCounts()
    {
        var mesh = biped.Copy("rom_script");
        var script = Path.Combine(Path.GetDirectoryName(mesh)!, "rom_script", "rom_check.txt");
        var json = Path.Combine(Path.GetDirectoryName(mesh)!, "rom.json");
        Assert.Equal(0, Program.Main(["rig", "rom", mesh, "--editor-script", script, "--json", json]));
        var lines = File.ReadAllLines(script).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        Assert.Equal("open rom_script", lines[0]);
        Assert.Contains("meshweight mode on", lines);
        Assert.Contains("meshweight stretch on", lines);
        Assert.Equal("quit", lines[^1]);
        var report = JsonNode.Parse(File.ReadAllText(json))!;
        Assert.EndsWith("rom_script/rom_check.txt", (string)report["editorScript"]!);
        foreach (var marker in report["markers"]!.AsArray())
        {
            var name = (string)marker!["name"]!;
            var at = lines.IndexOf($"meshweight marker {name}");
            Assert.True(at > 0, name);
            Assert.Equal($"meshweight marker expect {name}", lines[at + 2]);
            var squashed = (int)marker["overlay"]!["squashed"]!;
            var near = (int)marker["overlay"]!["near"]!;
            Assert.Contains($"meshweight stretch expect squashed le {squashed + near}", lines.Skip(at).Take(9));
        }
    }
}
