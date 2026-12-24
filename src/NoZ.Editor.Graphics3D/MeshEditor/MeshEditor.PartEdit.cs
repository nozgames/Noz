//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A static mesh's parts (its face groups, `part:<name>`: a portal's shell, monitor,
//  cradle, recess, backing) in object mode, as a kit's parts are (MeshEditor.KitParts.cs, the
//  model in MeshKitParts.cs), and one part edited at a time:
//
//    select      in View a click on a part selects it (Blender's orange outline, light orange
//                for the active one; Shift adds, a click on nothing or Alt+A clears, A all); its
//                PARTS row is chosen and the inspector's PART shows it. A row's click selects the
//                same way. Props are parts here too (a click selects one, Tab opens it nested).
//    hide        every PARTS row has an eye (as the EFFECTS rows have), on the mesh's hide set
//                (MeshKitHidden, kept per user, never in the .mesh): a hidden part is not drawn
//                and not picked, in View and in every edit mode. H / Shift+H / Alt+H in View act
//                on the selected parts as wholes; editing, on faces as ever.
//    edit        Tab with a part active (or its row's double click) edits that part: the mode
//                View came from (1 / 2 / 3, or UV paint), only that part's faces pickable and
//                changed (the other parts are excluded as the hidden ones are, MeshSelection.
//                SetExcluded, but drawn as they are, as Blender draws the other objects); 1 / 2
//                / 3 / 4 from View with a part active do the same. Tab (or View) goes back to View
//                with the part still selected. Chosen over opening the part as a document of its
//                own: a part is faces of this mesh, not a file; Blender's edit mode on the active
//                object is the model. Known limit: a click goes through the other parts to the
//                edited one's faces behind them (the pick pass draws only what can be picked).
//    nested      all of it works where the mesh is opened in a level's context (Tab on a placed
//                piece, then on its part).
//
//  Script: `meshkit select part:<name>|<name> [add]`, `meshkit tab`, `meshkit hide|show <part>`,
//  `meshkit expect selected <part> [active]`, `meshkit expect editing <part>|none`,
//  `meshkit hover part|row|eye <part>`; `meshpart select <name>` selects it too. `state` has
//  `meshKit` (selected, active, hidden, editing).
//

using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    // The part edited (`part:<name>`), null: the whole mesh (or View).
    private string? _partEdit;
    private (MeshFile? Source, int Hidden, int Faces, bool Viewing, string? Editing) _partOmitsFor;
    private readonly List<int> _partOmits = [];
    private (List<MeshFaceGroup>? Groups, bool Collision, int Hidden, string? Editing, int Faces) _excludedKey;

    // Tab, a row's double click: the part edited in the mode View came from (a select mode or UV
    // paint), or `mode`. False: not a part of this mesh.
    private bool EditPlainPart(string part, MeshEditorMode? mode)
    {
        if (!HasPlainParts || !MeshKitPart.IsPart(part, out var label)) return false;
        var index = FindPart(label);
        if (index < 0) return false;
        // A collision or shot part is edited with the collision view on (else it isn't shown).
        if (!_document.Source.Groups[index].Drawn) SetCollisionView(true);
        MeshKitHidden.For(Document.Name).Set(part, false);
        _kitSelection.Returned(part);
        _partEdit = part;
        if (!IsViewing) return true;
        var target = mode ?? (MeshEditorModes.EditsSurface(_modes.Return) && _modes.Return != MeshEditorMode.WeightPaint ? _modes.Return : MeshEditorMode.Select);
        LeaveView(target);
        if (IsViewing) _partEdit = null;
        return !IsViewing;
    }

    // Leaving View for a surface mode: the active part edited (nothing selected: the whole mesh).
    private void NotePartEdit(MeshEditorMode target)
    {
        if (!HasPlainParts || !MeshEditorModes.EditsSurface(target)) return;
        _partEdit = _kitSelection.Active is { } active && MeshKitPart.IsPart(active, out _) ? active : null;
    }

    private string PartEditText() => _partEdit ?? "none";

    // Each frame before the overlay: what the edit view leaves out (MeshSelection.SetExcluded): the
    // parts never drawn while the collision view is off, the hidden parts, and editing a part the
    // others. Built again only when one of those changes.
    private void ApplyCollisionView(MeshSelection selection)
    {
        var source = _document.Source;
        if (IsRigged)
        {
            selection.SetExcluded(null);
            return;
        }
        var hide = MeshKitHidden.For(Document.Name);
        var editing = IsViewing ? null : _partEdit;
        var key = (source.Groups, _showCollision, hide.Revision, editing, selection.Topology.FaceCount);
        if (key == _excludedKey && (selection.ExcludedFaces.Length > 0 || !NeedsExcluded(source, hide, editing))) return;
        _excludedKey = key;
        selection.SetExcluded(NeedsExcluded(source, hide, editing)
            ? MeshKitPart.Excluded(source, Document.Name, _showCollision, hide.IsHidden, editing)
            : null);
    }

    private bool NeedsExcluded(MeshFile source, MeshKitHidden hide, string? editing) =>
        editing != null || hide.Count > 0 || (!_showCollision && source.HasCollisionParts);

    // The surface (showHidden in View and editing a part: the other parts drawn) without the
    // hidden parts, and editing a part without the faces H hid.
    private void ApplyPartOmits(MeshSelection selection)
    {
        if (!HasPlainParts)
        {
            _surface.SetOmitted([]);
            return;
        }
        var hide = MeshKitHidden.For(Document.Name);
        var editing = IsViewing ? null : _partEdit;
        var key = (_document.Source, hide.Revision, editing != null ? selection.HiddenRevision : 0, IsViewing, editing);
        if (key != _partOmitsFor)
        {
            _partOmitsFor = key;
            _partOmits.Clear();
            if (IsViewing || editing != null)
            {
                var source = _document.Source;
                var omitted = new bool[source.FaceCount];
                var f = 0;
                for (var g = 0; g < source.Groups.Count; g++)
                {
                    var part = MeshKitPart.Part(MeshKitPart.GroupLabel(source, g, Document.Name));
                    var hidden = hide.IsHidden(part);
                    for (var i = 0; i < source.Groups[g].Faces.Count; i++, f++)
                        if (f < omitted.Length) omitted[f] = hidden || (editing != null && selection.IsFaceHiddenByUser(f));
                }
                for (var i = 0; i < omitted.Length; i++)
                {
                    if (!omitted[i]) continue;
                    if (_partOmits.Count >= 2 && _partOmits[^2] + _partOmits[^1] == i) _partOmits[^1]++;
                    else
                    {
                        _partOmits.Add(i);
                        _partOmits.Add(1);
                    }
                }
            }
        }
        _surface.SetOmitted(CollectionsMarshal.AsSpan(_partOmits));
    }

    // The inspector's PART is the active part's.
    private void SyncChosenPart()
    {
        if (!HasPartsSection) return;
        var index = HasPlainParts && _kitSelection.Active is { } active && MeshKitPart.IsPart(active, out var label) ? FindPart(label) : -1;
        if (index != _chosenPart) ChoosePart(index);
    }
}
