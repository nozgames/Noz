//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The palette's `shine` lines (MeshPaletteDocument.Gradients.cs) from the file to the draw: a line
//  survives load, edit, undo and save, and all zero removes it; the export carries the lines to the
//  engine's slots (Texture.Extra, Materials3D.Load) as the numbers the game had when they were a
//  table in code; `[mesh] shine` reaches Mesh.Shines and SkinnedMesh.Shines; and the mesh view's
//  Shine button, live on a mesh that shines in Material Preview alone, with Studio's light the
//  shaders' own.
//

using System.Numerics;
using System.Text;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public abstract class PaletteShineFixture : IDisposable
{
    protected readonly string _folder = Path.Combine(Path.GetTempPath(), "noz_palette_shine_tests", Guid.NewGuid().ToString("N"));

    protected PaletteShineFixture() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    protected sealed class Stub(Document document) : DocumentEditor(document);

    // The palette the game's first materials were tuned on, their slots and numbers.
    protected static readonly (int Slot, string Name, float Shine, float Metal, float Tight)[] Tuned =
    [
        (40, "metal_iron_dark", 0.3f, 0.85f, 0.45f),
        (41, "metal_steel", 0.15f, 0.85f, 0.45f),
        (42, "metal_gunmetal", 0.38f, 0.85f, 0.45f),
        (43, "metal_brass", 0.6f, 1f, 0.7f),
        (54, "tan_flat_dark_earth", 0.08f, 0f, 0.15f),
        (56, "polymer_olive_drab", 0.1f, 0f, 0.15f),
        (57, "polymer_black", 0.1f, 0f, 0.15f),
        (60, "metal_gunmetal_dark", 0.38f, 0.85f, 0.45f),
        (61, "metal_iron_worn", 0.15f, 0.85f, 0.45f),
    ];

    protected MeshPaletteDocument Open()
    {
        var text = new StringBuilder("version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n\n");
        text.Append("gradient 0 stone\n    role walls\n    stop 0 #202028\n    stop 1 #f0f0e8\n");
        foreach (var m in Tuned)
            text.Append(FormattableString.Invariant($"gradient {m.Slot} {m.Name}\n    role gun\n    shine {m.Shine} {m.Metal} {m.Tight}\n    stop 0 #101010\n    stop 1 #a0a0a0\n"));
        text.Append("gradient 200 glow\n    role past the slots that can shine\n    stop 0 #101010\n    stop 1 #a0a0a0\n");
        var path = Path.Combine(_folder, "palette.palette");
        File.WriteAllText(path, text.ToString());
        var palette = new MeshPaletteDocument { Path = path, Name = "palette" };
        palette.Load();
        return palette;
    }

    protected static MeshPaletteDocument Again(MeshPaletteDocument palette)
    {
        var again = new MeshPaletteDocument { Path = palette.Path, Name = palette.Name };
        again.Load();
        return again;
    }

    protected static MeshPaletteDocument.GradientShine Of(MeshPaletteDocument palette, string name) => palette.FindGradient(name)!.Shine;
}

[Collection("Workspace")]
public class PaletteShineUndoTests : PaletteShineFixture
{
    [Fact]
    public void ALineSurvivesLoadEditUndoAndSave()
    {
        var palette = Open();
        Assert.Equal(new(0.38f, 0.85f, 0.45f), Of(palette, "metal_gunmetal"));
        Assert.True(Of(palette, "stone").IsNone);

        // Edited from another document's editor (the mesh in view): its undo step, on the palette.
        var mesh = new FontDocument();
        Workspace.BeginChainForTests(new Stub(mesh));
        try
        {
            var revision = palette.ShineRevision;
            Undo.RecordOn(mesh, palette);
            Assert.True(palette.SetShine(42, new(0.5f, 0.2f, 0.12345f)));
            Assert.True(palette.SetShine(0, new(0.25f, 0f, 0f)));
            Assert.True(palette.IsModified);
            Assert.False(mesh.IsModified);
            Assert.NotEqual(revision, palette.ShineRevision);

            revision = palette.ShineRevision;
            Assert.True(Undo.DoUndo());
            Assert.NotEqual(revision, palette.ShineRevision);      // who shows it live reads it again
            Assert.Equal(new(0.38f, 0.85f, 0.45f), Of(palette, "metal_gunmetal"));
            Assert.True(Of(palette, "stone").IsNone);
            Assert.True(Undo.DoRedo());
            Assert.Equal(new(0.5f, 0.2f, 0.123f), Of(palette, "metal_gunmetal"));
        }
        finally { Workspace.EndChainForTests(); }

        palette.Save();
        var text = File.ReadAllText(palette.Path);
        Assert.Contains("    shine 0.5 0.2 0.123", text);
        Assert.Contains("    shine 0.25 0 0", text);
        var saved = Again(palette);
        Assert.Equal(palette.Gradients.Select(g => (g.Slot, g.Name, g.Role, g.Shine)), saved.Gradients.Select(g => (g.Slot, g.Name, g.Role, g.Shine)));

        // All zero removes the line; the rest of the file stays.
        Assert.True(palette.SetShine(42, default));
        Assert.True(palette.SetShine(0, default));
        palette.Save();
        var less = File.ReadAllText(palette.Path);
        Assert.Equal(Lines(text).Where(l => l is not ("    shine 0.5 0.2 0.123" or "    shine 0.25 0 0")), Lines(less));

        static string[] Lines(string t) => t.Replace("\r\n", "\n").Split('\n');
    }
}

[Collection(nameof(View3DShadingSettingsTests))]
public class PaletteShineTests : PaletteShineFixture
{
    // A save keeps the file's notes: a hand-edited palette's header and sections (and the clone an
    // undo puts back has them).
    [Fact]
    public void ASaveKeepsEveryComment()
    {
        var path = Path.Combine(_folder, "notes.palette");
        var text = "// what it is,\n// in two lines\nversion 2\nsize 1024\n// why eight\ngradient_size 256 8\nfilter linear\n\n" +
            "// a section\n\ngradient 0 stone\n    role walls\n    shine 0.1 0 0.2\n    stop 0 #202028\n    stop 1 #f0f0e8\n\n" +
            "// another, no blank after\ngradient 5 moss\n    stop 0 #102010\n    stop 1 #80c060\n\n// the end\n";
        File.WriteAllText(path, text);
        var palette = new MeshPaletteDocument { Path = path, Name = "notes" };
        palette.Load();
        var clone = new MeshPaletteDocument { Path = path, Name = "notes" };
        clone.Clone(palette);
        foreach (var document in new[] { palette, clone })
        {
            File.Delete(path);
            document.Save();
            Assert.Equal(text, File.ReadAllText(path).Replace("\r\n", "\n"));
        }
    }

    [Fact]
    public void ASlotPastTheEnginesCantShine()
    {
        var palette = Open();
        Assert.False(MeshPaletteDocument.CanShine(Materials3D.MaxSlots));
        Assert.False(palette.SetShine(200, new(1f, 1f, 1f)));
        Assert.False(palette.SetShine(1, new(1f, 1f, 1f)));        // no gradient there
        Assert.True(Of(palette, "glow").IsNone);
    }

    // The export's file read as the game reads it, and what the engine then has in its slots: the
    // numbers of the table they were, through the same Materials3D.Set.
    [Fact]
    public void TheImportCarriesThemToTheGameAsTheNumbersTheyWere()
    {
        var palette = Open();
        var output = Path.Combine(_folder, "palette");
        palette.Export(output, new PropertySet());
        Texture texture;
        using (var stream = File.OpenRead(output)) texture = Texture.Read(stream, "palette");

        Materials3D.Clear();
        foreach (var m in Tuned) Assert.True(Materials3D.Set(m.Slot, m.Shine, m.Metal, m.Tight));
        var table = Slots();
        Materials3D.Set(7, 1f, 1f, 1f);         // what was set before goes
        Materials3D.Load(texture.Extra);
        Assert.Equal(table, Slots());
        Assert.Equal(Tuned.Length, Materials3D.Count);
        Assert.Equal((4, 128), (Materials3D.Columns, Materials3D.Rows));

        // A palette saved without them, reloaded: none left, and no chunk in the file.
        foreach (var m in Tuned) palette.SetShine(m.Slot, default);
        palette.Save();
        palette.Export(output, new PropertySet());
        using (var stream = File.OpenRead(output)) Assert.Empty(Texture.Read(stream, "palette").Extra);
        Materials3D.Load([]);
        Assert.Equal(0, Materials3D.Count);

        static (float, float, float)[] Slots()
        {
            var slots = new (float, float, float)[Materials3D.MaxSlots];
            for (var i = 0; i < slots.Length; i++)
            {
                Materials3D.Get(i, out var s, out var m, out var t);
                slots[i] = (s, m, t);
            }
            return slots;
        }
    }

    // A palette saved as it was (a value set and put back) leaves an export newer than it: else each
    // import finds it stale again.
    [Fact]
    public void AnExportOfTheSameBytesIsUpToDate()
    {
        var palette = Open();
        var output = Path.Combine(_folder, "palette");
        palette.Export(output, new PropertySet());
        var bytes = File.ReadAllBytes(output);
        File.SetLastWriteTimeUtc(output, DateTime.UtcNow.AddHours(-1));
        palette.Export(output, new PropertySet());
        Assert.Equal(bytes, File.ReadAllBytes(output));
        Assert.True(File.GetLastWriteTimeUtc(output) >= File.GetLastWriteTimeUtc(palette.Path));
    }

    [Theory]
    [InlineData("shine 0.5 0.5")]
    [InlineData("shine 0.5 0.5 1.5")]
    [InlineData("shine a 0 0")]
    public void ABadLineIsAnError(string line)
    {
        var path = Path.Combine(_folder, "bad.palette");
        File.WriteAllText(path, $"version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n\ngradient 0 stone\n    role walls\n    {line}\n    stop 0 #202028\n    stop 1 #f0f0e8\n");
        Assert.ThrowsAny<Exception>(() => new MeshPaletteDocument { Path = path, Name = "bad" }.Load());
    }

    // `[mesh] shine` of the .meta is what the document shows and what its export stamps.
    [Theory]
    [InlineData("gun.mesh", true)]
    [InlineData("gun.mesh", false)]
    [InlineData("magazine.mesh", true)]
    [InlineData("magazine.mesh", false)]
    public void TheMetasShineIsTheMeshs(string name, bool shine)
    {
        var palettes = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => new MeshPalette("palette", 1024, [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);
        try
        {
            MeshPropTests.WriteFixture(_folder);
            var path = Path.Combine(_folder, name);
            var skinned = SkinnedMeshDocument.HasBones(path);
            var document = skinned ? new SkinnedMeshDocument { Path = path, Name = "it" } : new MeshDocument { Path = path, Name = "it" };
            var meta = PropertySet.Load(shine ? "[mesh]\nshine = true\n" : "[editor]\nexport = true\n")!;
            document.LoadMetadata(meta);
            document.Load();
            Assert.Equal(shine, document.Shines);
            var output = Path.Combine(_folder, "out");
            document.Export(output, meta);
            using var stream = File.OpenRead(output);
            Assert.Equal(shine, skinned ? SkinnedMesh.Read(stream, "it").Shines : Mesh.Read(stream, "it").Shines);
        }
        finally { MeshDocument.Palettes = palettes; }
    }

    private static View3D NewView(bool shine = true) =>
        new(new Stub(new FontDocument()), new View3DOptions { EditMode = true, Shine = shine });

    [Fact]
    public void TheButtonIsLiveOnAMeshThatShinesInMaterialPreview()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Material);
        Assert.False(view.ShineAvailable);          // nothing in it shines
        Assert.False(view.ToggleShine());
        view.HasShine = true;
        Assert.True(view.ShineAvailable);
        Assert.True(view.ShowsShine);               // on by default
        Assert.True(view.ToggleShine());
        Assert.False(view.ShowsShine);
        Assert.False(NewView().ShowsShine);         // one choice for every mesh view
        foreach (var shading in new[] { View3DShading.Solid, View3DShading.Wireframe })
        {
            view.SetShading(shading);
            Assert.False(view.ShineAvailable);
            Assert.False(view.SetShine(true));
        }

        var saved = new PropertySet();
        Editor3DViewSettings.SaveUserSettings(saved);
        Editor3DViewSettings.ResetShading();
        Assert.True(Editor3DViewSettings.Shine);
        Assert.False(NewView(shine: false).ShowsShine);     // a level's view never does
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.False(Editor3DViewSettings.Shine);
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load("[view_3d]\nyaw = 0\n")!);
        Assert.True(Editor3DViewSettings.Shine);
        Editor3DViewSettings.ResetShading();
    }

    // Studio gives the shaders their own default light to shine by, and says there is no
    // environment (SunDirection.w and SunColor.w 0).
    [Fact]
    public void StudiosLightIsTheShaders()
    {
        var c = View3D.StudioConstants(Matrix4x4.Identity, Matrix4x4.Identity, Vector3.Zero);
        Assert.Equal((0f, 0f), (c.SunDirection.W, c.SunColor.W));
        Assert.Equal(Vector4.Zero, c.MaterialOn);
        foreach (var shader in new[] { "lit3d_textured", "lit3d_skinned" })
        {
            var text = File.ReadAllText(EngineFolder.File($"assets/graphics3d/shader/{shader}.hlsl"));
            Assert.Contains("light_dir = normalize(float3(-0.35, -1.0, -0.55));", text);
            Assert.Contains("light_rgb = float3(0.75, 0.72, 0.66);", text);
        }
        var direction = Vector3.Normalize(new Vector3(-0.35f, -1f, -0.55f));
        Assert.Equal(direction, new Vector3(c.SunDirection.X, c.SunDirection.Y, c.SunDirection.Z));
        Assert.Equal(new Vector3(0.75f, 0.72f, 0.66f), new Vector3(c.SunColor.X, c.SunColor.Y, c.SunColor.Z));
    }
}
