//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The palette editor for a gradient-layout .palette (MeshPaletteDocument version 2): the
//  canvas is cut into gradient slots (256 x 8 px; gradient_size); click a slot to select it, then name it, note
//  its role, its gloss, how it shines (MeshShinePanel.Fields; the mesh editor's SHINE edits the same with the
//  mesh in view) and set its stops (dark at the left, light at the right) in the inspector.
//

using NoZ;
using NoZ.Editor;

namespace NoZ.Editor.Graphics3D;

internal partial class PaletteTextureEditor
{
    private static partial class GradientWidgetIds
    {
        public static partial WidgetId GradientName { get; }
        public static partial WidgetId GradientRole { get; }
        public static partial WidgetId GradientGloss { get; }
        public static partial WidgetId AddGradient { get; }
        public static partial WidgetId RemoveGradient { get; }
        public static partial WidgetId AddStop { get; }
        public static partial WidgetId StopPosition { get; }
        public static partial WidgetId StopColor { get; }
        public static partial WidgetId RemoveStop { get; }
        public static partial WidgetId Shine { get; }
        public static partial WidgetId Metal { get; }
        public static partial WidgetId Tight { get; }
    }

    private int _slot = -1;
    private int _hoveredSlot = -1;

    private MeshPaletteDocument? GradientDocument =>
        Document is MeshPaletteDocument { IsGradientLayout: true } native ? native : null;

    private void UpdateGradientEditor(MeshPaletteDocument palette)
    {
        _hoveredSlot = -1;
        if (UI.IsHovered(Workspace.SceneWidgetId))
        {
            var mouse = Workspace.MouseWorldPosition - Document.Position;
            var x = (int)MathF.Floor((mouse.X + 0.5f) * palette.GradientColumns);
            var y = (int)MathF.Floor((mouse.Y + 0.5f) * palette.GradientRows);
            if ((uint)x < (uint)palette.GradientColumns && (uint)y < (uint)palette.GradientRows)
                _hoveredSlot = y * palette.GradientColumns + x;
        }

        if (Input.WasButtonPressed(InputCode.MouseLeft, InputScope.All) && UI.IsHovered(Workspace.SceneWidgetId))
            _slot = _hoveredSlot;

        using (Gizmos.PushState(EditorLayer.DocumentEditor))
        {
            Graphics.SetTransform(Document.Transform);
            var bounds = Document.Bounds;
            var camera = Workspace.Camera;
            var pixel = System.Numerics.Vector2.Distance(camera.ScreenToWorld(System.Numerics.Vector2.Zero),
                camera.ScreenToWorld(System.Numerics.Vector2.UnitX));
            Graphics.SetColor(EditorStyle.Workspace.BoundsColor.WithAlpha(0.35f));
            for (var c = 1; c < palette.GradientColumns; c++)
                Graphics.Draw(bounds.Left + bounds.Width * c / palette.GradientColumns - pixel * 0.5f, bounds.Top, pixel, bounds.Height);
            // Row lines only where they stay apart on screen.
            if (bounds.Height / palette.GradientRows > pixel * 4)
                for (var r = 1; r < palette.GradientRows; r++)
                    Graphics.Draw(bounds.Left, bounds.Top + bounds.Height * r / palette.GradientRows - pixel * 0.5f, bounds.Width, pixel);
        }

        using (Gizmos.PushState(EditorLayer.Selection))
        {
            Graphics.SetTransform(Document.Transform);
            if (_hoveredSlot >= 0 && _hoveredSlot != _slot)
            {
                Graphics.SetColor(EditorStyle.Palette.Primary.WithAlpha(0.45f));
                Gizmos.DrawRect(palette.GetSlotRect(_hoveredSlot), EditorStyle.BoxSelect.LineWidth);
            }
            if (_slot >= 0)
            {
                Graphics.SetColor(EditorStyle.Palette.Primary);
                Gizmos.DrawRect(palette.GetSlotRect(_slot), EditorStyle.BoxSelect.LineWidth);
            }
        }
    }

    private void GradientInspectorUI(MeshPaletteDocument palette)
    {
        using (EditorInspector.BeginSection("PALETTE"))
        {
            if (!EditorInspector.IsSectionCollapsed)
            {
                using (EditorInspector.BeginProperty("Size"))
                    UI.Text($"{palette.Size} × {palette.Size}");
                using (EditorInspector.BeginProperty("Gradients"))
                    UI.Text($"{palette.Gradients.Count} of {palette.GradientSlotCount} ({palette.GradientColumns} × {palette.GradientRows} slots of {palette.GradientWidth} × {MeshPaletteDocument.GradientHeight} px)");
                using (EditorInspector.BeginProperty("Filter"))
                    Document.DrawFilterDropDown(WidgetIds.Filter, SetFilter);
            }
        }

        using (EditorInspector.BeginSection("GRADIENT"))
        {
            if (EditorInspector.IsSectionCollapsed)
                return;
            if (_slot < 0)
            {
                UI.Text("Click a slot to select it.", EditorStyle.Text.Secondary);
                return;
            }

            using (EditorInspector.BeginProperty("Slot"))
                UI.Text($"{_slot} (column {_slot % palette.GradientColumns}, row {_slot / palette.GradientColumns})");

            var gradient = palette.GetGradient(_slot);
            if (gradient == null)
            {
                if (UI.Button(GradientWidgetIds.AddGradient, "Add Gradient", EditorStyle.Button.Primary))
                {
                    Undo.Record(Document);
                    var name = $"gradient_{_slot}";
                    palette.SetGradient(new MeshPaletteDocument.GradientSlot(_slot, name, "",
                        [new(0f, new Color32(40, 40, 40)), new(0.5f, new Color32(128, 128, 128)), new(1f, new Color32(220, 220, 220))]));
                }
                return;
            }

            using (EditorInspector.BeginProperty("Name"))
            {
                var name = EditorInspector.TextField(GradientWidgetIds.GradientName, gradient.Name, Document);
                if (name != gradient.Name && IsGradientName(name) && palette.Gradients.All(g => g.Slot == _slot || g.Name != name))
                    palette.SetGradient(gradient with { Name = name });
            }
            using (EditorInspector.BeginProperty("Role"))
            {
                var role = EditorInspector.TextField(GradientWidgetIds.GradientRole, gradient.Role, Document);
                if (role != gradient.Role)
                    palette.SetGradient(gradient with { Role = role });
            }
            using (EditorInspector.BeginProperty("Gloss"))
            {
                var gloss = EditorInspector.FloatField(GradientWidgetIds.GradientGloss, gradient.Gloss, Document, 0.05f, 0.01f, 0f, 1f, "0.###");
                if (UI.WasChanged())
                    palette.SetGradient(gradient with { Gloss = gloss });
            }
            using (EditorInspector.BeginProperty("Centre"))
            {
                var centre = MeshPaletteDocument.SampleGradient(gradient.Stops, 0.5f);
                UI.Text($"#{centre.R:x2}{centre.G:x2}{centre.B:x2}");
            }

            MeshShinePanel.Fields(GradientWidgetIds.Shine, GradientWidgetIds.Metal, GradientWidgetIds.Tight, palette, _slot, () => Undo.Record(Document));
            gradient = palette.GetGradient(_slot)!;

            for (var i = 0; i < gradient.Stops.Length; i++)
            {
                var stop = gradient.Stops[i];
                using (EditorInspector.BeginProperty($"Stop {i + 1}"))
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    var position = EditorInspector.FloatField(GradientWidgetIds.StopPosition + i, stop.Position, Document, 0.05f, 0.01f, 0f, 1f, "0.###");
                    if (UI.WasChanged())
                        palette.SetGradient(gradient with { Stops = Replace(gradient.Stops, i, stop with { Position = position }) });
                    var color = EditorInspector.ColorField(GradientWidgetIds.StopColor + i, stop.Color.ToColor(), Document, showAlpha: false);
                    if (UI.WasChanged())
                        palette.SetGradient(gradient with { Stops = Replace(gradient.Stops, i, stop with { Color = color.ToColor32() }) });
                    if (UI.WasChangeCancelled())
                        Undo.Cancel();
                    if (gradient.Stops.Length > 1 && UI.Button(GradientWidgetIds.RemoveStop + i, "×", EditorStyle.Button.Secondary))
                    {
                        Undo.Record(Document);
                        palette.SetGradient(gradient with { Stops = [.. gradient.Stops.Where((_, k) => k != i)] });
                        return;
                    }
                }
            }

            using (UI.BeginRow(EditorStyle.Control.Spacing))
            {
                if (UI.Button(GradientWidgetIds.AddStop, "Add Stop", EditorStyle.Button.Secondary))
                {
                    Undo.Record(Document);
                    var p = 0.5f;
                    palette.SetGradient(gradient with { Stops = [.. gradient.Stops, new(p, MeshPaletteDocument.SampleGradient(gradient.Stops, p))] });
                }
                if (UI.Button(GradientWidgetIds.RemoveGradient, "Remove Gradient", EditorStyle.Button.Secondary))
                {
                    Undo.Record(Document);
                    palette.RemoveGradient(_slot);
                }
            }
        }
    }

    private static MeshPaletteDocument.GradientStop[] Replace(MeshPaletteDocument.GradientStop[] stops, int index, MeshPaletteDocument.GradientStop stop)
    {
        var copy = (MeshPaletteDocument.GradientStop[])stops.Clone();
        copy[index] = stop;
        return copy;
    }

    private static bool IsGradientName(string name) =>
        name.Length > 0 && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
}
