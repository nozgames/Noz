//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where documents sit in the workspace (DocumentLayout): a new or piled-up document takes the
//  nearest free cell, a deliberate layout is left alone, and Arrange makes tidy grouped bands.
//

using System.Numerics;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class DocumentLayoutTests
{
    private sealed class LayoutDoc : Document { }

    private static LayoutDoc Doc(string path, string collection, Vector2? position)
    {
        var doc = new LayoutDoc
        {
            Path = path,
            Name = System.IO.Path.GetFileNameWithoutExtension(path),
            CollectionId = collection,
            Loaded = true,
            Position = position ?? Vector2.Zero,
            HasStoredPosition = position.HasValue,
        };
        return doc;
    }

    private static Rect World(Document doc) => doc.Bounds.Translate(doc.Position);

    [Fact]
    public void OnlyAPileCountsAsOnTop()
    {
        var a = new Rect(-0.5f, -0.5f, 1f, 1f);
        Assert.True(DocumentLayout.IsOnTop(a, a));                                    // the same spot
        Assert.True(DocumentLayout.IsOnTop(a, a.Translate(new Vector2(0.2f, -0.3f)))); // near-identical
        Assert.False(DocumentLayout.IsOnTop(a, a.Translate(new Vector2(1f, 0f))));     // touching
        Assert.False(DocumentLayout.IsOnTop(a, a.Translate(new Vector2(0.6f, 0f))));   // partly overlapping (40%)
        Assert.False(DocumentLayout.IsOnTop(a, a.Translate(new Vector2(1.5f, 0f))));   // a 1.5 grid
    }

    [Fact]
    public void FreeCellIsTheNearestOneOnTheGrid()
    {
        var bounds = new Rect(-0.5f, -0.5f, 1f, 1f);
        Assert.Equal(new Vector2(2.5f, 0.5f), DocumentLayout.FindFreeCell(bounds, new Vector2(2.3f, 0.9f), []));

        // Taken: the start cell; the next one in reading order (same row, to the right) wins a tie.
        var taken = new List<Rect> { bounds.Translate(new Vector2(0.5f, 0.5f)) };
        Assert.Equal(new Vector2(2.5f, 0.5f), DocumentLayout.FindFreeCell(bounds, new Vector2(0.5f, 0.5f), taken));

        // A full row of three: the nearest free cell is beside it, never on any of them.
        taken.Add(bounds.Translate(new Vector2(2.5f, 0.5f)));
        taken.Add(bounds.Translate(new Vector2(-1.5f, 0.5f)));
        var p = DocumentLayout.FindFreeCell(bounds, new Vector2(0.5f, 0.5f), taken);
        Assert.Equal(2f, Vector2.Distance(p, new Vector2(0.5f, 0.5f)), 3);
        Assert.True(DocumentLayout.IsFree(bounds.Translate(p), taken));
    }

    [Fact]
    public void LoadPlacesNewAndPiledDocumentsOnly()
    {
        var a = Doc("p/assets/kit/fort_a.mesh", "meshes", new Vector2(0.5f, 0.5f));
        var pile = Doc("p/assets/kit/fort_b.mesh", "meshes", new Vector2(0.55f, 0.48f));   // on top of a
        var fresh = Doc("p/assets/kit/fort_c.mesh", "meshes", null);                       // never placed
        var neighbour = Doc("p/assets/prop/door.mesh", "meshes", new Vector2(2.5f, 0.5f)); // deliberate
        var partly = Doc("p/assets/prop/keg.mesh", "meshes", new Vector2(3.1f, 0.5f));     // 40% over the door
        var other = Doc("p/assets/vfx/fire.vfx", "vfx", new Vector2(0.5f, 0.5f));           // another collection
        var docs = new List<Document> { a, pile, fresh, neighbour, partly, other };

        Assert.Equal(2, DocumentLayout.PlaceAtLoad(docs));

        Assert.Equal(new Vector2(0.5f, 0.5f), a.Position);
        Assert.Equal(new Vector2(2.5f, 0.5f), neighbour.Position);
        Assert.Equal(new Vector2(3.1f, 0.5f), partly.Position);
        Assert.Equal(new Vector2(0.5f, 0.5f), other.Position);
        Assert.False(a.IsMetaModified || neighbour.IsMetaModified || partly.IsMetaModified || other.IsMetaModified);
        // Where it put them is its own choice: nothing to save (Document.PlacedAt).
        Assert.False(pile.IsMetaModified || fresh.IsMetaModified);
        Assert.Equal((pile.Position, fresh.Position, null), (pile.PlacedAt, fresh.PlacedAt, a.PlacedAt));

        var meshes = docs.Where(d => d.CollectionId == "meshes").ToList();
        foreach (var moved in new Document[] { pile, fresh })
            foreach (var d in meshes)
                if (d != moved)
                    Assert.True(DocumentLayout.IsFree(World(moved).Expand(-DocumentLayout.Gap * 0.5f), [World(d)]), $"{moved.Name} touches {d.Name}");

        // A second load finds nothing to do: placements are stable.
        foreach (var d in docs) d.HasStoredPosition = true;
        Assert.Equal(0, DocumentLayout.PlaceAtLoad(docs));
    }

    // A save leaves the position a layout gave out of the .meta, and writes one a person gave.
    [Fact]
    public void APositionTheLayoutGaveIsNotSaved()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"noz-layout-{Guid.NewGuid():N}.mesh");
        try
        {
            var doc = Doc(path, "meshes", null);
            Assert.Equal(1, DocumentLayout.PlaceAtLoad([doc]));
            doc.SaveLayoutMetadata();
            Assert.False(System.IO.File.Exists(path + ".meta"));
            doc.SaveMetadata();
            Assert.DoesNotContain("position", System.IO.File.ReadAllText(path + ".meta"));

            doc.Position += new Vector2(2f, 0f);
            doc.SaveMetadata();
            Assert.Equal(doc.Position, PropertySet.LoadFile(path + ".meta")!.GetVector2("editor", "position", default));
            Assert.Null(doc.PlacedAt);
        }
        finally { System.IO.File.Delete(path + ".meta"); }
    }

    [Fact]
    public void ABatchOfNewFilesMakesABlockNotARow()
    {
        var docs = new List<Document> { Doc("p/assets/sound/a_first.wav", "sound", new Vector2(0.5f, 0.5f)) };
        for (var i = 0; i < 40; i++)
            docs.Add(Doc($"p/assets/sound/b_{i:D2}.wav", "sound", null));

        Assert.Equal(40, DocumentLayout.PlaceAtLoad(docs));

        var xs = docs.Select(d => d.Position.X).Distinct().Count();
        var ys = docs.Select(d => d.Position.Y).Distinct().Count();
        Assert.Equal(DocumentLayout.MaxColumns, xs);
        Assert.Equal(3, ys);                                         // 41 in rows of 16
        Assert.Equal(new Vector2(0.5f, 0.5f), docs[0].Position);
        Assert.Equal(new Vector2(2.5f, 0.5f), docs[1].Position);     // in name order after the first
        for (var i = 0; i < docs.Count; i++)
            for (var j = i + 1; j < docs.Count; j++)
                Assert.False(DocumentLayout.IsOnTop(World(docs[i]), World(docs[j])));
    }

    [Fact]
    public void ArrangeMakesSortedBandsPerGroup()
    {
        var bounds = new Rect(-0.5f, -0.5f, 1f, 1f);
        var items = new List<DocumentLayout.ArrangeItem>();
        for (var i = 9; i >= 0; i--)
            items.Add(new("kit", $"kit/piece_{i:D2}", bounds, new Vector2(1.9f, -2.6f)));   // a pile
        items.Add(new("level", "level/room_b", bounds, new Vector2(-10f, 4f)));
        items.Add(new("level", "level/room_a", bounds, new Vector2(7f, 9f)));
        items.Add(new("character", "character/troll", bounds, new Vector2(3f, 3f)));

        var p = DocumentLayout.ComputeArrangement(items);

        // No two on top of each other, all on the grid, a cell apart at least.
        for (var i = 0; i < p.Length; i++)
        {
            Assert.Equal(p[i], DocumentLayout.SnapToCell(p[i]));
            for (var j = i + 1; j < p.Length; j++)
                Assert.True(Vector2.Distance(p[i], p[j]) >= DocumentLayout.CellSize - 0.001f);
        }

        // Groups in name order top to bottom (Y down), an empty row between them.
        var character = p[12];
        var kitFirst = p[9];       // piece_00
        var levelA = p[11];
        Assert.True(character.Y < kitFirst.Y && kitFirst.Y < levelA.Y);
        Assert.Equal(DocumentLayout.CellSize * 2f, kitFirst.Y - character.Y, 3);

        // Sorted by key within a group, left to right.
        for (var i = 9; i > 0; i--)
        {
            var a = p[i];          // piece_(9-i)
            var b = p[i - 1];      // the next one
            Assert.True(a.Y < b.Y || (a.Y == b.Y && a.X < b.X));
        }
        Assert.True(levelA.X < p[10].X);

        // Starts where the collection was (its top-left, on the grid).
        Assert.Equal(DocumentLayout.SnapToCell(new Vector2(-10f, -2.6f)), character);
    }
}
