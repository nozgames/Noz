//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edit mode (Tab, the edit button, --open) only opens a document that has an editor: the
//  workspace used to enter its edit state for any one selected document, and one without an
//  editor left an empty, isolated viewport under the project panel.
//

using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class EditModeTests
{
    [Fact]
    public void ADocumentWithoutAnEditorHasNoEditMode()
    {
        var document = new FontDocument();
        Assert.False(document.View().HasEditor(document));
        Assert.False(new DocumentView().HasEditor(document));
    }

    [Fact]
    public void CanEditDecidesForADocumentWithAnEditor()
    {
        var document = new FontDocument();
        var canEdit = false;
        var view = new DocumentView
        {
            EditorFactory = _ => throw new InvalidOperationException("not opened here"),
            CanEdit = _ => canEdit,
        };
        Assert.False(view.HasEditor(document));
        canEdit = true;
        Assert.True(view.HasEditor(document));
    }

    // Every document with a 3D thumbnail opens in an editor: a mesh and a rigged mesh in the
    // mesh editor, a level in the level editor.
    [Fact]
    public void EveryThumbnailedDocumentOpensInAnEditor()
    {
        Assert.True(HasEditor(new MeshDocument()));
        Assert.True(HasEditor(new SkinnedMeshDocument()));
        Assert.True(HasEditor(new LevelDocument()));
    }

    private static bool HasEditor(Document document) => document.View().HasEditor(document);
}
