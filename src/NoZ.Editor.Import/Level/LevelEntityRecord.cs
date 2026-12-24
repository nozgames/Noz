//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An entity a level places (LevelAssembly: a .level's `entity`, or one a placed piece carries):
//  its name, the entity asset, the source file whose .meta holds [entity] (Library), its world
//  matrix (Y up) and the instance's properties, which LevelBuilder.ResolveEntities lays over the
//  asset's defaults.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelEntityRecord
{
    public string Name = "";
    public string Asset = "";
    public string Library = "";
    public Matrix4x4 Matrix = Matrix4x4.Identity;
    public List<KeyValuePair<string, string>> Properties = new();
}
