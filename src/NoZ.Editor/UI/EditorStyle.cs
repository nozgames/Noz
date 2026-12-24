//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public static class EditorStyle
{
    // :font — the editor's one UI font (UI.DefaultFont); every label, name and overlay draws with it.
    // Choices imported in assets/editor/fonts: RobotoMedium, RobotoRegular.
    public const string FontName = EditorAssets.Names.RobotoMedium;

    // :palette — Colors from Components.pen design system (cool greys)
    public static class Palette
    {
        // Surface Backgrounds (darkest → lightest)
        public static readonly Color Popup = Color.FromRgb(0x161618);
        public static readonly Color Control = Color.FromRgb(0x1A1A1C);
        public static readonly Color Panel = Color.FromRgb(0x242426);
        public static readonly Color Separator = Color.FromRgb(0x2B2C2E);
        public static readonly Color Canvas = Color.FromRgb(0x303134);
        public static readonly Color Active = Color.FromRgb(0x3A3B3E);

        // Primary
        public static readonly Color Primary = Color.FromRgb(0xE83A3A);
        public static readonly Color PrimaryHover = Color.FromRgb(0xF04848);
        public static readonly Color PrimaryDisabled = Color.FromRgba(0xE83A3A44);

        // Path editor
        public static readonly Color PathSegment = Color.FromRgb(0x000000);
        public static readonly Color PathAnchor = Color.FromRgb(0x000000);

        // Text & Icon (3-tier: primary, secondary, disabled)
        public static readonly Color Content = Color.FromRgb(0xE8E8E8);
        public static readonly Color SecondaryText = Color.FromRgb(0x999999);
        public static readonly Color Disabled = Color.FromRgb(0x666666);

        // State
        public static readonly Color TextSelection = Color.FromRgba(0xE83A3A44);
        public static readonly Color SelectionOutline = Color.FromRgba(0xE83A3A66);
        public static readonly Color SelectionFill = Color.FromRgba(0xE83A3A11);
        public static readonly Color FocusRing = Primary;
    }

    // Error color
    public static readonly Color ErrorColor = Color.FromRgb(0xdf6b6d);

    // Mesh (used by shape/skeleton editors)
    public const float MeshEdgeWidth = 0.02f;
    public const float MeshVertexSize = 0.12f;
    public const float MeshWeightOutlineSize = 0.20f;
    public const float MeshWeightSize = 0.19f;

    public static readonly ContainerStyle Panel = new()
    {
        Background = Palette.Panel,
        Spacing = Control.Spacing
    };

    public static readonly ContainerStyle Item = new()
    {
        Height = Control.Height,
        Padding = EdgeInsets.LeftRight(Control.Spacing),
        Spacing = Control.Spacing,
        Resolve = (s, f) =>
        {
            if ((f & WidgetFlags.Hovered) != 0) s.Background = Palette.Active;
            return s;
        },
    };

    public static readonly ContainerStyle ItemSelected = Item with
    {
        Background = Palette.Active,
    };

    public static readonly PopupStyle PopupLeft = new()
    {
        AnchorX = Align.Min,
        AnchorY = Align.Min,
        PopupAlignX = Align.Max,
        PopupAlignY = Align.Min,
        Spacing = Control.Spacing,
        ClampToScreen = true,
    };

    public static readonly PopupStyle PopupAbove = new()
    {
        AnchorX = Align.Min,
        AnchorY = Align.Min,
        PopupAlignX = Align.Min,
        PopupAlignY = Align.Max,
        Spacing = Control.Spacing,
        ClampToScreen = true,
    };

    public static readonly PopupStyle PopupBelow = new()
    {
        AnchorX = Align.Max,
        AnchorY = Align.Max,
        PopupAlignX = Align.Max,
        PopupAlignY = Align.Min,
        Spacing = Control.Spacing,
        ClampToScreen = true,
    };

    public static readonly PopupStyle PopupBottomRight = new()
    {
        AnchorX = Align.Max,
        AnchorY = Align.Max,
        PopupAlignX = Align.Max,
        PopupAlignY = Align.Min,
        Spacing = Control.Spacing,
        ClampToScreen = true,
    };

    public static readonly ContainerStyle Tooltip = new()
    {
        Background = Palette.Popup,
        BorderRadius = Control.BorderRadius,
        Padding = EdgeInsets.Symmetric(4, 8),
    };


    // :icon
    public static class Icon
    {
        public const float Size = 11.0f;
        public const float LargeSize = 13.0f;
        public const float SmallSize = 9.0f;
        public const float HugeSize = 18.0f;

        public static readonly ImageStyle Primary = new()
        {
            Color = Palette.Content,
            Size = Size,
            Align = Align.Center
        };

        public static readonly ImageStyle Secondary = Primary with { Color = Palette.SecondaryText };

        public static readonly ImageStyle Large = Primary with { Size = LargeSize };
        public static readonly ImageStyle SecondaryLarge = Secondary with { Size = LargeSize };    
    }

    // :text
    public static class Text
    {
        public const float Size = 11.0f;

        public readonly static TextStyle Primary = new()
        {
            FontSize = Size,
            Color = Palette.Content,
            AlignX = Align.Min,
            AlignY = Align.Center
        };

        public readonly static TextStyle Secondary = Primary with { Color = Palette.SecondaryText };
        public readonly static TextStyle Disabled = Primary with { Color = Palette.Disabled };
        public readonly static TextStyle SecondarySmall = Secondary with { FontSize = 9.0f };
    }

    // :workspace
    public static class Workspace
    {
        public static readonly Color SelectionColor = Palette.Primary;
        public static readonly Color FillColor = Palette.Canvas;
        public static readonly Color GridColor = Palette.Active;
        public static readonly Color BoundsColor = Color.FromRgb(0x212121);
        // A document whose picture is still coming (a 3D thumbnail): its icon in this, a shade
        // off the canvas, not white.
        public static readonly Color PlaceholderColor = Palette.Active;
        public static readonly Color OriginColor = Palette.Primary.MultiplyValue(0.75f);
        public const float XrayAlpha = 0.5f;
        public const float OriginSize = 0.1f;
        public const float DocumentBoundsLineWidth = 0.015f;
        public static readonly Color NameColor = Palette.Content;
        public static readonly Color NameOutlineColor = Palette.Popup;
        public static readonly Color SelectedNameColor = Palette.Primary;
        public const float NameSize = 0.25f;
        public const float NamePadding = 0.26f;
        public const float NameOutline = 0.15f;
        public const float GridAlpha = 0.8f;
        public const float GridZeroAlpha = 1.0f;
        public const float Padding = 16f;
    }

    // :control — Global control dimensions
    public static class Control
    {
        public const float TextSize = EditorStyle.Text.Size;
        public const float IconSize = EditorStyle.Icon.Size;
        public const float Height = 27.0f;
        public const float BorderRadius = 3.0f;
        public const float Spacing = 4.0f;
        public const float ContentPadding = 3.0f;

        public static readonly ContainerStyle Root = new()
        {
            Height = Height,
            Spacing = Spacing,
            Padding = EdgeInsets.Symmetric(ContentPadding, ContentPadding * 2)
        };

        public static readonly ContainerStyle RootHovered = Root with
        {
            BorderWidth = 1,
            BorderColor = Palette.FocusRing,
            BorderRadius = BorderRadius
        };

        public static readonly ContainerStyle Fill = new()
        {
            Background = Palette.Control,
            BorderRadius = BorderRadius,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Disabled) != 0) return s with { Background = Color.Transparent };
                if ((f & WidgetFlags.Checked) != 0) return s with { Background = Palette.Active };
                if ((f & WidgetFlags.Hovered) != 0) return s with { Background = Palette.Active };
                return s;
            },
        };

        public static readonly ContainerStyle Content = new()
        {
            Padding = EdgeInsets.All(ContentPadding),
            Spacing = Spacing
        };

        // Legacy — used by popup system (EditorUI.cs) and ColorPicker
        public static readonly ContainerStyle HoverFill = Fill with { Background = Palette.Active, Resolve = null };
        public static readonly ContainerStyle SelectedFill = Fill with { Background = Palette.Active, Resolve = null };

        public readonly static TextStyle Text = new()
        {
            FontSize = TextSize,
            Color = Palette.Content,
            AlignX = Align.Min,
            AlignY = Align.Center,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Disabled) != 0) return s with { Color = Palette.Disabled };
                return s;
            },
        };

        public readonly static TextStyle DisabledText = Text with { Color = Palette.Disabled, Resolve = null };
        public readonly static TextStyle HoveredText = Text with { Color = Palette.Content, Resolve = null };
        public readonly static TextStyle SelectedText = Text with { Color = Palette.Content, Resolve = null };

        public readonly static TextStyle PlaceholderText = new()
        {
            FontSize = TextSize,
            Color = Palette.Disabled,
            AlignX = Align.Min,
            AlignY = Align.Center,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Checked) != 0) return s with { Color = Palette.Content };
                if ((f & WidgetFlags.Hovered) != 0) return s with { Color = Palette.SecondaryText };
                return s;
            },
        };

        public static readonly ImageStyle Icon = new()
        {
            Color = Palette.Content,
            Size = IconSize,
            AlignX = Align.Center,
            AlignY = Align.Center,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Disabled) != 0) return s with { Color = Palette.Disabled };
                return s;
            },
        };

        public static readonly ImageStyle IconSecondary = Icon with { Color = Palette.SecondaryText };

        // Legacy — used by popup system (EditorUI.cs)
        public static readonly ImageStyle SelectedIcon = Icon with { Color = Palette.Content, Resolve = null };
        public static readonly ImageStyle DisabledIcon = Icon with { Color = Palette.Disabled, Resolve = null };
        public static readonly ImageStyle HoveredIcon = Icon with { Color = Palette.Content, Resolve = null };
    }



    // :popup
    public static class Popup
    {
        public static readonly PopupStyle Left = new()
        {
            AnchorX = Align.Min,
            AnchorY = Align.Min,
            Spacing = 2.0f,
            PopupAlignX = Align.Max,
            PopupAlignY = Align.Min,
            ClampToScreen = true,
        };

        public readonly static ContainerStyle Root = new()
        {
            AlignX = Align.Center,
            AlignY = Align.Center,
            Padding = EdgeInsets.All(3),
            Background = Palette.Popup,
            BorderRadius = Control.BorderRadius,
        };
        public readonly static ContainerStyle Item = Control.Root;
        public readonly static ContainerStyle ItemContent = Control.Content;
        public readonly static ContainerStyle TitleItem = Item with
        {
            Padding = EdgeInsets.LeftRight(4.0f)
        };
        
        public readonly static ContainerStyle Separator = new() {
            Height = 1,
            Margin = EdgeInsets.Symmetric(2,0),
            Background = Palette.Separator
        };
        public readonly static TextStyle Title = new()
        {
            FontSize = Control.TextSize,
            AlignX = Align.Min,
            AlignY = Align.Center,
            Color = Palette.SecondaryText,
        };

        public readonly static ContainerStyle CheckContent = new()
        {
            Width = Control.Height / 2,
            AlignY = Align.Center
        };
    }

    // :button
    public static class Button
    {
        public const float IconSize = 9.0f;

        public static readonly ButtonStyle Primary = new()
        {
            Width = Size.Fit,
            MinWidth = 54.0f,
            Height = Control.Height,
            Background = Palette.Primary,
            ContentColor = Palette.Content,
            FontSize = Control.TextSize,
            IconSize = IconSize,
            Spacing = Control.Spacing,
            BorderRadius = Control.BorderRadius,
            Padding = EdgeInsets.LeftRight(8),
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Disabled) != 0) return s with
                {
                    Background = Palette.PrimaryDisabled,
                    ContentColor = Palette.Disabled
                };
                if ((f & WidgetFlags.Hovered) != 0) return s with
                {
                    Background = Palette.PrimaryHover
                };
                return s;
            },
        };

        public static readonly ButtonStyle Secondary = new()
        {
            Width = Size.Fit,
            MinWidth = 54.0f,
            Height = Control.Height,
            Background = Palette.Canvas,
            ContentColor = Palette.SecondaryText,
            FontSize = Control.TextSize,
            IconSize = IconSize,
            Spacing = Control.Spacing,
            BorderRadius = Control.BorderRadius,
            Padding = EdgeInsets.LeftRight(8),
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Disabled) != 0) return s with { Background = Palette.Canvas, ContentColor = Palette.Disabled };
                if ((f & WidgetFlags.Hovered) != 0) return s with { Background = Palette.Active, ContentColor = Palette.Content };
                return s;
            },
        };

        public static readonly ButtonStyle ToggleIcon = new()
        {
            Width = Control.Height,
            Height = Control.Height,
            Background = Color.Transparent,
            ContentColor = Palette.Content,
            IconSize = Icon.LargeSize,
            BorderRadius = Control.BorderRadius,
            Padding = EdgeInsets.All(3),
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Disabled) != 0)
                {
                    s.ContentColor = Palette.Disabled;
                    return s;
                }
                if ((f & WidgetFlags.Checked) != 0) s.Background = Palette.Canvas;
                if ((f & WidgetFlags.Hovered) != 0) { s.BorderWidth = 1; s.BorderColor = Palette.FocusRing; }
                return s;
            },
        };

        public static readonly ButtonStyle IconOnly = new()
        {
            Width = Control.Height,
            Height = Control.Height,
            Background = Color.Transparent,
            ContentColor = Palette.Content,
            IconSize = Icon.LargeSize,
            BorderRadius = Control.BorderRadius,
            Padding = 3,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Hovered) != 0) s.Background = Palette.Active;
                return s;
            },
        };
    }

    public static DropDownStyle DropDown = new()
    {
        Width = Size.Default,
        Height = Control.Height,
        Color = Palette.Control,
        ContentColor = Palette.Content,
        IconColor = Palette.SecondaryText,
        FontSize = Control.TextSize,
        IconSize = Control.IconSize,
        ArrowSize = 9.0f,
        Spacing = Control.Spacing,
        BorderRadius = Control.BorderRadius,
        Padding = EdgeInsets.LeftRight(7),
        ArrowIcon = EditorAssets.Sprites.IconFoldoutClosed,
        Resolve = (s, f) =>
        {
            if ((f & WidgetFlags.Disabled) != 0) return s with
            {
                Color = Palette.Control,
                ContentColor = Palette.Disabled
            };
            if ((f & WidgetFlags.Checked) != 0) return s with { Color = Palette.Active, IconColor = Palette.Content };
            if ((f & WidgetFlags.Hovered) != 0) return s with { Color = Palette.Active, IconColor = Palette.Content };
            return s;
        },
    };

    private static readonly Func<TextInputStyle, WidgetFlags, TextInputStyle> TextInputResolve = (s, f) =>
    {
        if (f.HasFlag(WidgetFlags.Hot) || f.HasFlag(WidgetFlags.Hovered))
            s.BorderColor = Palette.FocusRing;
        return s;
    };

    public static readonly TextInputStyle TextInput = new()
    {
        Height = Control.Height,
        FontSize = Control.TextSize,
        TextColor = Palette.Content,
        PlaceholderColor = Palette.Disabled,
        SelectionColor = Palette.TextSelection,
        BackgroundColor = Palette.Control,
        BorderRadius = Control.BorderRadius,
        BorderWidth = 1.0f,
        BorderColor = Palette.Control,
        Padding = EdgeInsets.Symmetric(4, 5),
        IconSize = Control.IconSize,
        IconColor = Palette.SecondaryText,
        LabelFontSize = 9,
        LabelColor = Palette.SecondaryText,
        Resolve = TextInputResolve,
    };

    public static readonly TextInputStyle TextArea = TextInput with
    {
        Height = Size.Fit,
        MinHeight = Control.Height,
        BorderRadius = Control.BorderRadius,
        Resolve = TextInputResolve,
    };

    public static class List
    {
        public const float ItemHeight = 27f;
        public const float ItemPadding = 6f;
        public static readonly Color ItemSelectedFillColor = Palette.Active;
        public static readonly Color ItemSelectedTextColor = Palette.Content;
        public static readonly Color ItemTextColor = Palette.Content;
        public static readonly Color HeaderTextColor = Palette.Content;
    }

    public static class BoxSelect
    {
        public const float LineWidth = 0.02f;
        public static readonly Color LineColor = Palette.Primary;
        public static readonly Color FillColor = Palette.SelectionFill;
    }

    public static class CommandPalette
    {
        public static readonly ContainerStyle Root = Popup.Root with
        {
            Width = 440.0f,
            Height = Size.Fit,
            MinHeight = 100.0f,
            Spacing = Control.Spacing,
            Padding = Control.Spacing
        };

        public static readonly TextInputStyle SearchTextBox = new()
        {
            FontSize = Control.TextSize,
            TextColor = Palette.Content,
            SelectionColor = Palette.TextSelection,
            PlaceholderColor = Palette.Disabled,
            IconSize = Control.IconSize,
            IconColor = Palette.SecondaryText,
            IconSpacing = Control.Spacing,
        };

        public static readonly ContainerStyle CommandList = new()
        {
            Height = Control.Height * 10
        };

        public static readonly ContainerStyle Item = new()
        {
            Height = Control.Height,
            Padding = EdgeInsets.LeftRight(Control.Spacing),
            Spacing = 6.0f
        };

        public static readonly ContainerStyle SelectedItem = Item with
        {
            Background = Palette.Active,
            BorderRadius = Control.BorderRadius
        };

        public static readonly ScrollBarStyle ScrollBar = new()
        {
            Width = 6f,
            MinThumbHeight = 20f,
            TrackColor = Color.Transparent,
            ThumbColor = Palette.Active,
            BorderRadius = 3f,
            Padding = 2f,
            Visibility = ScrollBarVisibility.Auto
        };
    }

    // :projecttree — the left panel's project tree (Workspace.Outliner.cs)
    public static class ProjectTree
    {
        public static readonly ContainerStyle Search = new()
        {
            Height = Control.Height,
            Background = Palette.Control,
            BorderRadius = Control.BorderRadius,
            Padding = EdgeInsets.LeftRight(Control.Spacing),
            Spacing = Control.Spacing,
        };

        public static readonly TextInputStyle SearchTextBox = CommandPalette.SearchTextBox with { Height = Control.Height };

        public static readonly ContainerStyle Hint = new()
        {
            Height = Control.Height,
            AlignX = Align.Center,
            AlignY = Align.Center,
        };
    }

    // :assetpalette
    public static class AssetPalette
    {
        // The widest and the most rows it takes: a small window gets a narrower one with fewer
        // (AssetPalette.Fit), whole ones.
        public const float Width = 464.0f;
        public const int ListRows = 8;
        public const int GridRows = 4;

        // A list row: a square for the thumbnail or the type's icon, large enough to know a mesh by.
        public const float RowHeight = 40.0f;
        public const float ThumbnailSize = 36.0f;
        public const float IconSize = 16.0f;
        public const float RowSpacing = 8.0f;

        public static readonly ContainerStyle Root = Popup.Root with
        {
            Height = Size.Fit,
            Padding = EdgeInsets.All(Control.Spacing),
            Spacing = Control.Spacing
        };

        public static readonly TextInputStyle SearchTextBox = CommandPalette.SearchTextBox with { Height = Control.Height };

        public static readonly ContainerStyle Separator = Popup.Separator with { Margin = EdgeInsets.Zero };

        public static readonly ContainerStyle Item = new()
        {
            Height = RowHeight,
            Padding = new EdgeInsets(2, 2, 2, RowSpacing),
            Spacing = RowSpacing
        };

        public static readonly ContainerStyle SelectedItem = Item with
        {
            Background = Palette.Active,
            BorderRadius = Control.BorderRadius
        };

        public static readonly ContainerStyle Thumbnail = new()
        {
            Width = ThumbnailSize,
            Height = ThumbnailSize,
            AlignX = Align.Center,
            AlignY = Align.Center
        };

        public static readonly ContainerStyle Hint = new()
        {
            AlignX = Align.Center,
            AlignY = Align.Center
        };

        public static readonly TextStyle GridLabel = new()
        {
            FontSize = 7,
            Color = Palette.SecondaryText,
            AlignX = Align.Center,
            AlignY = Align.Min,
            Overflow = TextOverflow.Ellipsis
        };
    }

    // :shape
    public static class SpritePath
    {
        public const float AnchorSize = 0.2f;
        public const float AnchorHitSize = AnchorSize;
        public const float AnchorOutlineSize = 0.04f;
        public const float SegmentLineWidth = 0.02f;
        public const float SegmentHitSize = SegmentLineWidth * 12.0f;
        public const float RotateHandleScale = 0.6f;
        public const float RotateHandleOffset = AnchorSize * 1.2f;

        public static float AnchorHitRadius => AnchorHitSize * Gizmos.ZoomRefScale;
        public static float SegmentHitRadius => SegmentHitSize * Gizmos.ZoomRefScale;
    }

    // :skeleton
    public static class Skeleton
    {
        public static readonly Color BoneColor = Color.FromRgb(0x212121);
        public static readonly Color SelectedBoneColor = Palette.Primary;
        public const float BoneLineWidth = 0.015f;
        public const float BoneBaseRatio = 0.08f;
        public const float BoneHitThreshold = 0.2f;

        public static readonly Color JointColor = Color.Black;
        public const float JointSize = 0.22f;
        public const float JointHitSize = JointSize * 2.0f;

        public static readonly Color ParentLineColor = Color.FromRgb(0x212121);

        public static readonly Color EnvelopeColor = Color.FromRgba(0x4488FF80);
        public const float EnvelopeLineWidth = 0.01f;
    }

    // :toolbar
    public static class Toolbar
    {
        public static readonly ContainerStyle Root = Panel with 
        {
            Padding = EdgeInsets.Symmetric(3, Control.Spacing),
            Spacing = Control.Spacing,
            Height = Size.Fit
        };

        public static readonly ContainerStyle Spacer = new()
        {
            Width = 1,
            Background = Palette.Active,
            Margin = EdgeInsets.LeftRight(2)
        };
    }

    public static class Shortcut
    {
        public static readonly ContainerStyle ListContainer = new()
        {
            Spacing = 2.0f,
            AlignX = Align.Min,
            AlignY = Align.Center,
            Width = Size.Fit
        };

        public static readonly ContainerStyle RootContainer = new()
        {
            MinWidth = 18.0f,
            Height = 18.0f,
            AlignX = Align.Center,
            AlignY = Align.Center,
            Padding = EdgeInsets.LeftRight(5),
            BorderRadius = Control.BorderRadius
        };

        public static readonly TextStyle Text = Control.Text with { Color = Palette.SecondaryText };
    }

    // :contextmenu
    public static class ContextMenu
    {
        public const float SeparatorHeight = 1f;
        public const float SeparatorSpacing = 4f;
        public static readonly Color TitleColor = Palette.Disabled;
        public static readonly Color SeparatorColor = Palette.Separator;
        public static readonly ContainerStyle Menu = Popup.Root with {
            Size = Size2.Fit,
            AlignX = Align.Min,
            AlignY = Align.Min,
        };

        public static readonly ContainerStyle Item = Popup.Item with
        {
            Width = Size.Default,
            MinWidth = 140.0f,
            Spacing = 0.0f,
            Padding = EdgeInsets.LeftRight(4.0f, 4.0f)
        };

        public static readonly ContainerStyle ItemRight = ContainerStyle.Default with
        {
            Width = 80f
        };

        public static PopupMenuStyle Style = new()
        {
            BackgroundColor = Palette.Popup,
            BorderRadius = Control.BorderRadius,
            BorderWidth = 0,
            BorderColor = Color.Transparent,
            Padding = EdgeInsets.Symmetric(4, 0),
            MinWidth = 180,
            ItemHeight = Control.Height,
            ItemPadding = EdgeInsets.LeftRight(10.0f, 10.0f),
            ItemContentPadding = Control.ContentPadding,
            ItemContentSpacing = 6,
            ItemHoverColor = Palette.Active,
            FontSize = Control.TextSize,
            TextColor = Palette.Content,
            DisabledTextColor = Palette.Disabled,
            IconSize = Control.IconSize,
            CheckWidth = Control.Height / 2,
            SeparatorHeight = 1,
            SeparatorMargin = EdgeInsets.Symmetric(2, 4),
            SeparatorColor = Palette.Separator,
            TitleFontSize = Control.TextSize,
            TitleColor = Palette.SecondaryText,
            TitlePadding = EdgeInsets.LeftRight(10.0f),
            ShortcutColor = Palette.SecondaryText,
            SubmenuSpacing = Control.Spacing,
            CheckIcon = EditorAssets.Sprites.IconCheck,
            SubmenuIcon = EditorAssets.Sprites.IconSubmenu,
        };
    }

    // :confirm
    public static class Confirm
    {
        public static readonly ContainerStyle Backdrop = new()
        {
            AlignX = Align.Center,
            AlignY = Align.Center,
            Background = new Color(0, 0, 0, 0.4f),
        };

        public static readonly ContainerStyle Root = Popup.Root with
        {
            AlignX = Align.Center,
            Width = Size.Fit,
            Height = Size.Fit,
            Spacing = 10,
            Padding = EdgeInsets.Symmetric(14, 16)
        };

        public static readonly ContainerStyle Wide = Root with { Width = 480 };

        public static readonly TextStyle MessageLabel = Control.Text;
        public static readonly TextStyle Line = Text.Primary with { Overflow = TextOverflow.Wrap };

        public static readonly ContainerStyle ButtonContainer = new()
        {
            AlignX = Align.Center,
            Width = Size.Fit,
            Height = Control.Height,
            Spacing = 6
        };
    }

    // :documenteditor
    public static class DocumentEditor
    {
        public static readonly ContainerStyle Root = new()
        {
            Background = Palette.Control,
            AlignY = Align.Max,
            Height = Size.Fit
        };
    }

    // :inspector
    public static class Inspector
    {
        public const float FontSize = 11f;
        public const float LabelFontSize = 9f;
        public const float BorderRadius = Control.BorderRadius;
        public const float BodyPaddingV = 8f;
        public const float BodyPaddingH = 8f;
        public const float BodyGap = 4f;
        public const float HeaderGap = 4f;
        public const float LabelWidth = 60f;
        public const float SectionHeaderHeight = Control.Height;

        public static readonly ContainerStyle Root = Panel with
        {
            Padding = Control.Spacing
        };

        public static readonly ScrollBarStyle ScrollBar = new()
        {
            Width = 6f,
            MinThumbHeight = 20f,
            TrackColor = Color.Transparent,
            ThumbColor = Palette.Active,
            BorderRadius = 3f,
            Padding = 2f,
            Visibility = ScrollBarVisibility.Auto
        };

        public static readonly FlexSplitterStyle Splitter = new()
        {
            BarSize = 4,
            MinSize = 150,
            MinSize2 = 200,
            BarColor = Palette.Separator,
            BarHoverColor = Palette.Active,
            BarDragColor = Palette.Primary,
        };

        public static readonly ContainerStyle SectionHeader = new()
        {
            Height = SectionHeaderHeight,
            Background = Palette.Separator,
            Padding = EdgeInsets.LeftRight(5),
            Spacing = HeaderGap,
        };

        public static readonly ButtonStyle SectionButton = new()
        {
            Width = Control.Height - Control.Spacing,
            Height = Control.Height - Control.Spacing,
            Background = Color.Transparent,
            ContentColor = Palette.Content,
            IconSize = Control.IconSize,
            BorderRadius = Control.BorderRadius,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Checked) != 0) s.Background = Palette.Active;
                if ((f & WidgetFlags.Hovered) != 0) s.Background = Palette.Active;
                return s;
            },
        };

        public static readonly ImageStyle ChevronIcon = new()
        {
            Color = Palette.SecondaryText,
            Size = Control.IconSize,
            AlignX = Align.Center,
            AlignY = Align.Center
        };

        public static readonly ImageStyle SectionIcon = ChevronIcon;

        public static readonly ContainerStyle SectionHeaderActive = SectionHeader with
        {
            Background = Palette.Active
        };

        public static readonly ContainerStyle Section = new()
        {
            Height = Size.Fit,
        };

        public static readonly ContainerStyle Property = new()
        {
            Height = Control.Height,
        };

        public static readonly TextStyle PropertyName = new()
        {
            FontSize = LabelFontSize,
            Color = Palette.SecondaryText,
            AlignX = Align.Min,
            AlignY = Align.Center
        };

        public static readonly ContainerStyle ListItem = new()
        {
            Height = Control.Height,
            Padding = EdgeInsets.LeftRight(BodyGap),
            Spacing = HeaderGap,
            BorderRadius = BorderRadius,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Hovered) != 0)
                    s.Background = Palette.Active;
                return s;
            },
        };

        public static readonly ContainerStyle Content = new()
        {
            Spacing = Control.Spacing,
            Padding = EdgeInsets.Symmetric(3, Control.Spacing)
        };

        public static readonly ContainerStyle Row = new()
        {
            Height = Size.Fit,
            MinHeight = Control.Height,
            Padding = EdgeInsets.LeftRight(3),
            Spacing = BodyGap
        };

        public static readonly TextInputStyle TextBox = EditorStyle.TextInput;
        public static readonly TextInputStyle TextArea = EditorStyle.TextArea;

        public static readonly ToggleStyle Toggle = new()
        {
            Size = 16,
            CheckSize = Control.IconSize,
            BorderRadius = Control.BorderRadius,
            BorderWidth = 0,
            Background = Palette.Control,
            BorderColor = Color.Transparent,
            CheckColor = Palette.Content,
            CheckSprite = EditorAssets.Sprites.IconCheck,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Hovered) != 0)
                    s.Background = Palette.Active;
                return s;
            },
        };

        public static readonly ContainerStyle FieldContainer = new()
        {
            Width = 60f,
            AlignY = Align.Center
        };

        public static readonly TextStyle Label = new()
        {
            FontSize = LabelFontSize,
            Color = Palette.SecondaryText,
            AlignX = Align.Min,
            AlignY = Align.Center
        };

        public static readonly ContainerStyle Separator = new()
        {
            Height = 1,
            Margin = EdgeInsets.Symmetric(Control.Spacing / 2, 0),
            Background = Palette.Separator
        };

        public static readonly ContainerStyle EmitterTab = new()
        {
            Height = Control.Height,
            Padding = EdgeInsets.LeftRight(7),
            BorderRadius = BorderRadius
        };

        public static readonly ContainerStyle EmitterTabFill = new()
        {
            Background = Palette.Control,
            BorderRadius = BorderRadius
        };

        public static readonly ContainerStyle EmitterTabSelected = EmitterTabFill with
        {
            Background = Palette.Active
        };

        public static readonly ContainerStyle EmitterTabHover = EmitterTabFill with
        {
            Background = Palette.Separator
        };

        public static readonly TextStyle EmitterTabText = new()
        {
            FontSize = FontSize,
            Color = Palette.Content,
            AlignX = Align.Center,
            AlignY = Align.Center
        };
    }

    // :slider
    public static class Slider
    {
        public const float TrackHeight = 4;
        public const float ThumbSize = 10;

        public static readonly SliderStyle Style = new()
        {
            Height = Control.Height,
            TrackHeight = TrackHeight,
            ThumbSize = ThumbSize,
            TrackColor = Palette.Control,
            FillColor = Palette.Primary,
            ThumbColor = Palette.Content,
            Step = 0.05f,
        };
    }

    // :floatingtoolbar
    public static class FloatingToolbar
    {
        public static readonly ContainerStyle Root = new()
        {
            Background = Palette.Popup,
            AlignX = Align.Center,
            AlignY = Align.Max,
            Width = Size.Fit,
            Height = Size.Fit,
            Padding = 2,
            BorderRadius = Control.BorderRadius,
            Margin = EdgeInsets.Bottom(8),
        };

        public static readonly ContainerStyle Row = new()
        {
            Height = Size.Fit,
            Spacing = 2,
        };

        public static readonly ButtonStyle ToolButton = new()
        {
            Width = Control.Height,
            Height = Control.Height,
            Background = Color.Transparent,
            ContentColor = Palette.SecondaryText,
            IconSize = 17,
            BorderRadius = Control.BorderRadius,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Checked) != 0) { s.Background = Palette.Active; s.ContentColor = Palette.Content; }
                if ((f & WidgetFlags.Hovered) != 0) { s.BorderWidth = 1; s.BorderColor = Palette.FocusRing; }
                return s;
            },
        };

        public static readonly ContainerStyle Divider = new()
        {
            Width = 1,
            Height = 16,
            Background = Palette.Separator,
            AlignY = Align.Center,
            Margin = EdgeInsets.LeftRight(2),
        };
    }

    // :viewtoolbar — the header strip along the top of a view (ViewToolbar; the 3D views' toolbar)
    public static class ViewToolbar
    {
        private const float GroupPadding = 1f;

        // The strip is as tall whatever it shows (buttons, a segmented group, a running operator's
        // text, a status note): its tallest part, a segmented group (a button and the group's
        // padding), and the strip's padding. A strip that fitted its content shrank when a
        // transform's text replaced the groups, and the view under it, laid out from the strip's
        // bottom, moved.
        public static readonly float StripHeight = Control.Height + GroupPadding * 2f + Toolbar.Root.Padding.Vertical;

        public static readonly ContainerStyle Root = Toolbar.Root with { Height = StripHeight };

        // A segmented group: its buttons side by side on one rounded strip, the chosen one lit.
        public static readonly ContainerStyle Group = new()
        {
            Width = Size.Fit,
            Height = Size.Fit,
            Background = Palette.Control,
            BorderRadius = Control.BorderRadius,
            Padding = GroupPadding,
            Spacing = GroupPadding,
        };

        public static readonly ButtonStyle Button = FloatingToolbar.ToolButton;

        // A button that does nothing in the view's state (Blender's greyed-out header button,
        // still pressable): its icon dimmed, lit or not.
        public static readonly ButtonStyle InactiveButton = FloatingToolbar.ToolButton with
        {
            ContentColor = Palette.Disabled,
            Resolve = (s, f) =>
            {
                if ((f & WidgetFlags.Checked) != 0) s.Background = Palette.Active.WithAlpha(Palette.Active.A * 0.5f);
                if ((f & WidgetFlags.Hovered) != 0) { s.BorderWidth = 1; s.BorderColor = Palette.FocusRing; }
                return s;
            },
        };

        public static readonly ButtonStyle TextButton = FloatingToolbar.ToolButton with
        {
            Width = Size.Fit, MinWidth = Control.Height, FontSize = Text.Size, Padding = EdgeInsets.LeftRight(6),
        };

        public static readonly ContainerStyle Divider = FloatingToolbar.Divider;

        // An empty space between two groups of the strip (ViewToolbar.Gap): with the strip's
        // spacing on either side, four times the space between its other parts.
        public const float GapWidth = Control.Spacing * 2f;

        public static readonly ContainerStyle Gap = new() { Width = GapWidth, Height = Control.Height };

        // Text in place of the strip's items (ViewToolbar.Text: a running operator's status, as
        // Blender's header shows a modal operator's text).
        public static readonly ContainerStyle Header = new()
        {
            Width = Size.Fit,
            Height = Control.Height,
            AlignY = Align.Center,
            Padding = EdgeInsets.LeftRight(6),
        };

        public static readonly TextStyle HeaderText = EditorStyle.Text.Primary;

        // A part of the strip that may fold into its overflow menu (ViewToolbar.Segment).
        public static readonly ContainerStyle Segment = new()
        {
            Width = Size.Fit,
            Height = Size.Fit,
            Spacing = Control.Spacing,
        };
    }

    // :spriteeditor
    public static class SpriteEditor
    {
        public const float LayerColumnWidth = 140f;

        public static readonly ContainerStyle Toolbar = new()
        {
            Height = Control.Height,
        };

        public static readonly ContainerStyle LayerToolbar = new()
        {
            Width = LayerColumnWidth,
            Height = Control.Height,
        };

        public static readonly ContainerStyle LayerRow = new()
        {
            Height = Dopesheet.FrameHeight,
            Background = Palette.Canvas,
        };

        public static readonly ContainerStyle LayerNameContainer = new()
        {
            Width = LayerColumnWidth,
            Padding = EdgeInsets.LeftRight(3),
        };

        public static readonly ContainerStyle LayerNameContainerActive = LayerNameContainer with
        {
            Background = Palette.Primary
        };

        public static readonly Color UndefinedColor = new(0f, 0f, 0f, 0.1f);
        public const float ButtonSize = 27f;
        public const float ButtonMarginY = 4f;
        public const float ColorPickerBorderWidth = 2.0f;
        public const float ColorSize = Control.Height;
        public const float ColorPickerWidth = ColorSize * 64 + ColorPickerBorderWidth * 2;
        public const float ColorPickerHeight = ColorSize + ColorPickerBorderWidth * 2;
        public const float ColorPickerSelectionBorderWidth = 2f;
        public static readonly Color BoneOriginColor = Color.White;

        public static readonly ContainerStyle ColorPicker = new()
        {
            Padding = EdgeInsets.All(3f),
            BorderRadius = Control.BorderRadius
        };

        public static readonly ContainerStyle PaletteColor = new()
        {
            Width = ColorSize,
            Height = ColorSize,
            Padding = EdgeInsets.All(1.0f),
        };

        public static readonly ContainerStyle PaletteSelectedColor = new()
        {
            BorderRadius = Control.BorderRadius,
            Background = Palette.Primary,
            Margin = EdgeInsets.All(-1.5f),
        };

        public static readonly ContainerStyle PaletteDisplayColor = new()
        {
            BorderRadius = Control.BorderRadius
        };

        public static readonly ContainerStyle OpacityButtonRoot = new()
        {
            Margin = EdgeInsets.Left(Control.Spacing),
            Width = ColorSize * 2,
            Height = ColorSize * 2,
            AlignY = Align.Max
        };

        public static readonly ContainerStyle OpacityButtonIconContainer = new()
        {
            Padding = EdgeInsets.All(4)
        };

        public static readonly PopupStyle OpacityPopup = new()
        {
            AnchorX = Align.Min,
            AnchorY = Align.Min,
            PopupAlignX = Align.Min,
            PopupAlignY = Align.Max,
            Spacing = 2,
            ClampToScreen = true
        };

        public static readonly PopupStyle PalettePopup = new()
        {
            AnchorX = Align.Max,
            AnchorY = Align.Min,
            PopupAlignX = Align.Max,
            PopupAlignY = Align.Max,
            Spacing = 2,
            ClampToScreen = true
        };

        public readonly static ContainerStyle OpacityPopupRoot = Popup.Root;

        public readonly static ContainerStyle ConstraintsPopupRoot = Popup.Root;

        public static readonly TextInputStyle OutlinerRename = new()
        {
            FontSize = Text.Size,
            Height = Control.Height - 4,
            Width = Size.Percent(1),
            BackgroundColor = Palette.Control,
            TextColor = Palette.Content,
            SelectionColor = Palette.TextSelection,
            BorderRadius = Control.BorderRadius,
            BorderWidth = 1,
            BorderColor = Palette.Primary,
            Padding = EdgeInsets.Symmetric(0, 2)
        };

        public static readonly ContainerStyle BrushSlider = new()
        {
            Background = Palette.Popup,
            Width = Control.Height + 4,
            Height = 160,
            Padding = EdgeInsets.Symmetric(8, 2),
            BorderRadius = Control.BorderRadius,
            Spacing = 8
        };

        public static readonly ContainerStyle EyeDropper = new()
        {
            Background = Palette.Popup,
            Width = Control.Height + 4,
            Height = Size.Fit,
            Padding = EdgeInsets.Symmetric(2, 2),
            BorderRadius = Control.BorderRadius,
        };
    }

    // :colorpicker
    public static class ColorPicker
    {
        private const float Width = 200;
        private const float Padding = 5;
        public const float SVSize = Width - 4;
        public const float SliderWidth = Width - Padding * 2;
        public const float SliderHeight = 13;
        public const float ChannelInputWidth = 32;
        public const float SliderTrackWidth = SliderWidth - ChannelInputWidth - Control.Spacing;
        public const int SwatchColumns = 8;
        public const float SwatchCellSize = SliderWidth / SwatchColumns;

        public readonly static ContainerStyle Root = Popup.Root with
        {
            Spacing = Control.Spacing * 2,
            Padding = Padding,
            Width = Width,
            MinWidth = Width,
            MaxWidth = Width,
            Height = Size.Fit
        };

        public readonly static ContainerStyle SaturationAndValue = new()
        {
            Size = SVSize,
            Margin = EdgeInsets.LeftRight(-(Padding - 2)),
            Clip = true
        };

        public readonly static ContainerStyle Slider = new()
        {
            Width = SliderTrackWidth,
            Height = SliderHeight,
            AlignY = Align.Center,
            Clip = true,
        };

        public readonly static ImageStyle SliderImage = ImageStyle.Fill with { BorderRadius = 7 };

        public readonly static TextInputStyle HexInput = EditorStyle.TextInput with
        {
            Height = 20,
            FontSize = 10,
            Padding = EdgeInsets.Symmetric(2, 4),
            BorderRadius = 2,
        };

        public readonly static TextInputStyle RgbInput = HexInput with
        {
            Width = 36,
        };

        public readonly static ContainerStyle SliderRow = new()
        {
            Height = 20,
            Spacing = Control.Spacing,
        };

        public readonly static TextInputStyle ChannelInput = HexInput with
        {
            Width = ChannelInputWidth,
        };
    }

    // :dopesheet
    public static class Dopesheet
    {
        public const float FrameWidth = 12.0f;
        public const float FrameHeight = Control.Height;
        public const float FrameSpacerWidth = 1.0f;

        public static readonly ContainerStyle FrameDot = new()
        {
            Width = 6f,
            Height = 6f,
            AlignX = Align.Center,
            AlignY = Align.Max,
            Margin = EdgeInsets.Bottom(4f),
            Background = Palette.Separator,
            BorderRadius = 4
        };

        public static readonly ContainerStyle SelectedFrameDot = FrameDot with { Background = Color.Black };

        public static readonly ContainerStyle HeaderContainer = new()
        {
            Height = Control.Height
        };

        public static readonly ContainerStyle TimeBlock = new()
        {
            Width = FrameWidth * 4 + (FrameSpacerWidth * 3),
            Padding = EdgeInsets.BottomLeft(0, 2)
        };

        public static readonly TextStyle TimeText = Text.Secondary with
        {
            FontSize = 9.0f,
            AlignY = Align.Max
        };

        public static readonly ContainerStyle FrameContainer = new()
        {
            Height = FrameHeight,
            Background = Palette.Canvas
        };

        public static readonly ContainerStyle Frame = new()
        {
            Width = FrameWidth,
            Background = Color.FromRgb(0x909090)
        };

        public static readonly ContainerStyle SelectedFrame = Frame with
        {
            Background = Palette.Primary
        };

        public static readonly ContainerStyle FrameSeparator = new()
        {
            Width = 1,
            Background = Palette.Separator
        };

        public static readonly ContainerStyle HoldSeparator = new()
        {
            Width = 1,
            Background = Frame.Background
        };

        public static readonly ContainerStyle SelectedHoldSeparator = HoldSeparator with
        {
            Background = SelectedFrame.Background
        };

        public static readonly ContainerStyle EmptyFrame = Frame with
        {
            Background = Color.Transparent
        };

        public static readonly ContainerStyle FourthEmptyFrame = EmptyFrame with
        {
            Background = Color.FromRgb(0x3a3a3a)
        };

        public static readonly ContainerStyle LayerSeparator = new()
        {
            Height = FrameSpacerWidth,
            Background = Palette.Separator
        };

        // Floating dopesheet styles
        public static readonly ContainerStyle FloatingDopesheet = new()
        {
            Background = Palette.Popup,
            Padding = 1,
        };

        public static readonly ContainerStyle FloatingHeaderContainer = new()
        {
            Height = 20,
            Background = Palette.Control,
        };

        public static readonly ContainerStyle FloatingLayerRow = new()
        {
            Height = 20,
            Background = Palette.Popup,
            Spacing = 1,
        };

        public static readonly ContainerStyle FloatingFrame = new()
        {
            Width = FrameWidth,
            Background = Palette.Canvas,
        };

        public static readonly ContainerStyle FloatingSelectedFrame = FloatingFrame with
        {
            Background = Palette.Primary,
        };

        public static readonly ContainerStyle FloatingFrameDot = new()
        {
            Width = 4,
            Height = 4,
            AlignX = Align.Center,
            AlignY = Align.Center,
            Background = Palette.Disabled,
            BorderRadius = 2,
        };

        public static readonly ContainerStyle FloatingSelectedFrameDot = FloatingFrameDot with
        {
            Background = Palette.Content,
        };

        public static readonly ContainerStyle FloatingTimeTick = new()
        {
            Width = 1,
            Background = Palette.Popup,
        };

        public static readonly ContainerStyle FloatingHoldSeparator = new()
        {
            Width = 1,
            Background = Palette.Canvas,
        };

        public static readonly ContainerStyle FloatingSelectedHoldSeparator = FloatingHoldSeparator with
        {
            Background = Palette.Primary,
        };

        public static readonly ContainerStyle FloatingEmptyFrame = new()
        {
            Width = FrameWidth,
        };
    }

    // :tool
    public static class Tool
    {
        public static readonly Color LineColor = Color.FromRgba(0xf5f04e, 0.7f);
        public static readonly Color PointColor = Color.FromRgb(0x63ffff);
        public const float PointSize = SpritePath.AnchorSize * 1.5f;
    }

    // :renametool
    public static class RenameTool
    {
        public static readonly ContainerStyle Root = new()
        {
            AlignX = Align.Min,
            AlignY = Align.Min,
            Width = 200.0f,
            Height = Control.Height + Control.ContentPadding * 2
        };

        public readonly static ContainerStyle Content = new()
        {
            Width = Size.Fit,
            Height = Size.Fit,
            AlignX = Align.Center,
            AlignY = Align.Center,
            Background = Palette.Popup,
            Padding = EdgeInsets.Symmetric(Control.ContentPadding, Control.ContentPadding * 2),
            BorderRadius = Control.BorderRadius,
        };

        public static readonly TextInputStyle Text = new()
        {
            Width = Size.Fit,
            FontSize = 11.0f,
            TextColor = Control.Text.Color,
            SelectionColor = Palette.TextSelection
        };
    }

    public static void Init()
    {
        Style.DropDown = DropDown;
        Style.PopupMenu = ContextMenu.Style;
        Style.TextInput = EditorStyle.TextInput;
    }

    public static void Shutdown()
    {
    }
}
