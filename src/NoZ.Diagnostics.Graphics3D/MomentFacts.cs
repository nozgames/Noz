//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The film's facts.json (MomentFilm.cs): each moment's particles and what its pictures say, view by view,
//  and what every effect of the game is made of, emitter by emitter.
//

using System.Numerics;
using System.Text.Json;

namespace NoZ.Diagnostics;

internal static class MomentFacts
{
    public static void Write(string path, MomentRun run, string? place)
    {
        using var file = File.Create(path);
        using var json = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("place", place);
        json.WriteStartObject("moments");
        foreach (var r in run.Results) Moment(json, r);
        json.WriteEndObject();
        json.WriteStartArray("notes");
        foreach (var note in run.Notes) json.WriteStringValue(note);
        json.WriteEndArray();
        json.WriteStartObject("effects");
        foreach (var effect in Asset.GetAllOfType(Vfx3D.Type).OfType<Vfx3D>().OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            json.WriteStartArray(effect.Name);
            for (var i = 0; i < effect.Emitters.Length; i++) Emitter(json, effect, i);
            json.WriteEndArray();
        }
        json.WriteEndObject();
        json.WriteEndObject();
    }

    private static void Number(this Utf8JsonWriter json, string name, float value, int places = 3) => json.WriteNumber(name, Math.Round(value, places));

    private static void Moment(Utf8JsonWriter json, MomentRun.Result r)
    {
        json.WriteStartObject(r.Moment.Name);
        json.WriteBoolean("came", r.Cued);
        json.WriteNumber("peak", r.Peak);
        json.Number("peak_at", r.PeakAt);
        json.WriteNumber("trails", r.Trails);
        json.Number("gone", r.Gone);
        json.WriteBoolean("loops", r.Loops);
        json.WriteNumber("dropped", r.Dropped);
        json.WriteStartObject("effects");
        foreach (var (name, seen) in r.Effects)
        {
            json.WriteStartObject(name);
            json.WriteNumber("plays", seen.Plays);
            json.WriteNumber("peak", seen.Peak);
            json.Number("first", seen.First);
            json.Number("last", seen.Last);
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.WriteStartObject("views");
        foreach (var view in r.Moment.Views) View(json, r, view.Name);
        json.WriteEndObject();
        json.WriteEndObject();
    }

    private static void View(Utf8JsonWriter json, MomentRun.Result r, string view)
    {
        var c = MomentPictures.Over(r.Of(view), MomentFilm.Step);
        json.WriteStartObject(view);
        json.Number("largest", c.Largest, 6);
        json.Number("largest_at", c.LargestAt);
        json.Number("stands", c.Stands);
        json.Number("sum", c.Sum, 6);
        json.Number("seen_until", c.SeenUntil);
        if (r.Moment.Owner != null)
        {
            json.Number("owner", c.Owner, 6);
            json.Number("times_owner", c.TimesOwner);
            json.Number("hides", c.Hides);
        }
        json.Number("white", c.White);
        json.Number("middle", c.Middle);
        json.Number("before", r.Before.GetValueOrDefault(view), 6);
        json.WriteStartArray("pictures");
        lock (r.Shots)
            foreach (var s in r.Shots.Where(s => s.View == view && s.File != null).OrderBy(s => s.At))
            {
                json.WriteStartObject();
                json.Number("at", s.At, 4);
                json.WriteString("file", s.File);
                json.Number("seen", s.Numbers.Seen, 6);
                if (r.Moment.Owner != null)
                {
                    json.Number("owner", s.Numbers.Owner, 6);
                    json.Number("covers", s.Numbers.Covers);
                }
                json.Number("white", s.Numbers.White);
                json.Number("middle", s.Numbers.Middle);
                json.WriteStartArray("box");
                foreach (var v in (ReadOnlySpan<int>)[s.Numbers.Box.X, s.Numbers.Box.Y, s.Numbers.Box.Width, s.Numbers.Box.Height]) json.WriteNumberValue(v);
                json.WriteEndArray();
                json.WriteEndObject();
            }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    // ---- what an effect is made of ----

    private static void Emitter(Utf8JsonWriter json, Vfx3D effect, int index)
    {
        ref readonly var e = ref effect.Emitters[index];
        static string? Named(string[] names, int i) => i >= 0 ? names[i] : null;
        json.WriteStartObject();
        json.WriteString("name", effect.EmitterNames[index]);
        json.WriteString("mode", e.RenderMode.ToString());
        json.WriteString("silhouette", e.Silhouette.ToString());
        json.WriteString("mesh", e.RenderMode == VfxRenderMode3D.Mesh ? Named(effect.Meshes, e.Mesh) : null);
        json.WriteString("texture", Named(effect.Textures, e.Texture));
        json.WriteString("blend", e.Blend.ToString());
        json.WriteBoolean("lit", e.Lit != 0);
        json.WriteBoolean("loops", e.Looping != 0);
        json.WriteBoolean("soft", e.SoftParticles.Y > 0f);
        json.WriteBoolean("camera_fade", e.CameraFade.Y > 0f);
        json.Number("life", Most(effect, e.Curves[(int)VfxCurveId3D.StartLifetime]));
        Sizes(json, effect, e);
        var bursts = 0;
        for (var b = 0; b < e.BurstCount; b++) bursts += e.Bursts[b].CountMax * Math.Max(1, e.Bursts[b].Cycles);
        json.WriteNumber("burst", bursts);
        json.WriteNumber("most", e.MaxParticles);
        json.Number("opens", VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.Hollow], effect.Curves, 1f, 0.5f));
        json.WriteStartArray("colours");
        if (e.RenderMode != VfxRenderMode3D.None) Colours(json, effect, e, trail: false);
        json.WriteEndArray();
        if (e.Has(VfxModules3D.Trails))
        {
            json.WriteStartObject("trail");
            json.WriteBoolean("flat", e.TrailFlat != 0);
            json.WriteString("texture", Named(effect.Textures, e.TrailTexture));
            json.WriteString("blend", e.TrailBlend.ToString());
            json.WriteStartArray("colours");
            Colours(json, effect, e, trail: true);
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndObject();
    }

    private static float Most(Vfx3D effect, in VfxCurve3D c)
    {
        var most = 0f;
        for (var k = 0; k <= 8; k++) most = MathF.Max(most, MathF.Max(VfxMath3D.Evaluate(c, effect.Curves, k / 8f, 0f), VfxMath3D.Evaluate(c, effect.Curves, k / 8f, 1f)));
        return most;
    }

    // The start size's least and most, across and along (m), and the share of its largest it has as it is born and as it dies.
    private static void Sizes(Utf8JsonWriter json, Vfx3D effect, in VfxEmitter3D e)
    {
        var along = e.StartSize3D != 0 ? VfxCurveId3D.StartSizeY : VfxCurveId3D.StartSizeX;
        float Start(in VfxEmitter3D e, VfxCurveId3D id, float pick) => VfxMath3D.Evaluate(e.Curves[(int)id], effect.Curves, 0f, pick);
        float Over(in VfxEmitter3D e, float t) => !e.Has(VfxModules3D.SizeOverLifetime) ? 1f
            : VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SizeX], effect.Curves, t, 0.5f) *
              VfxMath3D.Evaluate(e.Curves[(int)(e.SizeSeparateAxes != 0 ? VfxCurveId3D.SizeY : VfxCurveId3D.SizeX)], effect.Curves, t, 0.5f);
        var most = 1e-6f;
        for (var k = 0; k <= 20; k++) most = MathF.Max(most, Over(e, k / 20f));
        json.WriteStartArray("size");
        foreach (var v in (ReadOnlySpan<float>)[Start(e, VfxCurveId3D.StartSizeX, 0f), Start(e, VfxCurveId3D.StartSizeX, 1f), Start(e, along, 0f), Start(e, along, 1f),
                     MathF.Sqrt(Over(e, 0f) / most), MathF.Sqrt(Over(e, 1f) / most)])
            json.WriteNumberValue(Math.Round(v, 4));
        json.WriteEndArray();
    }

    // The colours a particle goes through, as drawn before light and grade: its start colours over its life.
    private static void Colours(Utf8JsonWriter json, Vfx3D effect, in VfxEmitter3D e, bool trail)
    {
        for (var pick = 0; pick <= 1; pick++)
            for (var k = 0; k <= 10; k++)
            {
                var t = k / 10f;
                var c = VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.StartColor], effect.Gradients, 0f, pick);
                if (e.Has(VfxModules3D.ColorOverLifetime)) c *= VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.ColorOverLifetime], effect.Gradients, trail ? 0f : t, pick);
                if (trail)
                {
                    if (e.TrailInheritParticleColor == 0) c = Vector4.One;
                    c *= VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.TrailColorOverTrail], effect.Gradients, t, 0.5f) *
                         VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.TrailColorOverLifetime], effect.Gradients, t, 0.5f);
                }
                json.WriteStartArray();
                foreach (var v in (ReadOnlySpan<float>)[c.X, c.Y, c.Z, c.W]) json.WriteNumberValue(Math.Round(v, 3));
                json.WriteEndArray();
            }
    }
}
