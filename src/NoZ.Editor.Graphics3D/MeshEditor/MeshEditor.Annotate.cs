//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's side of annotation mode (docs/Annotate.md; View3D.Annotate.cs) and
//  its `mesh` in `state`: the mode, the clip and its frame, what is selected or chosen, what is
//  hidden. Under a mark: the face drawn there (posed, hidden ones left out), its part (a kit's
//  body or item, a part), the bone that holds it most, the nearest vertex with its weights, and
//  the place at rest; or the held prop, or the body shown behind an item.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private const int AnnotatedIndices = 64;       // a selection's numbers written out, per kind
    private static bool _annotateRegistered;

    private static void RegisterAnnotateState()
    {
        if (_annotateRegistered) return;
        _annotateRegistered = true;
        EditorAutomation.RegisterState("mesh", () => Workspace.ActiveEditor is MeshEditor editor ? editor.MeshState() : null);
    }

    private static string ModeLabel(MeshEditorMode mode) => mode switch
    {
        MeshEditorMode.View => "View",
        MeshEditorMode.UVPaint => "UV paint",
        MeshEditorMode.WeightPaint => "Weight paint",
        MeshEditorMode.Animate => "Animate",
        MeshEditorMode.Ragdoll => "Ragdoll",
        _ => "Edit",
    };

    private JsonObject MeshState()
    {
        var source = _document.Source;
        var selection = _document.BoundSelection();
        var json = new JsonObject
        {
            ["mode"] = ModeName(CurrentMode),
            ["returnsTo"] = IsViewing ? ModeName(_modes.Return) : null,
            ["kind"] = source.IsKit ? "kit" : IsVariant ? "variant" : IsRigged ? "rigged" : "static",
            ["parent"] = _document.VariantParentPath is { } parent ? EditorRecorder.Relative(parent) : null,
            ["selectModes"] = selection.Modes.ToString().ToLowerInvariant(),
            ["selection"] = new JsonObject
            {
                ["vertices"] = Some(selection.SelectedVertices(), selection.VertexCount),
                ["edges"] = Some(selection.SelectedEdges(), selection.EdgeCount),
                ["faces"] = Some(selection.SelectedFaces(), selection.FaceCount),
                ["active"] = selection.Active.IsNone ? null : selection.Active.ToString(),
            },
            ["hiddenFaces"] = selection.HiddenFaceCount,
            ["hiddenProps"] = Names(_hiddenProps),
            ["hiddenEffects"] = Names(_hiddenEffects),
        };
        if (!IsRigged) return json;
        json["bonesShown"] = _showBones;
        json["bone"] = ChosenBone;
        json["bodyShown"] = BodyView.ToString().ToLowerInvariant();
        json["posed"] = _pose.Posed;
        json["bindPose"] = CurrentMode == MeshEditorMode.Animate && !_pose.Posed;
        if (_pose.Clip is { } clip)
            json["clip"] = new JsonObject
            {
                ["name"] = clip.Name,
                ["file"] = EditorRecorder.Relative(clip.Path),
                ["frame"] = EditorRecorder.Round(_pose.Frame),
                ["endFrame"] = clip.EndFrame,
                ["fps"] = clip.Fps,
                ["time"] = EditorRecorder.Round(_pose.Time),
                ["shown"] = _pose.Posed,
                ["playing"] = _pose.Playing,
                ["loops"] = _pose.Loops(clip),
                ["marker"] = _pose.MarkerAtFrame(),
                ["editsShown"] = _pose.EditsOn,
                ["take"] = clip.IsTake,
            };
        return json;

        static JsonObject Some(IEnumerable<int> all, int count) => new()
        {
            ["count"] = count,
            ["first"] = new JsonArray([.. all.Take(AnnotatedIndices).Select(i => (JsonNode)i)]),
        };
        static JsonArray Names(IEnumerable<string> names) => new([.. names.Order(StringComparer.Ordinal).Select(n => (JsonNode)n)]);
    }

    protected override void AnnotateView(List<string> place, List<string> lines, List<string> steps)
    {
        var mode = CurrentMode;
        place.Add(ModeLabel(mode));
        var selection = _document.BoundSelection();
        var clip = IsRigged ? _pose.Clip : null;
        var atRest = clip == null || !_pose.Posed;
        if (clip != null && !atRest)
        {
            place.Add("clip " + clip.Name);
            place.Add($"frame {Number(_pose.Frame)}/{Number(clip.EndFrame)}");
            if (_pose.Playing) place.Add("playing");
        }
        else if (mode == MeshEditorMode.Animate) place.Add("Bind Pose");
        if (IsRigged && ChosenBone is { } bone) place.Add("bone " + bone);

        if (clip != null)
            lines.Add($"Clip: {clip.Name} ({EditorRecorder.Relative(clip.Path)}), {Readout()}, {(_pose.Playing ? "playing" : "paused")}, {Number(clip.Fps)} fps{(_pose.Loops(clip) ? ", loops" : "")}");
        if (!selection.IsEmpty)
            lines.Add($"Selected: {selection.VertexCount} vertices, {selection.EdgeCount} edges, {selection.FaceCount} faces, active {selection.Active}");
        if (KitOwner is { } owner)
        {
            if (owner._kitSelection.Parts.Count > 0) lines.Add($"Kit parts selected: {string.Join(", ", owner._kitSelection.Parts)}");
            var hidden = MeshKitHidden.For(owner.Document.Name).Parts;
            if (hidden.Count > 0) lines.Add($"Kit parts hidden: {string.Join(", ", hidden)}");
        }
        else if (_hiddenProps.Count > 0) lines.Add($"Props hidden: {string.Join(", ", _hiddenProps)}");
        if (selection.AnyHidden) lines.Add($"Hidden: {selection.HiddenFaceCount} faces");

        // The mode first (Animate shows its clip on entering), then the frame, held.
        steps.Add(mode switch
        {
            MeshEditorMode.UVPaint => "meshpaint mode on",
            MeshEditorMode.WeightPaint => "meshweight mode on",
            MeshEditorMode.Animate => "meshpose mode on",
            MeshEditorMode.Ragdoll => "meshragdoll mode on",
            MeshEditorMode.View => "meshselect mode view",
            _ => "meshselect mode " + selection.Modes.ToString().ToLowerInvariant().Replace(", ", "+"),
        });
        if (clip != null && !atRest) steps.Add(string.Create(CultureInfo.InvariantCulture, $"meshanim frame {_pose.Frame:0.###} {clip.Name}"));
        else if (clip != null) steps.Add("meshanim bind");
        if (IsRigged && ChosenBone is { } chosen)
            switch (mode)
            {
                case MeshEditorMode.WeightPaint: steps.Add("meshweight bone " + chosen); break;
                case MeshEditorMode.Animate: steps.Add("meshpose bone " + chosen); break;
                case MeshEditorMode.Ragdoll: steps.Add("meshragdoll select " + chosen); break;
            }
    }

    public override string? AnnotateNestedStep(NestedContext context) => context switch
    {
        // Seamless: the body edited in its kit; its mode's step opens it.
        { Seamless: true } => null,
        { Kind: EffectContext } => "mesheffects open " + context.Name,
        { Kind: PropContext } => "meshprops open " + context.Name,
        { Kind: ItemContext } => "meshkit open " + Path.GetFileNameWithoutExtension(context.Name),
        { Kind: ParentContext } => "meshvariant parent",
        _ => null,
    };

    // ---- what is under a mark ----

    protected override void AnnotateRay(Vector3 origin, Vector3 direction, NestedContext? omit, List<AnnotateFound> found)
    {
        var file = Path.GetFileName(_document.Path);
        var distance = float.MaxValue;
        if (_surface.Pick(origin, direction, ref distance) is var face and >= 0)
            found.Add(new AnnotateFound(distance, FaceHit(file, face, origin + direction * distance)));

        var near = distance;
        if (_body.Shown != MeshBodyView.Off && !KitDrawsBody && !KitHidesBody && _body.Pick(origin, direction, ref near))
        {
            var at = origin + direction * near;
            found.Add(new AnnotateFound(near, new AnnotateHit($"{ParentName} (the body shown with {file})", "at " + EditorRecorder.Text(at), new JsonObject
            {
                ["document"] = EditorRecorder.Relative(_document.VariantParentPath ?? _document.Path), ["position"] = EditorRecorder.Numbers(at),
            }, Thing: true)));
            distance = near;
        }

        if (_propPreview.Count == 0) return;
        IReadOnlySet<string> hidden = _hiddenProps;
        if (MeshBackdropOmit.Prop(omit) is { } omitted) hidden = new HashSet<string>(_hiddenProps, StringComparer.Ordinal) { omitted };
        if (_propPreview.Pick(origin, direction, distance, hidden, out var held) is var prop and >= 0)
        {
            var name = _propPreview.Name(prop);
            var binding = _document.Source.PropBindings.Find(b => b.Name == name);
            var at = origin + direction * held;
            var on = binding?.Bone is { } bone ? "bone " + bone : "the model";
            found.Add(new AnnotateFound(held, new AnnotateHit($"{file}, prop {name}", $"on {on}, at {EditorRecorder.Text(at)}", new JsonObject
            {
                ["document"] = EditorRecorder.Relative(_document.Path), ["prop"] = name, ["bone"] = binding?.Bone, ["position"] = EditorRecorder.Numbers(at),
            }, Thing: true)));
        }
    }

    private AnnotateHit FaceHit(string file, int index, Vector3 at)
    {
        var source = _document.Source;
        var face = source.Faces.ElementAt(index);
        var first = _surface.FaceFirstCorner(index);
        // The corner nearest the point as drawn, and where the point is on the face at rest.
        var corner = 0;
        var nearest = float.MaxValue;
        for (var k = 0; k < face.Vertices.Length; k++)
        {
            var off = Vector3.DistanceSquared(_surface.CornerPosition(first + k), at);
            if (off >= nearest) continue;
            nearest = off;
            corner = k;
        }
        var vertex = face.Vertices[corner];
        var data = new JsonObject
        {
            ["document"] = EditorRecorder.Relative(_document.Path),
            ["face"] = index,
            ["vertex"] = vertex,
            ["position"] = EditorRecorder.Numbers(at),
            ["vertexAtRest"] = EditorRecorder.Numbers(source.Vertices[vertex]),
            ["gradient"] = face.Gradient,
            ["tone"] = EditorRecorder.Round(face.CornerTone(corner)),
        };
        var name = file;
        var detail = new List<string>();
        if (source.Kit is { } kit && MeshKitPart.FacePart(kit, index) is { } part)
        {
            data["part"] = part;
            name += ", " + (MeshKitPart.IsItem(part, out var item) ? "item " + item : "its body");
            if (face.File is { } from) data["file"] = EditorRecorder.Relative(from);
        }
        else if (GroupOf(source, index)?.Part is { } group)
        {
            data["part"] = group;
            name += ", part " + group;
        }
        if (_pose.Rig is { } rig && IsRigged && vertex * 4 + 3 < rig.VertexJoints.Length)
        {
            // Every bone that holds the vertex, the strongest first.
            var held = new List<(string Bone, float Weight)>();
            for (var k = 0; k < 4; k++)
                if (rig.VertexWeights[vertex][k] >= 0.005f) held.Add((rig.BoneNames[rig.VertexJoints[vertex * 4 + k]], rig.VertexWeights[vertex][k]));
            held.Sort((a, b) => b.Weight.CompareTo(a.Weight));
            data["weights"] = new JsonObject([.. held.Select(h => KeyValuePair.Create(h.Bone, (JsonNode?)EditorRecorder.Round(h.Weight)))]);
            if (held.Count > 0)
            {
                name += ", bone " + held[0].Bone;
                data["bone"] = held[0].Bone;
                detail.Add("weights " + string.Join(" ", held.Select(h => $"{h.Bone} {h.Weight.ToString("0.##", CultureInfo.InvariantCulture)}")));
            }
        }
        detail.Insert(0, $"face {index}, vertex {vertex}");
        detail.Add($"{face.Gradient} tone {face.CornerTone(corner).ToString("0.##", CultureInfo.InvariantCulture)}");
        detail.Add("at " + EditorRecorder.Text(at));
        return new AnnotateHit(name, string.Join(", ", detail), data, Thing: true);
    }

    private static MeshFaceGroup? GroupOf(MeshFile source, int face)
    {
        foreach (var group in source.Groups)
        {
            if (face < group.Faces.Count) return group;
            face -= group.Faces.Count;
        }
        return null;
    }
}
