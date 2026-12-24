//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

public static class SceneView
{
    public static void Draw(SceneDocument doc)
    {
        doc.DrawOrigin();
        using (Graphics.PushState())
        {
            Graphics.SetTransform(doc.Transform);
            doc.DrawNodeTree(doc.Root, Matrix3x2.Identity, Color.White);
        }
    }

    internal static void DrawNodeTree(this SceneDocument doc, SceneNode node, Matrix3x2 parent, Color parentTint)
    {
        var local = node == doc.Root ? Matrix3x2.Identity : node.LocalTransform;
        var world = local * parent;
        var nodeTint = node.Color.ToColor();
        var tint = new Color(
            parentTint.R * nodeTint.R,
            parentTint.G * nodeTint.G,
            parentTint.B * nodeTint.B,
            parentTint.A * nodeTint.A);

        if (node is SceneSprite s && s.Visible && s.Sprite.Value?.Sprite is { } sprite)
        {
            using (Graphics.PushState())
            {
                Graphics.SetTransform(world * doc.Transform);
                Graphics.SetColor(tint);
                Graphics.SetTextureFilter(s.Sprite.Value.TextureFilter);
                Graphics.SetShader(EditorAssets.Shaders.Sprite);
                Graphics.Draw(sprite);
            }
        }

        if (node.Visible)
        {
            foreach (var child in node.Children)
                doc.DrawNodeTree(child, world, tint);
        }
    }
}
