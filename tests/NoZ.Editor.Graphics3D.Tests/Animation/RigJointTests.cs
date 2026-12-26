//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rig's joints by name, asked by several threads at once: clips of one rig are baked side by side.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class RigJointTests
{
    [Fact]
    public void JointsAreFoundByManyAtOnce()
    {
        string[] names = [.. Enumerable.Range(0, 200).Select(i => $"joint{i}")];
        for (var n = 0; n < 200; n++)
        {
            var rig = new Rig { BoneNames = names, Parents = [], SourceBones = [], Deform = [], Lengths = [], RestModel = [], RestPose = [], InverseBind = [], VertexJoints = [], VertexWeights = [] };
            Parallel.For(0, 8, _ => Assert.Equal(199, rig.FindJoint("joint199")));
        }
    }
}
