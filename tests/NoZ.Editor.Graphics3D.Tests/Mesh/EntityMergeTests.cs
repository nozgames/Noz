//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The [entity] of a mesh's .meta, written by another program while the mesh is open
//  (MeshDocument.Outside.cs, EntityMeta.Merge): a save keeps what it didn't change.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class EntityMergeTests : IDisposable
{
    private const string Entity = "\n[entity]\nkind = keg\nbox = -1 0 -1 1 2 1\n\n[entity_properties]\nfuse_ms = 600\n";
    private readonly string _path = RigTests.WriteFixture();
    private readonly Func<string, MeshPalette?>? _palettes = MeshDocument.Palettes;
    private readonly SkinnedMeshDocument _document;
    private string Meta => _path + ".meta";

    public EntityMergeTests()
    {
        MeshDocument.Palettes = _ => RigTests.Palette;
        _document = new SkinnedMeshDocument { Path = _path, Name = "rig" };
        _document.Load();
    }

    public void Dispose()
    {
        _document.Dispose();
        MeshDocument.Palettes = _palettes;
    }

    private void Open(string entity)
    {
        Theirs(entity);
        _document.LoadMetadata(PropertySet.LoadFile(Meta)!);
    }

    private void Theirs(string entity) => File.WriteAllText(Meta, "[editor]\nexport = true\n" + entity);
    private EntityMeta? Saved => EntityMeta.LoadFile(Meta);
    private static string? Property(EntityMeta? entity, string key) => entity?.Properties.Find(p => p.Key == key).Value;

    private void SetProperty(string key, string value)
    {
        _document.IncrementVersion();
        _document.Entity!.Properties.RemoveAll(p => p.Key == key);
        _document.Entity.Properties.Add(new(key, value));
    }

    [Fact]
    public void ASaveKeepsAnEntityWrittenMeanwhile()
    {
        Open("");
        Theirs(Entity);
        _document.SaveMetadata();
        Assert.Equal("keg", Saved?.Kind);
        Assert.Equal("keg", _document.Entity?.Kind);

        // Changed, taken away.
        Theirs(Entity.Replace("keg", "crate"));
        _document.SaveMetadata();
        Assert.Equal("crate", Saved?.Kind);
        Theirs("");
        _document.SaveMetadata();
        Assert.Null(Saved);
        Assert.Null(_document.Entity);
    }

    [Fact]
    public void BothSidesOfAnEntityAreSaved()
    {
        Open(Entity);
        SetProperty("fuse_ms", "900");
        Theirs(Entity.Replace("box = ", "box_lid = 0 2 0 1 3 1\nbox = ").Replace("keg", "crate") + "mass = 4\n");
        _document.SaveMetadata();
        Assert.Equal("crate", Saved?.Kind);
        Assert.Equal(["box", "box_lid"], Saved!.Boxes.Select(b => b.Key));
        Assert.Equal("900", Property(Saved, "fuse_ms"));
        Assert.Equal("4", Property(Saved, "mass"));
        Assert.True(EntityMeta.Same(Saved, _document.Entity));
    }

    [Fact]
    public void WhatBothChangedIsTheEditorsAndIsNamed()
    {
        var clashes = new List<string>();
        EntityMeta From(string text) => EntityMeta.FromMeta(PropertySet.Load(text))!;
        var merged = EntityMeta.Merge(From(Entity), From(Entity.Replace("600", "900")), From(Entity.Replace("600", "100")), clashes);
        Assert.Equal("900", Property(merged, "fuse_ms"));
        Assert.Equal("[entity_properties] fuse_ms: `900` is mine, `100` theirs", Assert.Single(clashes));

        clashes.Clear();
        Assert.Null(EntityMeta.Merge(From(Entity), null, From(Entity.Replace("600", "100")), clashes));
        Assert.Single(clashes);
        clashes.Clear();
        Assert.Null(EntityMeta.Merge(From(Entity), null, From(Entity), clashes));
        Assert.Empty(clashes);
    }

    // A step from before the other program's change: undone is what was done here only.
    [Fact]
    public void UndoTakesBackOnlyWhatWasDoneHere()
    {
        Open(Entity);
        var step = new SkinnedMeshDocument();
        step.Clone(_document);
        SetProperty("fuse_ms", "900");
        Theirs(Entity + "mass = 4\n");
        _document.SaveMetadata();
        _document.Clone(step);
        Assert.Equal("600", Property(_document.Entity, "fuse_ms"));
        Assert.Equal("4", Property(_document.Entity, "mass"));
        _document.SaveMetadata();
        Assert.Equal("600", Property(Saved, "fuse_ms"));
        Assert.Equal("4", Property(Saved, "mass"));
    }

    // A .meta that couldn't be written: the entity isn't taken for saved.
    [Fact]
    public void AFailedSaveKeepsTheEntityUnsaved()
    {
        Open(Entity);
        SetProperty("fuse_ms", "900");
        using (File.Open(Meta, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(_document.SaveMetadata);
        _document.SaveMetadata();
        Assert.Equal("900", Property(Saved, "fuse_ms"));
    }

    [Fact]
    public void AnEntityThatDoesNotReadIsKept()
    {
        Open(Entity);
        SetProperty("fuse_ms", "900");
        Theirs("\n[entity]\nkind = keg\nbox = 1 2\n");
        var theirs = File.ReadAllText(Meta);
        _document.SaveMetadata();
        Assert.Equal("900", Property(Saved, "fuse_ms"));
        Assert.Equal(theirs, File.ReadAllText(Meta + OutsideFile.Extension));
    }

    // A key of the section the editor doesn't know.
    [Fact]
    public void AnUnknownKeyIsKept()
    {
        Open(Entity.Replace("kind = keg", "kind = keg\nteam = red"));
        SetProperty("fuse_ms", "900");
        _document.SaveMetadata();
        Assert.Contains("team = red", File.ReadAllText(Meta));
    }
}
