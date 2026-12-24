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
        var def = new DocumentDef
        {
            Type = AssetType.Font,
            Name = "NoEditor",
            Extensions = [".noeditor"],
            Factory = _ => new FontDocument(),
        };
        Assert.False(def.HasEditor(new FontDocument()));
    }

    [Fact]
    public void CanEditDecidesForADocumentWithAnEditor()
    {
        var document = new FontDocument();
        var canEdit = false;
        var def = new DocumentDef
        {
            Type = AssetType.Font,
            Name = "Refused",
            Extensions = [".refused"],
            Factory = _ => new FontDocument(),
            EditorFactory = _ => throw new InvalidOperationException("not opened here"),
            CanEdit = _ => canEdit,
        };
        Assert.False(def.HasEditor(document));
        canEdit = true;
        Assert.True(def.HasEditor(document));
    }

    // Every document with a 3D thumbnail opens in an editor: a mesh and a rigged mesh in the
    // mesh editor, a level in the level editor.
    [Fact]
    public void EveryThumbnailedDocumentOpensInAnEditor()
    {
        SkinnedMeshDocument.RegisterDef();
        LevelDocument.RegisterDef();
        MeshDocument.RegisterDef();
        Assert.True(DocumentDef<MeshDocument>.Def.HasEditor(new MeshDocument()));
        Assert.True(DocumentDef<SkinnedMeshDocument>.Def.HasEditor(new SkinnedMeshDocument()));
        Assert.True(DocumentDef<LevelDocument>.Def.HasEditor(new LevelDocument()));
    }
}
