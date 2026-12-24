//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

public static partial class ElementTree
{
    public struct SceneRenderInfo
    {
        public nuint Handle;
        public int Width;
        public int Height;
        public Rect ScreenRect;
        public TextureFormat Format;
    }

    private static int _drawSortGroup;

    // The scissor the element being drawn is under (null: none). A clip or scroll inside
    // another is cut to its parent's, and its parent's comes back after it, so the rows after
    // a nested clip (a clipped label in a scrolled list) stay inside the list.
    private static RectInt? _drawScissor;

    private static RectInt? PushElementScissor(ref Element e)
    {
        ref var ltw = ref e.Transform;
        var topLeft = Vector2.Transform(e.Rect.Position, ltw);
        var bottomRight = Vector2.Transform(e.Rect.Position + e.Rect.Size, ltw);
        var screenTopLeft = UI.Camera!.WorldToScreen(topLeft);
        var screenBottomRight = UI.Camera!.WorldToScreen(bottomRight);
        var screenHeight = Graphics.RenderSize.Y;
        var x0 = (int)screenTopLeft.X;
        var y0 = (int)(screenHeight - screenBottomRight.Y);
        var x1 = x0 + (int)(screenBottomRight.X - screenTopLeft.X);
        var y1 = y0 + (int)(screenBottomRight.Y - screenTopLeft.Y);
        var previous = _drawScissor;
        if (previous is { } outer)
        {
            x0 = Math.Max(x0, outer.X);
            y0 = Math.Max(y0, outer.Y);
            x1 = Math.Min(x1, outer.X + outer.Width);
            y1 = Math.Min(y1, outer.Y + outer.Height);
        }
        var scissor = new RectInt(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        _drawScissor = scissor;
        Graphics.SetScissor(scissor);
        return previous;
    }

    private static void PopElementScissor(RectInt? previous)
    {
        _drawScissor = previous;
        if (previous is { } outer) Graphics.SetScissor(outer);
        else Graphics.ClearScissor();
    }

    private static int _gpuSection = -1;

    internal static void Draw()
    {
        if (_elements.Length < 2) return;

        _drawOpacity = 1.0f;
        _drawSortGroup = 0;
        _drawScissor = null;
        using var _ = Graphics.PushState();
        Graphics.SetBlendMode(BlendMode.Alpha);
        Graphics.SetShader(_shader);
        Graphics.SetLayer(UI.Config.UILayer);
        Graphics.SetSortGroup(0);
        Graphics.SetTransform(Matrix3x2.Identity);
        Graphics.SetMesh(_mesh);
        // The GPU's time from the UI's first draw on (FrameProfiler).
        if (_gpuSection < 0) _gpuSection = FrameProfiler.RegisterSection("ui");
        Graphics.GpuMark(_gpuSection);

        DrawElement(0);

        // Draw popups last, above everything, with no scissor
        for (int i = 0; i < _popupCount; i++)
        {
            _drawSortGroup++;
            Graphics.SetSortGroup(_drawSortGroup);
            DrawElement(_popups[i]);
        }

        DrawPadFocusRing();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Color ApplyOpacity(Color c) => c.WithAlpha(c.A * _drawOpacity);

    private static void DrawElement(int offset)
    {
        ref var e = ref GetElement(offset);
        ref var t = ref e.Transform;
        var previousOpacity = _drawOpacity;
        var setScissor = false;
        RectInt? previousScissor = null;

        switch (e.Type)
        {
            case ElementType.Fill:
            {
                ref var d = ref e.Data.Fill;
                if (d.HasGradient)
                {
                    ComputeGradientColors(d.Color, d.GradientColor, d.GradientAngle, out var c0, out var c1, out var c2, out var c3);
                    DrawGradientRect(e.Rect, t, ApplyOpacity(c0), ApplyOpacity(c1), ApplyOpacity(c2), ApplyOpacity(c3),
                        d.Radius, d.BorderWidth, ApplyOpacity(d.BorderColor), order: d.Order);
                }
                else if (!d.Color.IsTransparent || d.BorderWidth > 0)
                {
                    DrawTexturedRect(e.Rect, t, null, new Rect(0,0,1,1), ApplyOpacity(d.Color), d.Radius, d.BorderWidth, ApplyOpacity(d.BorderColor), order: d.Order);
                }

                if (d.HasImage)
                    DrawFillImage(ref e);

                break;
            }

            case ElementType.Shape:
                DrawShape(ref e);
                break;

            case ElementType.Text:
                DrawLabel(ref e);
                break;

            case ElementType.Image:
                DrawImage(ref e);
                break;

            case ElementType.Scene:
                DrawScene(ref e);
                break;

            case ElementType.EditableText:
                DrawEditableText(ref e);
                break;

            case ElementType.Clip:
            case ElementType.Scroll:
                previousScissor = PushElementScissor(ref e);
                setScissor = true;
                break;

            case ElementType.Opacity:
                _drawOpacity *= e.Data.Opacity;
                break;
        }

        // Recurse children (skip popups — drawn deferred after main tree walk)
        var childOffset = (int)e.FirstChild;
        for (int i = 0; i < e.ChildCount; i++)
        {
            ref var child = ref GetElement(childOffset);
            if (child.Type != ElementType.Popup)
                DrawElement(childOffset);
            childOffset = child.NextSibling;
        }

        if (setScissor)
            PopElementScissor(previousScissor);

        _drawOpacity = previousOpacity;
    }

    private static void DrawTexturedRect(
        in Rect rect,
        in Matrix3x2 transform,
        ITexture? texture,
        Rect uv,
        Color color,
        BorderRadius borderRadius = default,
        float borderWidth = 0,
        Color borderColor = default,
        ushort order = 0)
    {
        DrawTexturedRect(rect, transform, texture, color, uv, borderRadius, borderWidth, borderColor, order);
    }

    private static void DrawTexturedRect(
        in Rect rect,
        in Matrix3x2 transform,
        ITexture? texture,
        Color color,
        in Rect uvRect,
        BorderRadius borderRadius = default,
        float borderWidth = 0,
        Color borderColor = default,
        ushort order = 0)
    {
        var vertexOffset = _vertices.Length;
        var indexOffset = _indices.Length;

        if (!_vertices.CheckCapacity(4) || !_indices.CheckCapacity(6))
            return;

        var w = rect.Width;
        var h = rect.Height;

        var maxR = MathF.Min(w, h) / 2;
        var radii = new Vector4(
            MathF.Min(borderRadius.TopLeft, maxR),
            MathF.Min(borderRadius.TopRight, maxR),
            MathF.Min(borderRadius.BottomLeft, maxR),
            MathF.Min(borderRadius.BottomRight, maxR));
        var rectSize = new Vector2(w / uvRect.Width, h / uvRect.Height);

        var p0 = Vector2.Transform(new Vector2(rect.X, rect.Y), transform);
        var p1 = Vector2.Transform(new Vector2(rect.X + w, rect.Y), transform);
        var p2 = Vector2.Transform(new Vector2(rect.X + w, rect.Y + h), transform);
        var p3 = Vector2.Transform(new Vector2(rect.X, rect.Y + h), transform);

        var uv0 = new Vector2(uvRect.X, uvRect.Y);
        var uv1 = new Vector2(uvRect.X + uvRect.Width, uvRect.Y);
        var uv2 = new Vector2(uvRect.X + uvRect.Width, uvRect.Y + uvRect.Height);
        var uv3 = new Vector2(uvRect.X, uvRect.Y + uvRect.Height);

        var overlayColor = Graphics.OverlayColor;

        _vertices.Add(new UIVertex
        {
            Position = p0, UV = uv0, Normal = rectSize,
            Color = color, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii,
            OverlayColor = overlayColor
        });
        _vertices.Add(new UIVertex
        {
            Position = p1, UV = uv1, Normal = rectSize,
            Color = color, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii,
            OverlayColor = overlayColor
        });
        _vertices.Add(new UIVertex
        {
            Position = p2, UV = uv2, Normal = rectSize,
            Color = color, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii,
            OverlayColor = overlayColor
        });
        _vertices.Add(new UIVertex
        {
            Position = p3, UV = uv3, Normal = rectSize,
            Color = color, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii,
            OverlayColor = overlayColor
        });

        _indices.Add((ushort)vertexOffset);
        _indices.Add((ushort)(vertexOffset + 1));
        _indices.Add((ushort)(vertexOffset + 2));
        _indices.Add((ushort)(vertexOffset + 2));
        _indices.Add((ushort)(vertexOffset + 3));
        _indices.Add((ushort)vertexOffset);

        using var _ = Graphics.PushState();
        Graphics.SetTextureFilter(texture?.Filter ?? TextureFilter.Linear);
        Graphics.SetTexture(texture ?? Graphics.WhiteTexture);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(6, indexOffset, order: order);
    }

    private static void ComputeGradientColors(Color start, Color end, float angleDeg,
        out Color c0, out Color c1, out Color c2, out Color c3)
    {
        var rad = angleDeg * MathF.PI / 180f;
        var dx = MathF.Cos(rad);
        var dy = MathF.Sin(rad);

        // Project each corner UV onto the gradient direction, normalized to 0-1
        // Corners: TL(0,0) TR(1,0) BR(1,1) BL(0,1)
        static float Project(float uvX, float uvY, float dx, float dy)
        {
            var t = (uvX - 0.5f) * dx + (uvY - 0.5f) * dy + 0.5f;
            return Math.Clamp(t, 0f, 1f);
        }

        c0 = Color.Mix(start, end, Project(0, 0, dx, dy)); // TL
        c1 = Color.Mix(start, end, Project(1, 0, dx, dy)); // TR
        c2 = Color.Mix(start, end, Project(1, 1, dx, dy)); // BR
        c3 = Color.Mix(start, end, Project(0, 1, dx, dy)); // BL
    }

    private static void DrawGradientRect(
        in Rect rect,
        in Matrix3x2 transform,
        Color c0, Color c1, Color c2, Color c3,
        BorderRadius borderRadius = default,
        float borderWidth = 0,
        Color borderColor = default,
        ushort order = 0)
    {
        var vertexOffset = _vertices.Length;
        var indexOffset = _indices.Length;

        if (!_vertices.CheckCapacity(4) || !_indices.CheckCapacity(6))
            return;

        var w = rect.Width;
        var h = rect.Height;

        var maxR = MathF.Min(w, h) / 2;
        var radii = new Vector4(
            MathF.Min(borderRadius.TopLeft, maxR),
            MathF.Min(borderRadius.TopRight, maxR),
            MathF.Min(borderRadius.BottomLeft, maxR),
            MathF.Min(borderRadius.BottomRight, maxR));
        var rectSize = new Vector2(w, h);

        var p0 = Vector2.Transform(new Vector2(rect.X, rect.Y), transform);
        var p1 = Vector2.Transform(new Vector2(rect.X + w, rect.Y), transform);
        var p2 = Vector2.Transform(new Vector2(rect.X + w, rect.Y + h), transform);
        var p3 = Vector2.Transform(new Vector2(rect.X, rect.Y + h), transform);

        _vertices.Add(new UIVertex
        {
            Position = p0, UV = new Vector2(0, 0), Normal = rectSize,
            Color = c0, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii
        });
        _vertices.Add(new UIVertex
        {
            Position = p1, UV = new Vector2(1, 0), Normal = rectSize,
            Color = c1, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii
        });
        _vertices.Add(new UIVertex
        {
            Position = p2, UV = new Vector2(1, 1), Normal = rectSize,
            Color = c2, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii
        });
        _vertices.Add(new UIVertex
        {
            Position = p3, UV = new Vector2(0, 1), Normal = rectSize,
            Color = c3, BorderRatio = borderWidth, BorderColor = borderColor, CornerRadii = radii
        });

        _indices.Add((ushort)vertexOffset);
        _indices.Add((ushort)(vertexOffset + 1));
        _indices.Add((ushort)(vertexOffset + 2));
        _indices.Add((ushort)(vertexOffset + 2));
        _indices.Add((ushort)(vertexOffset + 3));
        _indices.Add((ushort)vertexOffset);

        using var _ = Graphics.PushState();
        Graphics.SetTextureFilter(TextureFilter.Linear);
        Graphics.SetTexture(Graphics.WhiteTexture);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(6, indexOffset, order: order);
    }

    private static void DrawFillImage(ref Element e)
    {
        ref var d = ref e.Data.Fill;
        ref var t = ref e.Transform;
        if (d.ImageAsset >= _assetCount) return;
        var asset = _assets[d.ImageAsset];
        if (asset == null) return;

        if (asset is Sprite slicedCheck && slicedCheck.IsSliced)
        {
            using var _ = Graphics.PushState();
            Graphics.SetShader(_spriteShader);
            Graphics.SetColor(ApplyOpacity(d.ImageColor));
            Graphics.SetTextureFilter(TextureFilter.Linear);
            Graphics.SetTransform(t);
            Graphics.DrawSliced(slicedCheck, e.Rect, order: d.Order);
            return;
        }

        if (d.ImageStretch == ImageStretch.UniformToFill)
        {
            var srcSize = asset is Sprite s
                ? new Vector2(s.Bounds.Width, s.Bounds.Height)
                : new Vector2(((Texture)asset).Width, ((Texture)asset).Height);
            var dstSize = e.Rect.Size;
            var scale = GetImageScale(ImageStretch.UniformToFill, srcSize, dstSize);
            var scaledSize = scale * srcSize;
            var uvSize = dstSize / scaledSize;
            var uvOffset = (Vector2.One - uvSize) * 0.5f;
            var uvRect = new Rect(uvOffset.X, uvOffset.Y, uvSize.X, uvSize.Y);

            if (asset is Sprite sprite)
            {
                using var _ = Graphics.PushState();
                Graphics.SetShader(_spriteShader);
                Graphics.SetColor(ApplyOpacity(d.ImageColor));
                Graphics.SetTextureFilter(TextureFilter.Linear);

                var clipTopLeft = Vector2.Transform(e.Rect.Position, t);
                var clipBottomRight = Vector2.Transform(e.Rect.Position + dstSize, t);
                var screenTL = UI.Camera!.WorldToScreen(clipTopLeft);
                var screenBR = UI.Camera!.WorldToScreen(clipBottomRight);
                Graphics.SetScissor(
                    (int)screenTL.X, (int)screenTL.Y,
                    (int)MathF.Ceiling(screenBR.X - screenTL.X),
                    (int)MathF.Ceiling(screenBR.Y - screenTL.Y));

                var offset = e.Rect.Position + (dstSize - scaledSize) * 0.5f;
                offset -= new Vector2(sprite.Bounds.X, sprite.Bounds.Y) * scale;
                var transform = Matrix3x2.CreateScale(scale * sprite.PixelsPerUnit) * Matrix3x2.CreateTranslation(offset) * t;
                Graphics.SetTransform(transform);
                Graphics.DrawFlat(sprite, order: d.Order, bone: -1);

                Graphics.ClearScissor();
            }
            else if (asset is ITexture texture)
            {
                DrawTexturedRect(e.Rect, t, texture, ApplyOpacity(d.ImageColor), uvRect, order: d.Order);
            }
        }
        else if (asset is Sprite sprite)
        {
            using var _ = Graphics.PushState();
            Graphics.SetShader(_spriteShader);
            Graphics.SetColor(ApplyOpacity(d.ImageColor));
            Graphics.SetTextureFilter(TextureFilter.Linear);

            var scale = new Vector2(e.Rect.Width / sprite.Bounds.Width, e.Rect.Height / sprite.Bounds.Height);
            var offset = e.Rect.Position - new Vector2(sprite.Bounds.X, sprite.Bounds.Y) * scale;
            var transform = Matrix3x2.CreateScale(scale * sprite.PixelsPerUnit) * Matrix3x2.CreateTranslation(offset) * t;
            Graphics.SetTransform(transform);
            Graphics.DrawFlat(sprite, order: d.Order, bone: -1);
        }
        else if (asset is ITexture texture)
        {
            DrawTexturedRect(e.Rect, t, texture, new Rect(0,0,1,1), ApplyOpacity(d.ImageColor), order: d.Order);
        }
    }

    internal static void Flush()
    {
        if (_indices.Length == 0) return;
        Graphics.Driver.BindMesh(_mesh.Handle);
        Graphics.Driver.UpdateMesh(_mesh.Handle, _vertices.AsByteSpan(), _indices.AsSpan());
        _vertices.Clear();
        _indices.Clear();
    }

    private static void DrawLabel(ref Element e)
    {
        ref var d = ref e.Data.Text;
        ref var t = ref e.Transform;
        var font = (Font)_assets[d.Font]!;
        var text = d.Text.AsReadOnlySpan();
        var fontSize = d.FontSize;

        var hasOutline = d.OutlineWidth > 0;
        if (hasOutline)
            TextRender.SetOutline(d.OutlineColor, d.OutlineWidth, d.OutlineSoftness);

        switch (d.Overflow)
        {
            case TextOverflow.Wrap:
            {
                var wrappedHeight = TextRender.MeasureWrapped(text, font, fontSize, e.Rect.Width).Y;
                var effectiveHeight = wrappedHeight + font.InternalLeading * fontSize;
                var offsetY = (e.Rect.Height - effectiveHeight) * d.Align.Y.ToFactor();
                var displayScale = Application.Platform.DisplayScale;
                offsetY = MathF.Round(offsetY * displayScale) / displayScale;
                var transform = Matrix3x2.CreateTranslation(e.Rect.Position + new Vector2(0, offsetY)) * t;

                using (Graphics.PushState())
                {
                    Graphics.SetColor(ApplyOpacity(d.Color));
                    Graphics.SetTransform(transform);
                    TextRender.DrawWrapped(text, font, fontSize, e.Rect.Width,
                        e.Rect.Width, d.Align.X.ToFactor(), e.Rect.Height);
                }
                break;
            }

            case TextOverflow.Scale:
            {
                var textWidth = TextRender.Measure(text, font, fontSize).X;
                var scaledFontSize = fontSize;
                if (textWidth > e.Rect.Width && e.Rect.Width > 0)
                    scaledFontSize = fontSize * (e.Rect.Width / textWidth);

                var textOffset = GetTextOffset(text, font, scaledFontSize, e.Rect.Size, d.Align.X, d.Align.Y);
                var transform = Matrix3x2.CreateTranslation(e.Rect.Position + textOffset) * t;

                using (Graphics.PushState())
                {
                    Graphics.SetColor(ApplyOpacity(d.Color));
                    Graphics.SetTransform(transform);
                    TextRender.Draw(text, font, scaledFontSize);
                }
                break;
            }

            case TextOverflow.Ellipsis:
            {
                // Shortened, it fills the box: aligned by its full width it would slide out.
                var alignX = TextRender.Measure(text, font, fontSize).X > e.Rect.Width ? Align.Min : d.Align.X;
                var textOffset = GetTextOffset(text, font, fontSize, e.Rect.Size, alignX, d.Align.Y);
                var transform = Matrix3x2.CreateTranslation(e.Rect.Position + textOffset) * t;

                using (Graphics.PushState())
                {
                    Graphics.SetColor(ApplyOpacity(d.Color));
                    Graphics.SetTransform(transform);
                    TextRender.DrawEllipsized(text, font, fontSize, e.Rect.Width);
                }
                break;
            }

            default:
            {
                var textOffset = GetTextOffset(text, font, fontSize, e.Rect.Size, d.Align.X, d.Align.Y);
                var transform = Matrix3x2.CreateTranslation(e.Rect.Position + textOffset) * t;

                using (Graphics.PushState())
                {
                    Graphics.SetColor(ApplyOpacity(d.Color));
                    Graphics.SetTransform(transform);
                    TextRender.Draw(text, font, fontSize);
                }
                break;
            }
        }

        if (hasOutline)
            TextRender.ClearOutline();
    }

    private static Vector2 GetTextOffset(ReadOnlySpan<char> text, Font font, float fontSize, in Vector2 containerSize, Align alignX, Align alignY)
    {
        var textWidth = TextRender.Measure(text, font, fontSize).X;
        var textHeight = (font.LineHeight + font.InternalLeading) * fontSize;
        var offset = new Vector2(
            (containerSize.X - textWidth) * alignX.ToFactor(),
            (containerSize.Y - textHeight) * alignY.ToFactor()
        );

        var displayScale = Application.Platform.DisplayScale;
        offset.X = MathF.Round(offset.X * displayScale) / displayScale;
        offset.Y = MathF.Round(offset.Y * displayScale) / displayScale;
        return offset;
    }

    private static Vector2 GetImageScale(ImageStretch stretch, Vector2 srcSize, Vector2 dstSize)
    {
        var scale = dstSize / srcSize;
        return stretch switch
        {
            ImageStretch.None => Vector2.One,
            ImageStretch.Uniform => new Vector2(MathF.Min(scale.X, scale.Y)),
            ImageStretch.UniformToFill => new Vector2(MathF.Max(scale.X, scale.Y)),
            _ => scale
        };
    }

    private static void DrawImage(ref Element e)
    {
        ref var d = ref e.Data.Image;
        ref var t = ref e.Transform;
        var asset = _assets[d.Asset];
        if (asset == null) return;

        using var _oc = Graphics.PushState();
        Graphics.SetOverlayColor(d.OverlayColor);

        var srcSize = new Vector2(d.Width, d.Height);
        var dstSize = new Vector2(
            d.Size.Width.IsFixed ? d.Size.Width.Value : (d.Size.Width.IsPercent ? e.Rect.Width * d.Size.Width.Value : e.Rect.Width),
            d.Size.Height.IsFixed ? d.Size.Height.Value : (d.Size.Height.IsPercent ? e.Rect.Height * d.Size.Height.Value : e.Rect.Height));
        var scale = GetImageScale(d.Stretch, srcSize, dstSize);
        var scaledSize = scale * srcSize;
        var alignFactor = new Vector2(d.Align.X.ToFactor(), d.Align.Y.ToFactor());
        var offset = e.Rect.Position + (e.Rect.Size - scaledSize) * alignFactor;

        if (asset is Sprite slicedCheck && slicedCheck.IsSliced)
        {
            using var _ = Graphics.PushState();
            Graphics.SetShader(_spriteShader);
            Graphics.SetColor(ApplyOpacity(d.Color));
            Graphics.SetTextureFilter(TextureFilter.Linear);
            Graphics.SetTransform(t);
            Graphics.DrawSliced(slicedCheck, new Rect(offset.X, offset.Y, dstSize.X, dstSize.Y));
            return;
        }

        if (d.Stretch == ImageStretch.UniformToFill)
        {
            // Compute UV sub-rect to crop the overflow instead of clipping
            var uvSize = dstSize / scaledSize;
            var uvOffset = (Vector2.One - uvSize) * alignFactor;
            var uvRect = new Rect(uvOffset.X, uvOffset.Y, uvSize.X, uvSize.Y);

            if (asset is Sprite sprite)
            {
                using var _ = Graphics.PushState();
                Graphics.SetShader(_spriteShader);
                Graphics.SetColor(ApplyOpacity(d.Color));
                Graphics.SetTextureFilter(TextureFilter.Linear);

                // For sprites, use scissor clipping since sprite meshes have baked UVs
                var clipTopLeft = Vector2.Transform(e.Rect.Position, t);
                var clipBottomRight = Vector2.Transform(e.Rect.Position + dstSize, t);
                var screenTL = UI.Camera!.WorldToScreen(clipTopLeft);
                var screenBR = UI.Camera!.WorldToScreen(clipBottomRight);
                Graphics.SetScissor(
                    (int)screenTL.X, (int)screenTL.Y,
                    (int)MathF.Ceiling(screenBR.X - screenTL.X),
                    (int)MathF.Ceiling(screenBR.Y - screenTL.Y));

                offset -= new Vector2(sprite.Bounds.X, sprite.Bounds.Y) * scale;
                var transform = Matrix3x2.CreateScale(scale * sprite.PixelsPerUnit) * Matrix3x2.CreateTranslation(offset) * t;
                Graphics.SetTransform(transform);
                Graphics.DrawFlat(sprite, bone: -1);

                Graphics.ClearScissor();
            }
            else if (asset is ITexture texture)
            {
                uvRect = new Rect(
                    d.UV.X + uvRect.X * d.UV.Width,
                    d.UV.Y + uvRect.Y * d.UV.Height,
                    uvRect.Width * d.UV.Width,
                    uvRect.Height * d.UV.Height);

                DrawTexturedRect(
                    new Rect(e.Rect.X, e.Rect.Y, dstSize.X, dstSize.Y),
                    t,
                    texture,
                    ApplyOpacity(d.Color),
                    uvRect);
            }
        }
        else
        {
            if (asset is Sprite sprite)
            {
                using var _ = Graphics.PushState();
                Graphics.SetShader(_spriteShader);
                Graphics.SetColor(ApplyOpacity(d.Color));
                Graphics.SetTextureFilter(TextureFilter.Linear);

                offset -= new Vector2(sprite.Bounds.X, sprite.Bounds.Y) * scale;
                var transform = Matrix3x2.CreateScale(scale * sprite.PixelsPerUnit) * Matrix3x2.CreateTranslation(offset) * t;
                Graphics.SetTransform(transform);
                Graphics.DrawFlat(sprite, bone: -1);
            }
            else if (asset is ITexture texture)
            {
                DrawTexturedRect(
                    new Rect(offset.X, offset.Y, scaledSize.X, scaledSize.Y),
                    t,
                    texture,
                    d.UV,
                    ApplyOpacity(d.Color));
            }
        }
    }

    private const float SceneSizeEpsilon = 0.01f;

    private static void DrawScene(ref Element e)
    {
        ref var d = ref e.Data.Scene;
        var camera = (Camera)_assets[d.Camera]!;
        var draw = (Action)_assets[d.DrawCallback]!;

        ref var t = ref e.Transform;
        var topLeft = Vector2.Transform(e.Rect.Position, t);
        var bottomRight = Vector2.Transform(e.Rect.Position + e.Rect.Size, t);
        var screenTopLeft = UI.Camera!.WorldToScreen(topLeft);
        var screenBottomRight = UI.Camera!.WorldToScreen(bottomRight);
        // A size within a hundredth of a pixel of a whole number is that number: moved by a
        // fractional offset (a panel sliding in), the same rect comes out a hair over or under,
        // and a target a pixel bigger every other frame is a new render texture each time.
        var rtW = (int)MathF.Ceiling(screenBottomRight.X - screenTopLeft.X - SceneSizeEpsilon);
        var rtH = (int)MathF.Ceiling(screenBottomRight.Y - screenTopLeft.Y - SceneSizeEpsilon);

        if (rtW <= 0 || rtH <= 0)
        {
            var winSize = Graphics.RenderSize;
            rtW = winSize.X;
            rtH = winSize.Y;
            if (rtW <= 0 || rtH <= 0)
                return;
        }

        if (d.PixelPerfect)
        {
            var ppu = Graphics.PixelsPerUnit;
            var screenAspect = (float)rtW / rtH;
            var cameraWidth = camera.ConfiguredWidth;
            if (cameraWidth > 0)
            {
                rtW = (int)MathF.Ceiling(cameraWidth * ppu);
                rtH = (int)MathF.Round(rtW / screenAspect);
            }
        }

        var rt = d.HasFormat
            ? RenderTexturePool.Acquire(rtW, rtH, d.SampleCount, d.Format, d.Depth)
            : RenderTexturePool.Acquire(rtW, rtH, d.SampleCount, d.Depth);

        PostProcess.SetSceneRT(rt);

        Graphics.BeginPass(rt, d.ClearColor);
        Graphics.SetCamera(camera);
        Graphics.SetTransform(Matrix3x2.Identity);
        Graphics.SetViewport(0, 0, rt.Width, rt.Height);
        UI.SceneViewport = new RectInt(0, 0, rt.Width, rt.Height);

        RenderTexture? blitRT;
        try
        {
            draw();

            // PostProcess.Shader() calls during draw() end/begin RT passes internally.
            // If post-processing happened, take the final result; otherwise end normally.
            if (PostProcess.IsActive)
            {
                Graphics.EndPass();
                blitRT = PostProcess.TakeResult();
            }
            else
            {
                Graphics.EndPass();
                blitRT = rt;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Exception in DrawScene draw callback: {ex}");
            if (Graphics.IsRenderTexturePassActive)
                Graphics.EndPass();
            PostProcess.ForceReset();
            blitRT = null;
        }
        finally
        {
            UI.SceneViewport = null;
        }

        if (null == blitRT) return;

        Graphics.SetCamera(UI.Camera);

        using (Graphics.PushState())
        {
            Graphics.SetShader(_textureShader);
            var shown = ApplyOpacity(Color.White);
            if (d.Premultiplied)
            {
                shown = new Color(shown.A, shown.A, shown.A, shown.A);
                Graphics.SetBlendMode(BlendMode.Premultiplied);
            }
            Graphics.SetColor(shown);
            Graphics.SetTextureFilter(d.PixelPerfect ? TextureFilter.Point : TextureFilter.Linear);
            Graphics.Draw(blitRT, topLeft, bottomRight);
        }
    }
    
    internal static Vector2 ScreenSize;
    internal static Vector2 MouseWorldPosition;

#if DEBUG
    internal static string DebugDumpTree()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"ElementTree: {_elements.Length} elements, Frame={_frame}, Screen={ScreenSize.X:0}x{ScreenSize.Y:0}");
        sb.AppendLine("───────────────────────────────");

        if (_elements.Length == 0)
        {
            sb.AppendLine("(empty)");
            return sb.ToString();
        }

        DebugDumpElement(sb, 0, 0);
        return sb.ToString();
    }

    private static void DebugDumpElement(System.Text.StringBuilder sb, int index, int depth)
    {
        if (index < 0 || index >= _elements.Length) return;
        if (depth > 100) { sb.AppendLine($"{new string(' ', depth * 2)}... (depth limit)"); return; }

        ref var e = ref GetElement(index);
        var indent = new string(' ', depth * 2);

        sb.Append($"{indent}[{index}] {e.Type}");
        sb.Append($" {e.Rect.X:0},{e.Rect.Y:0} {e.Rect.Width:0}x{e.Rect.Height:0}");
        sb.Append($" children={e.ChildCount} first={e.FirstChild} next={e.NextSibling}");

        switch (e.Type)
        {
            case ElementType.Widget:
            {
                ref var d = ref e.Data.Widget;
                sb.Append($" id={d.Id}");
                break;
            }
            case ElementType.Size:
            {
                ref var s = ref e.Data.Size;
                sb.Append($" size={s.Size}");
                if (s.MinWidth > 0) sb.Append($" minW={s.MinWidth}");
                if (s.MinHeight > 0) sb.Append($" minH={s.MinHeight}");
                if (s.MaxWidth < float.MaxValue) sb.Append($" maxW={s.MaxWidth}");
                if (s.MaxHeight < float.MaxValue) sb.Append($" maxH={s.MaxHeight}");
                break;
            }
            case ElementType.Fill:
            {
                ref var d = ref e.Data.Fill;
                sb.Append($" color=#{(int)(d.Color.R*255):X2}{(int)(d.Color.G*255):X2}{(int)(d.Color.B*255):X2}");
                if (d.ImageAsset > 0)
                {                        
                    sb.Append($" image={((Asset)_assets[d.ImageAsset]!).Name}");
                    if (d.ImageStretch != ImageStretch.None)
                        sb.Append($" stretch={d.ImageStretch}");
                }
                    
                break;
            }
            case ElementType.Padding:
            {
                ref var d = ref e.Data;
                sb.Append($" pad={d.Padding.T:0},{d.Padding.R:0},{d.Padding.B:0},{d.Padding.L:0}");
                break;
            }
            case ElementType.Margin:
            {
                ref var d = ref e.Data;
                sb.Append($" margin={d.Margin.T:0},{d.Margin.R:0},{d.Margin.B:0},{d.Margin.L:0}");
                break;
            }
            case ElementType.Row:
            {
                if (e.Data.Spacing > 0) sb.Append($" spacing={e.Data.Spacing:0}");
                break;
            }
            case ElementType.Column:
            {
                if (e.Data.Spacing > 0) sb.Append($" spacing={e.Data.Spacing:0}");
                break;
            }
            case ElementType.Flex:
            {
                if (e.Data.Flex != 1f) sb.Append($" flex={e.Data.Flex}");
                break;
            }
            case ElementType.Align:
            {
                sb.Append($" align={e.Data.Align.X},{e.Data.Align.Y}");
                break;
            }
            case ElementType.Text:
            {
                ref var d = ref e.Data.Text;
                var text = d.Text.AsReadOnlySpan().ToString();
                if (text.Length > 40) text = text[..37] + "...";
                sb.Append($" \"{text}\" size={d.FontSize:0}");
                break;
            }
            case ElementType.Image:
            {
                ref var d = ref e.Data.Image;
                var asset = _assets[d.Asset];
                if (asset != null) sb.Append($" asset={((Asset)asset).Name}");
                break;
            }
            case ElementType.Opacity:
            {
                sb.Append($" opacity={e.Data.Opacity:0.##}");
                break;
            }
            case ElementType.Spacer:
            {
                sb.Append($" {e.Data.Spacing}");
                break;
            }
            case ElementType.Popup:
            {
                ref var d = ref e.Data.Popup;
                sb.Append($" anchor={d.AnchorRect.X:0},{d.AnchorRect.Y:0}");
                break;
            }
            case ElementType.Scene:
            {
                ref var d = ref e.Data.Scene;
                sb.Append($" size={d.Size} samples={d.SampleCount}");
                break;
            }
            case ElementType.Scroll:
            {
                ref var d = ref e.Data.Scroll;
                sb.Append($" speed={d.ScrollSpeed}");
                break;
            }
            case ElementType.Transform:
            {
                ref var d = ref e.Data.Transform;
                sb.Append($" pivot={d.Pivot} translate={d.Translate} rotate={d.Rotate} scale={d.Scale}");
                sb.Append($" matrix=[{e.Transform.M31:F1},{e.Transform.M32:F1}]");
                break;
            }
        }

        sb.AppendLine();

        // Recurse children
        var childOffset = (int)e.FirstChild;
        for (int i = 0; i < e.ChildCount; i++)
        {
            if (childOffset <= 0 && i > 0) break; // safety
            if (childOffset >= _elements.Length) break;
            DebugDumpElement(sb, childOffset, depth + 1);
            ref var child = ref GetElement(childOffset);
            childOffset = child.NextSibling;
        }
    }
#endif
}
