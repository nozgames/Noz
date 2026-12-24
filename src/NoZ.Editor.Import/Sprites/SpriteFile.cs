//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The vector sprite file (`.sprite`, KDL v2; docs/SpriteFormat.md): a `version 1` header,
//  the sprite's header nodes (type, edges, skeleton, bone, sort, animated), then its paths and
//  groups, and for a generated sprite its `generate` block. SpriteDocument and its subclasses
//  read and write through this class; it holds no document, so tests and converters use it alone.
//
//  Parse never throws: text that isn't KDL, a node missing what it must have, a value of the
//  wrong kind or a node the format doesn't know is a Diagnostic (file(line,col)) and that item is
//  skipped; a file must start with `version 1`. Write is the canonical form: a file read and
//  written again unchanged is the same text (comments aside, which KdlDocument doesn't keep).
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor;

public readonly record struct SpriteDiagnostic(string File, int Line, int Column, string Message, bool IsError)
{
    public override string ToString()
    {
        var kind = IsError ? "error" : "warning";
        if (Line <= 0) return $"{File}: {kind}: {Message}";
        return Column > 0 ? $"{File}({Line},{Column}): {kind}: {Message}" : $"{File}({Line}): {kind}: {Message}";
    }
}

public sealed class SpriteFileGenerate
{
    public string Prompt = "";
    public string NegativePrompt = "";
    public string Seed = "";
    public string? Style;
}

public sealed class SpriteFile
{
    public const int FormatVersion = 1;
    public const string GeneratedType = "generated";

    public string File = "";
    public string NewLine = "\n";
    public string? Type;                    // null: a vector sprite; "generated"
    public EdgeInsets Edges = EdgeInsets.Zero;
    public string? Skeleton;
    public string? Bone;
    public string? Sort;
    public bool Animated;
    public SpriteGroup Root;
    public SpriteFileGenerate? Generate;
    public List<SpriteDiagnostic> Diagnostics = [];

    public SpriteFile(SpriteGroup? root = null)
    {
        Root = root ?? new SpriteGroup { Name = "Root" };
    }

    public bool HasErrors => Diagnostics.Exists(d => d.IsError);

    // The `type` a file says (null for a vector sprite), without reading the rest.
    public static string? SniffType(string text)
    {
        foreach (var raw in text.AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            if (!line.StartsWith("type ")) continue;
            var value = line[5..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            return value.ToString();
        }
        return null;
    }

    public static SpriteFile Load(string path, SpriteGroup? root = null) => Parse(System.IO.File.ReadAllText(path), path, root);

    public static SpriteFile Parse(string text, string file, SpriteGroup? root = null)
    {
        var sprite = new SpriteFile(root) { File = file };
        sprite.ReadKdl(text);
        return sprite;
    }

    private void Error(int line, int column, string message) => Diagnostics.Add(new SpriteDiagnostic(File, line, column, message, true));
    private void Warn(KdlNode node, string message) => Diagnostics.Add(new SpriteDiagnostic(File, node.Line, node.Column, message, false));
    private void Error(KdlException e) => Error(e.Line, e.Column, e.Reason);

    // ---- reading ----

    private void ReadKdl(string text)
    {
        KdlDocument document;
        try
        {
            document = KdlDocument.Parse(text, File);
            NewLine = document.NewLine;
            if (document.Nodes.Count == 0 || document.Nodes[0].Name != KdlDocument.VersionNode)
            {
                var first = document.Nodes.Count > 0 ? document.Nodes[0] : null;
                Error(first?.Line ?? 1, first?.Column ?? 1, "a sprite file starts with `version 1`");
                return;
            }
            document.ReadVersion(FormatVersion);
        }
        catch (KdlException e)
        {
            Error(e);
            return;
        }
        NewLine = document.NewLine;

        foreach (var node in document.Nodes)
        {
            try
            {
                switch (node.Name)
                {
                    case "type":
                        Type = node.GetString(0);
                        break;
                    case "edges":
                        Edges = new EdgeInsets(
                            node.PropFloat("top", 0), node.PropFloat("left", 0),
                            node.PropFloat("bottom", 0), node.PropFloat("right", 0));
                        foreach (var prop in node.Props)
                            if (prop.Name is not ("top" or "left" or "bottom" or "right"))
                                Warn(node, $"edges property `{prop.Name}` is ignored (expected top, left, bottom or right)");
                        break;
                    case "skeleton":
                        Skeleton = node.GetString(0);
                        break;
                    case "bone":
                        Bone = node.GetString(0);
                        break;
                    case "sort":
                        Sort = node.GetString(0);
                        break;
                    case "animated":
                        Animated = node.ArgCount == 0 || node.GetBool(0);
                        break;
                    case "path":
                        ReadPath(node, Root);
                        break;
                    case "group":
                        ReadGroup(node, Root);
                        break;
                    case "generate":
                        ReadGenerate(node);
                        break;
                    default:
                        Warn(node, $"unknown node `{node.Name}` is ignored (expected type, edges, skeleton, bone, sort, animated, path, group or generate)");
                        break;
                }
            }
            catch (KdlException e)
            {
                Error(e);
            }
        }
    }

    private void ReadGroup(KdlNode node, SpriteNode parent)
    {
        var group = new SpriteGroup { Name = node.ArgCount > 0 ? node.GetString(0) : "" };
        foreach (var child in node.Children ?? [])
        {
            try
            {
                switch (child.Name)
                {
                    case "hold": group.Hold = child.GetInt(0); break;
                    case "visible": group.Visible = child.GetBool(0); break;
                    case "locked": group.Locked = child.GetBool(0); break;
                    case "bone": group.BoneName = child.GetString(0); break;
                    case "sort": group.SortOrderId = child.GetString(0); break;
                    case "group": ReadGroup(child, group); break;
                    case "path": ReadPath(child, group); break;
                    default:
                        Warn(child, $"`{child.Name}` in a group is ignored (expected hold, visible, locked, bone, sort, group or path)");
                        break;
                }
            }
            catch (KdlException e)
            {
                Error(e);
            }
        }
        parent.Add(group);
    }

    private void ReadPath(KdlNode node, SpriteNode parent)
    {
        var path = new SpritePath { Name = node.ArgCount > 0 ? node.GetString(0) : "" };
        var contours = 0;
        foreach (var child in node.Children ?? [])
        {
            try
            {
                switch (child.Name)
                {
                    case "hold": path.Hold = child.GetInt(0); break;
                    case "visible": path.Visible = child.GetBool(0); break;
                    case "locked": path.Locked = child.GetBool(0); break;
                    case "translate": path.PathTranslation = new Vector2(child.GetFloat(0), child.GetFloat(1)); break;
                    case "rotate": path.PathRotation = ToRadians(child.GetFloat(0)); break;
                    case "scale": path.PathScale = new Vector2(child.GetFloat(0), child.GetFloat(1)); break;
                    case "operation":
                        path.Operation = child.GetString(0) switch
                        {
                            "normal" => SpritePathOperation.Normal,
                            "subtract" => SpritePathOperation.Subtract,
                            "clip" => SpritePathOperation.Clip,
                            var other => throw child.Arg(0).Error($"unknown operation `{other}` (expected normal, subtract or clip)"),
                        };
                        break;
                    case "fill":
                        path.FillColor = ReadColor(child.Arg(0));
                        break;
                    case "stroke":
                        path.StrokeColor = ReadColor(child.Arg(0));
                        if (child.Prop("width") is { } width)
                        {
                            var w = width.AsInt();
                            if (w is < 0 or > 255) throw width.Error("a stroke width is a whole number from 0 to 255");
                            path.StrokeWidth = (byte)w;
                        }
                        break;
                    case "strokejoin":
                        path.StrokeJoin = child.GetString(0) switch
                        {
                            "round" => SpriteStrokeJoin.Round,
                            "miter" => SpriteStrokeJoin.Miter,
                            "bevel" => SpriteStrokeJoin.Bevel,
                            var other => throw child.Arg(0).Error($"unknown stroke join `{other}` (expected round, miter or bevel)"),
                        };
                        break;
                    case "contour":
                    {
                        // A path starts with one empty contour; the first block fills it.
                        var contour = contours == 0 ? path.Contours[0] : new SpriteContour();
                        if (contours > 0) path.Contours.Add(contour);
                        contours++;
                        contour.Open = child.PropBool("open", false);
                        ReadAnchors(child, contour);
                        break;
                    }
                    default:
                        Warn(child, $"`{child.Name}` in a path is ignored (expected hold, visible, locked, translate, rotate, scale, operation, fill, stroke, strokejoin or contour)");
                        break;
                }
            }
            catch (KdlException e)
            {
                Error(e);
            }
        }
        parent.Add(path);
    }

    private void ReadAnchors(KdlNode node, SpriteContour contour)
    {
        foreach (var a in node.Children ?? [])
        {
            if (a.Name != "a")
            {
                Warn(a, $"`{a.Name}` in a contour is ignored (an anchor is `a x y [curve]`)");
                continue;
            }
            try
            {
                if (a.ArgCount is < 2 or > 3)
                    throw a.Error($"an anchor is `a x y [curve]`, this one has {a.ArgCount} value{(a.ArgCount == 1 ? "" : "s")}");
                contour.Anchors.Add(new SpritePathAnchor
                {
                    Position = new Vector2(a.GetFloat(0), a.GetFloat(1)),
                    Curve = a.ArgCount > 2 ? a.GetFloat(2) : 0f,
                });
            }
            catch (KdlException e)
            {
                Error(e);
            }
        }
    }

    private void ReadGenerate(KdlNode node)
    {
        var generate = Generate ??= new SpriteFileGenerate();
        foreach (var child in node.Children ?? [])
        {
            try
            {
                switch (child.Name)
                {
                    case "prompt": generate.Prompt = child.GetString(0); break;
                    case "prompt_neg": generate.NegativePrompt = child.GetString(0); break;
                    case "seed":
                        var seed = child.Arg(0);
                        generate.Seed = seed.IsNumber ? seed.Text : seed.AsString();
                        break;
                    case "style": generate.Style = child.GetString(0); break;
                    default:
                        Warn(child, $"`{child.Name}` in generate is ignored (expected prompt, prompt_neg, seed or style)");
                        break;
                }
            }
            catch (KdlException e)
            {
                Error(e);
            }
        }
    }

    // "#RRGGBB" or "#RRGGBBAA".
    public static bool TryParseColor(string text, out Color32 color)
    {
        color = default;
        if (text.Length is not (7 or 9) || text[0] != '#') return false;
        if (!uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return false;
        if (text.Length == 7) value = (value << 8) | 0xFF;
        color = new Color32((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    private static Color32 ReadColor(KdlValue value)
    {
        var text = value.AsString();
        if (!TryParseColor(text, out var color))
            throw value.Error($"a colour is \"#RRGGBB\" or \"#RRGGBBAA\" (hex), not \"{text}\"");
        return color;
    }

    public static string FormatColor(Color32 c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";

    // The file holds degrees; the path radians. The same expression the old format read with,
    // so a converted file's rotation is the same float.
    public static float ToRadians(float degrees) => degrees * MathF.PI / 180f;

    // ---- writing ----

    public string Write()
    {
        var document = new KdlDocument { Version = FormatVersion, NewLine = NewLine };
        if (Type != null)
            document.Add(new KdlNode("type", KdlValue.FromString(Type)));
        if (!Edges.IsZero)
            document.Add(new KdlNode("edges")
                .SetProp("top", Number(Edges.T)).SetProp("left", Number(Edges.L))
                .SetProp("bottom", Number(Edges.B)).SetProp("right", Number(Edges.R)));
        if (Skeleton != null)
            document.Add(new KdlNode("skeleton", KdlValue.FromString(Skeleton)));
        if (Bone != null)
            document.Add(new KdlNode("bone", KdlValue.FromString(Bone)));
        if (Sort != null)
            document.Add(new KdlNode("sort", KdlValue.FromString(Sort)));
        if (Animated)
            document.Add(new KdlNode("animated"));

        foreach (var child in Root.Children)
        {
            if (child is SpritePath path)
                document.Add(WritePath(path));
            else if (child is SpriteGroup group)
                document.Add(WriteGroup(group));
        }

        if (Generate != null)
        {
            var generate = document.Add(new KdlNode("generate") { Children = [] });
            if (Generate.Prompt.Length > 0) generate.AddChild(new KdlNode("prompt", KdlValue.FromString(Generate.Prompt)));
            if (Generate.NegativePrompt.Length > 0) generate.AddChild(new KdlNode("prompt_neg", KdlValue.FromString(Generate.NegativePrompt)));
            if (Generate.Seed.Length > 0) generate.AddChild(new KdlNode("seed", KdlValue.FromString(Generate.Seed)));
            if (!string.IsNullOrEmpty(Generate.Style)) generate.AddChild(new KdlNode("style", KdlValue.FromString(Generate.Style)));
        }

        return KdlWriter.Write(document);
    }

    public static KdlNode WriteGroup(SpriteGroup group)
    {
        var node = new KdlNode("group", KdlValue.FromString(group.Name ?? "")) { Children = [] };
        if (group.Hold > 0) node.AddChild(new KdlNode("hold").AddArg(group.Hold));
        if (!group.Visible) node.AddChild(new KdlNode("visible", KdlValue.FromBool(false)));
        if (group.Locked) node.AddChild(new KdlNode("locked", KdlValue.FromBool(true)));
        if (group.BoneName != null) node.AddChild(new KdlNode("bone", KdlValue.FromString(group.BoneName)));
        if (group.SortOrderId != null) node.AddChild(new KdlNode("sort", KdlValue.FromString(group.SortOrderId)));
        foreach (var child in group.Children)
        {
            if (child is SpritePath path)
                node.AddChild(WritePath(path));
            else if (child is SpriteGroup childGroup)
                node.AddChild(WriteGroup(childGroup));
        }
        return node;
    }

    public static KdlNode WritePath(SpritePath path)
    {
        var node = new KdlNode("path") { Children = [] };
        if (!string.IsNullOrEmpty(path.Name)) node.AddArg(path.Name);

        if (path.Hold > 0) node.AddChild(new KdlNode("hold").AddArg(path.Hold));
        if (!path.Visible) node.AddChild(new KdlNode("visible", KdlValue.FromBool(false)));
        if (path.Locked) node.AddChild(new KdlNode("locked", KdlValue.FromBool(true)));

        if (path.PathTranslation != Vector2.Zero)
            node.AddChild(new KdlNode("translate", Number(path.PathTranslation.X), Number(path.PathTranslation.Y)));
        if (path.PathRotation != 0f)
            node.AddChild(new KdlNode("rotate", Degrees(path.PathRotation)));
        if (path.PathScale != Vector2.One)
            node.AddChild(new KdlNode("scale", Number(path.PathScale.X), Number(path.PathScale.Y)));

        if (path.Operation != SpritePathOperation.Normal)
            node.AddChild(new KdlNode("operation", KdlValue.FromString(path.Operation.ToString().ToLowerInvariant())));
        node.AddChild(new KdlNode("fill", KdlValue.FromString(FormatColor(path.FillColor))));
        if (path.StrokeColor.A > 0)
        {
            node.AddChild(new KdlNode("stroke", KdlValue.FromString(FormatColor(path.StrokeColor))).SetProp("width", KdlValue.FromNumber(path.StrokeWidth)));
            if (path.StrokeJoin != SpriteStrokeJoin.Round)
                node.AddChild(new KdlNode("strokejoin", KdlValue.FromString(path.StrokeJoin.ToString().ToLowerInvariant())));
        }

        // A new path holds one empty contour: nothing to write for it.
        if (path.Contours.Count == 1 && path.Contours[0].Anchors.Count == 0 && !path.Contours[0].Open)
            return node;

        foreach (var contour in path.Contours)
        {
            var c = new KdlNode("contour");
            if (contour.Open) c.SetProp("open", KdlValue.FromBool(true));
            if (contour.Anchors.Count > 0) c.Children = [];
            foreach (var anchor in contour.Anchors)
            {
                var a = new KdlNode("a", Number(anchor.Position.X), Number(anchor.Position.Y));
                if (MathF.Abs(anchor.Curve) > float.Epsilon) a.AddArg(Number(anchor.Curve));
                c.AddChild(a);
            }
            node.AddChild(c);
        }
        return node;
    }

    // The shortest text that reads back to the same float ("0.03663446", "-2", "0").
    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);

    // The rotation in degrees: the shortest decimal that ToRadians turns back into exactly this
    // radian value, so a save never moves a path (a file's "45" stays 45). Every rotation read
    // from a file has one; one the editor computed may fall between two degree floats, and then
    // the nearest is written (an ulp off, once: from then on it reads and writes back exactly).
    public static KdlValue Degrees(float radians)
    {
        var degrees = radians * 180f / MathF.PI;
        if (!float.IsFinite(degrees)) return Number(degrees);
        for (var decimals = 0; decimals <= 6; decimals++)
        {
            var rounded = (float)Math.Round(degrees, decimals, MidpointRounding.AwayFromZero);
            if (ToRadians(rounded) == radians) return Number(rounded);
        }
        var best = degrees;
        var bestError = MathF.Abs(ToRadians(degrees) - radians);
        float down = degrees, up = degrees;
        for (var i = 0; i < 8 && bestError > 0; i++)
        {
            down = MathF.BitDecrement(down);
            up = MathF.BitIncrement(up);
            foreach (var candidate in (ReadOnlySpan<float>)[down, up])
            {
                var error = MathF.Abs(ToRadians(candidate) - radians);
                if (error < bestError)
                {
                    best = candidate;
                    bestError = error;
                }
            }
        }
        return Number(best);
    }
}
