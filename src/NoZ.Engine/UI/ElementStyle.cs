//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

public struct BackgroundStyle()
{
    public Color Color = Color.Transparent;
    public Color GradientColor = Color.Transparent;
    public float GradientAngle = 0;
    public IImage? Image = null;
    public Color ImageColor = Color.White;
    public ImageStretch ImageStretch = ImageStretch.Fill;

    public readonly bool HasGradient => !GradientColor.IsTransparent;
    public readonly bool HasImage => Image != null;
    public readonly bool IsTransparent => Color.IsTransparent && !HasGradient && !HasImage;

    public static implicit operator BackgroundStyle(Color color) => new() { Color = color };
    public static implicit operator BackgroundStyle(Sprite sprite) => new() { Image = sprite };
    public static implicit operator BackgroundStyle(Texture texture) => new() { Image = texture };
}

public enum TextOverflow : byte
{
    Overflow,
    Ellipsis,
    Scale,
    Wrap,
}

public struct TextStyle()
{
    public float FontSize = 16;
    public Color Color = NoZ.Color.White;
    public Align2 Align = new(NoZ.Align.Min, NoZ.Align.Center);
    public Font? Font = null;
    public ushort Order = 2;
    public TextOverflow Overflow = TextOverflow.Overflow;
    public Color OutlineColor = Color.Transparent;
    public float OutlineWidth = 0;
    public float OutlineSoftness = 0;
    public Func<TextStyle, WidgetFlags, TextStyle>? Resolve;

    public Align AlignX { readonly get => Align.X; set => Align.X = value; }
    public Align AlignY { readonly get => Align.Y; set => Align.Y = value; }

    public static readonly TextStyle Default = new();
    public static readonly TextStyle Centered = new() { Align = NoZ.Align.Center };
}

public struct ImageStyle()
{
    public Size2 Size = Size2.Default;
    public ImageStretch Stretch = ImageStretch.Uniform;
    public Align2 Align = NoZ.Align.Min;
    public float Scale = 1.0f;
    public Color Color = NoZ.Color.White;
    public BorderRadius BorderRadius = BorderRadius.Zero;
    public ushort Order = 1;
    public Color OverlayColor = Color.Transparent;
    public Func<ImageStyle, WidgetFlags, ImageStyle>? Resolve;

    public Size Width { readonly get => Size.Width; set => Size.Width = value; }
    public Size Height { readonly get => Size.Height; set => Size.Height = value; }
    public Align AlignX { readonly get => Align.X; set => Align.X = value; }
    public Align AlignY { readonly get => Align.Y; set => Align.Y = value; }

    public static readonly ImageStyle Default = new();
    public static readonly ImageStyle Center = new() { Align = NoZ.Align.Center };
    public static readonly ImageStyle Fill = new() { Stretch = ImageStretch.Fill };
    public static readonly ImageStyle UniformToFill = new() { Stretch = ImageStretch.UniformToFill };
}

public struct TransformStyle()
{
    public Vector2 Origin = new(0.5f, 0.5f);
    public Vector2 Translate = Vector2.Zero;
    public float Rotate = 0;
    public Vector2 Scale = Vector2.One;
}

public struct CollectionLayout()
{
    public int Columns = 1;
    public float ItemHeight = 0;
    public float ItemWidth = 0;
    public float Spacing = 0;
}

public struct PopupStyle()
{
    public Align2 Anchor = Align.Min;
    public Align2 PopupAlign = Align.Min;
    public float Spacing = 0;
    public bool ClampToScreen = false;
    public Rect AnchorRect = Rect.Zero;
    public float MinWidth = 0;
    public bool AutoClose = true;
    public bool Interactive = true;
    public bool ShowChecked = false;
    public bool ShowIcons = false;   

    public Align AnchorX { readonly get => Anchor.X; set => Anchor.X = value; }
    public Align AnchorY { readonly get => Anchor.Y; set => Anchor.Y = value; }
    public Align PopupAlignX { readonly get => PopupAlign.X; set => PopupAlign.X = value; }
    public Align PopupAlignY { readonly get => PopupAlign.Y; set => PopupAlign.Y = value; }
}

public struct TextInputStyle()
{
    public Size Width = Size.Percent(1);
    public Size Height = Size.Default;
    public float FontSize = 16;
    public Font? Font = null;
    public Color BackgroundColor = Color.Transparent;
    public Color TextColor = Color.White;
    public Color PlaceholderColor = new(0.4f, 0.4f, 0.4f, 1f);
    public Color SelectionColor = new(0.2f, 0.4f, 0.8f, 0.5f);
    public BorderRadius BorderRadius = BorderRadius.Zero;
    public float BorderWidth = 0;
    public Color BorderColor = Color.Transparent;
    public EdgeInsets Padding = EdgeInsets.Zero;
    public bool IsPassword = false;
    public InputScope Scope = InputScope.All;
    // Escape and Enter that leave the box (or make a new line in it) are used up by it: nothing else hears them. Off: who drew
    // the box may ask for them after it, as a rename field does. On, UI.HotExit says that it was left, and Escape gave the old text back.
    public bool KeepsKeys = false;
    public int PadMaxLength = 0;            // how much a pad's keys on the screen type (UI.PadKeyboard), 0: as much as they can
    public float LabelFontSize = 9;
    public Color LabelColor = new(0.47f, 0.47f, 0.47f, 1f);
    public float IconSize = 14;
    public float IconSpacing = 4;
    public Color IconColor = new(0.6f, 0.6f, 0.6f, 1f);

    public float MinWidth = 0;
    public float MaxWidth = float.MaxValue;
    public float MinHeight = 0;
    public float MaxHeight = float.MaxValue;

    public Func<TextInputStyle, WidgetFlags, TextInputStyle>? Resolve;
}

public struct ScrollableStyle()
{
    public float ScrollSpeed = 30f;
}

public struct SceneStyle()
{
    public Size2 Size = Size2.Default;
    public Color Color = Color.Transparent;
    public int SampleCount = 1;
    public bool PixelPerfect = false;
    public bool Depth = false;
    // What is drawn at an edge is weakened by its alpha already, as it is on a Color of nothing: laid over the
    // UI as it is, without a dark line round it. (Opaque shapes on a clear scene; shaders that blend write such colours.)
    public bool Premultiplied = false;
    // The scene's target format; null: the application's (RenderConfig.HDR: RGBA16F, else BGRA8).
    public TextureFormat? Format = null;
}
