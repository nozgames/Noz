//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Mesh variants (docs/MeshFormat.md, "Variants"; MeshFile.Variant.cs): a `.mesh` naming a
//  parent owns its surface and weights and inherits the rig, clips, ragdoll and sockets. The text
//  writes back byte for byte; every error is reported with its file(line,col); the import of a
//  figure variant with a ragdoll override is the parent's SkinnedMesh but for its surface
//  and the overridden body; the parent and its clips are the variant's source dependencies (its
//  export goes stale when they change) and an open variant takes a changed parent in; override
//  edits and Revert to parent undo exactly and save only the ragdoll block's lines.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshVariantTests
{
    private static readonly MeshPalette Palette = RigTests.Palette;

    private const string Parent = """
        version 1
        palette palette
        bones {
            bone hips { head 0 1 0; length 0.5 }
            bone spine parent=hips { head 0 1.5 0; length 0.5 }
            bone arm parent=spine { head 0 2 0; rot 0 0 -90; length 0.5 }
        }
        ragdoll {
            body hips { radius 0.2; mass 10 }
            body spine { radius 0.15; mass 8; ball swing=30 min=-20 max=20 }
        }
        vertices {
            v -0.1 1 0 { w hips 1 }
            v 0.1 1 0 { w hips 1 }
            v 0.1 1.5 0 { w spine 1 }
            v -0.1 1.5 0 { w spine 1 }
            v 0.1 2 0 { w arm 1 }
            v -0.1 2 0 { w arm 1 }
        }
        faces {
            f 0 1 2 3 gradient=skin
            f 3 2 4 5 gradient=skin
        }
        sockets {
            socket tip { position 0 2.5 0 }
        }

        """;

    private const string Variant = """
        version 1
        parent "parent.mesh"
        palette palette
        ragdoll {
            body spine { radius 0.25; mass 8; ball swing=30 min=-20 max=20 }
        }
        vertices {
            v -0.2 1 0 { w hips 1 }
            v 0.2 1 0 { w hips 1 }
            v 0.2 1.5 0 { w spine 0.6; w hips 0.4 }
            v -0.2 1.5 0 { w spine 1 }
        }
        faces {
            f 0 1 2 3 gradient=skin tone=0.3
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_variant_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Lf(text)));
        return path;
    }

    // ---- the text ----

    [Fact]
    public void VariantTextRoundTripsAndKeepsOnlyItsOwnParts()
    {
        var mesh = MeshFile.Parse(Lf(Variant), "variant.mesh");
        Assert.Empty(mesh.Diagnostics);
        Assert.True(mesh.IsVariant);
        Assert.False(mesh.IsResolvedVariant);
        Assert.Equal("parent.mesh", mesh.Parent);
        Assert.Equal((2, 1), (mesh.ParentLine, mesh.ParentColumn));
        Assert.Empty(mesh.Bones);
        Assert.Null(mesh.Ragdoll);
        Assert.Equal(0.25f, mesh.RagdollOverrides!.FindBody("spine")!.Radius);
        Assert.Equal(Lf(Variant), mesh.Write());
    }

    [Theory]
    [InlineData("cameras {\n}\n", "cameras")]
    [InlineData("sockets {\n    socket tip { position 0 1 0 }\n}\n", "sockets")]
    public void AVariantHasNoSocketsOrCamerasOfItsOwn(string block, string node)
    {
        var text = Lf(Variant).Replace("palette palette\n", "palette palette\n" + block);
        var error = Assert.Throws<KdlException>(() => MeshFile.Parse(text, "variant.mesh"));
        Assert.Contains($"variant.mesh(4,1)", error.Message);
        Assert.Contains($"can't have `{node}`", error.Message);
    }

    // ---- resolving, and every error ----

    [Fact]
    public void ResolveGivesTheParentsRigClipsRagdollAndSockets()
    {
        var folder = NewFolder();
        Write(folder, "parent.mesh", Lf(Parent).Replace("ragdoll {", "clips {\n    clip idle \"anims/idle.anim\"\n}\nragdoll {"));
        var path = Write(folder, "variant.mesh", Variant);
        var mesh = MeshFile.LoadResolved(path);

        Assert.True(mesh.IsResolvedVariant);
        Assert.Equal(["hips", "spine", "arm"], mesh.Bones.Select(b => b.Name));
        Assert.Equal("tip", Assert.Single(mesh.Sockets).Name);
        // The parent's clip, its path from the parent's folder.
        var clip = Assert.Single(mesh.Clips);
        Assert.Equal(Path.Combine(folder, "anims", "idle.anim"), mesh.ClipPath(clip));
        // The merged ragdoll: the parent's order, spine overridden, hips the parent's.
        Assert.Equal(["hips", "spine"], mesh.Ragdoll!.Bodies.Select(b => b.Bone));
        Assert.Equal(0.25f, mesh.Ragdoll.FindBody("spine")!.Radius);
        Assert.Equal(0.2f, mesh.Ragdoll.FindBody("hips")!.Radius);
        Assert.True(mesh.IsOverridden("spine"));
        Assert.False(mesh.IsOverridden("hips"));
        // Its own surface.
        Assert.Equal(4, mesh.Vertices.Count);
        Assert.Equal(1, mesh.FaceCount);
        // Writing the resolved mesh writes the variant as it was.
        Assert.Equal(Lf(Variant), mesh.Write());
        // An error in an inherited body names the parent's file.
        Assert.Equal(Path.Combine(folder, "parent.mesh"), mesh.Ragdoll.FindBody("hips")!.File);
    }

    // Lighting by islands is each mesh's own choice: a parent that has it doesn't turn it on in a variant.
    [Fact]
    public void AVariantDoesNotTakeItsParentsIslandNormals()
    {
        var folder = NewFolder();
        Write(folder, "parent.mesh", Lf(Parent).Replace("palette palette\n", "palette palette\nisland_normals 1\n"));
        var path = Write(folder, "variant.mesh", Variant);
        var mesh = MeshFile.LoadResolved(path);
        Assert.Equal(1f, mesh.ParentMesh!.IslandNormals);
        Assert.Null(mesh.FaceIslands());
    }

    // A variant shades by its parent's smooth angle unless it sets its own; only its own is written.
    [Fact]
    public void AVariantInheritsItsParentsSmoothAngle()
    {
        var folder = NewFolder();
        Write(folder, "parent.mesh", Lf(Parent).Replace("palette palette\n", "palette palette\nsmooth_angle 50\n"));
        var path = Write(folder, "variant.mesh", Variant);
        var mesh = MeshFile.LoadResolved(path);
        Assert.Null(mesh.SmoothAngle);
        Assert.Equal(50f, mesh.EffectiveSmoothAngle);
        // Set (by the parent): its smooth=#true faces take it too.
        Assert.Equal(50f, mesh.MarkedSmoothAngle);
        Assert.Equal(Lf(Variant), mesh.Write());

        var own = Lf(Variant).Replace("palette palette\n", "palette palette\nsmooth_angle 12\n");
        var ownPath = Write(folder, "own.mesh", own);
        var withOwn = MeshFile.LoadResolved(ownPath);
        Assert.Equal(12f, withOwn.EffectiveSmoothAngle);
        Assert.Equal(own, withOwn.Write());
    }

    private static string ResolveError(string variant, string? parent = null, string? parentName = "parent.mesh")
    {
        var folder = NewFolder();
        if (parent != null && parentName != null) Write(folder, parentName, parent);
        var path = Write(folder, "variant.mesh", variant);
        var error = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(path));
        return error.Message.Replace(folder + Path.DirectorySeparatorChar, "");
    }

    // Hair that swings, a loose hem: bones on top of the parent's, which the parent's clips know nothing of.
    private static readonly string WithBones = Lf(Variant)
        .Replace("palette palette\n", "palette palette\nbones {\n    bone Swing_B parent=Swing_A { head 0 2.4 0; length 0.2 }\n    bone Swing_A parent=spine { head 0 2.2 0; length 0.2 }\n}\n")
        .Replace("v -0.2 1.5 0 { w spine 1 }", "v -0.2 1.5 0 { w spine 0.5; w Swing_B 0.5 }");

    [Fact]
    public void AVariantsOwnBonesComeAfterItsParents()
    {
        var folder = NewFolder();
        Write(folder, "parent.mesh", Parent);
        var read = MeshFile.Parse(WithBones, "variant.mesh");
        Assert.Empty(read.Diagnostics);
        Assert.Empty(read.Bones);
        Assert.Equal(WithBones, read.Write());

        var mesh = MeshFile.LoadResolved(Write(folder, "variant.mesh", WithBones));
        Assert.Equal(WithBones, mesh.Write());
        Assert.Equal(["Swing_B", "Swing_A"], mesh.OwnBones.Select(b => b.Name));
        Assert.Equal(["Swing_B", "Swing_A"], mesh.Own().OwnBones.Select(b => b.Name));
        // Its joints: the parent's at the parent's indices, then its own, each after the one it is on.
        var parent = RigImporter.BuildRig(MeshFile.LoadResolved(Path.Combine(folder, "parent.mesh")), []);
        var rig = RigImporter.BuildRig(mesh, []);
        Assert.Equal([.. parent.BoneNames, "Swing_A", "Swing_B"], rig.BoneNames);
        Assert.Equal(rig.BoneNames.AsSpan().IndexOf("spine"), rig.Parents[3]);
        Assert.Equal(3, rig.Parents[4]);
        // The parent read again: they stay.
        Assert.Equal(mesh.Bones.Select(b => b.Name), mesh.Rebase(mesh.ParentMesh!).Bones.Select(b => b.Name));
        Assert.Equal(mesh.Bones.Select(b => b.Name), mesh.WithoutResolvedProps().Bones.Select(b => b.Name));
    }

    [Theory]
    [InlineData("bone Swing_B parent=Swing_A", "bone arm parent=Swing_A", "variant.mesh(5,5): bone `arm`: the parent `parent.mesh` has it already (a variant adds bones, it can't change its parent's)")]
    [InlineData("bone Swing_B parent=Swing_A", "bone Swing_A parent=spine", "variant.mesh(6,5): bone `Swing_A` is given twice")]
    [InlineData("bone Swing_A parent=spine", "bone Swing_A", "variant.mesh(6,5): bone `Swing_A` needs a parent")]
    [InlineData("bone Swing_A parent=spine", "bone Swing_A parent=tail", "variant.mesh(6,5): bone `Swing_A` has parent `tail`, which is neither")]
    public void AnOwnBoneNeedsANewNameAndAParent(string from, string to, string expected) =>
        Assert.Contains(expected, ResolveError(WithBones.Replace(from, to), Parent));

    [Fact]
    public void AMissingParentIsAnError() =>
        Assert.StartsWith("variant.mesh(2,1): parent `parent.mesh` not found", ResolveError(Variant));

    [Fact]
    public void AParentThatIsAVariantIsAnError()
    {
        var folder = NewFolder();
        Write(folder, "base.mesh", Parent);
        Write(folder, "parent.mesh", Lf(Variant).Replace("parent.mesh", "base.mesh"));
        var path = Write(folder, "variant.mesh", Variant);
        var error = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(path)).Message;
        Assert.Contains("variant.mesh(2,1): parent `parent.mesh` is itself a variant (of `base.mesh`)", error);
    }

    [Fact]
    public void ACycleIsAnError()
    {
        // Its own parent.
        Assert.Contains("variant.mesh(2,1): parent `variant.mesh` is this mesh itself (a cycle)",
            ResolveError(Lf(Variant).Replace("parent.mesh", "variant.mesh")));
        // Two variants naming each other.
        Assert.Contains("variant.mesh(2,1): parent `parent.mesh` names this mesh as its parent (a cycle)",
            ResolveError(Variant, Lf(Variant).Replace("parent.mesh", "variant.mesh")));
    }

    [Fact]
    public void AParentWithoutARigIsAnError()
    {
        var unrigged = "version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 0 1 0\n}\nfaces {\n    f 0 1 2 gradient=skin\n}\n";
        Assert.Contains("variant.mesh(2,1): parent `parent.mesh` has no bones; only a rigged mesh can have variants", ResolveError(Variant, unrigged));
        var broken = Lf(Parent).Replace("bone arm parent=spine", "bone arm parent=nothing");
        Assert.Contains("variant.mesh(2,1): parent `parent.mesh`'s rig doesn't build", ResolveError(Variant, broken));
        Assert.Contains("variant.mesh(2,1): parent `parent.mesh` doesn't read", ResolveError(Variant, "version 1\nvertices {\n    v 0 0\n}\n"));
    }

    [Fact]
    public void AWeightOnABoneTheParentDoesntHaveIsAnError()
    {
        var text = Lf(Variant).Replace("v 0.2 1.5 0 { w spine 0.6; w hips 0.4 }", "v 0.2 1.5 0 { w spine 0.6; w tail 0.4 }")
            .Replace("v -0.2 1.5 0 { w spine 1 }", "v -0.2 1.5 0 { w tail 1 }");
        var error = ResolveError(text, Parent);
        Assert.Equal("variant.mesh(10,32): 2 weights name bone `tail`, which the parent `parent.mesh` doesn't have", error);
    }

    [Fact]
    public void AnOverrideNeedsAParentBodyOnItsBone()
    {
        var onArm = Lf(Variant).Replace("body spine {", "body arm {");
        Assert.Equal("variant.mesh(5,5): ragdoll override on `arm`: the parent `parent.mesh` has no body there (a variant overrides its parent's bodies; it can't add one)",
            ResolveError(onArm, Parent));
        var onNothing = Lf(Variant).Replace("body spine {", "body wing {");
        Assert.Equal("variant.mesh(5,5): ragdoll override on `wing`: the parent `parent.mesh` has no such bone", ResolveError(onNothing, Parent));
        var twice = Lf(Variant).Replace("ragdoll {\n", "ragdoll {\n    body spine { radius 0.3; mass 8 }\n");
        Assert.Equal("variant.mesh(6,5): bone `spine` has two ragdoll overrides", ResolveError(twice, Parent));
    }

    // ---- overrides from edits of the merged ragdoll ----

    [Fact]
    public void EditsOfTheMergedRagdollBecomeOverrides()
    {
        var folder = NewFolder();
        Write(folder, "parent.mesh", Parent);
        var mesh = MeshFile.LoadResolved(Write(folder, "variant.mesh", Variant));

        // An edit of an inherited body makes it an override; the edited override stays one.
        var hips = mesh.Ragdoll!.FindBody("hips")!.Clone();
        hips.Mass = 12;
        var edited = mesh.WithRagdoll(mesh.Ragdoll.WithBody(hips));
        Assert.True(edited.IsOverridden("hips"));
        Assert.True(edited.IsOverridden("spine"));
        Assert.Null(edited.RagdollOverrides!.FindBody("hips")!.File);
        Assert.Equal(12, edited.Ragdoll!.FindBody("hips")!.Mass);
        Assert.Contains("body hips { radius 0.2; mass 12 }", edited.Write());

        // A body can't be added (no parent body there) or removed (it keeps what it had).
        var arm = new MeshRagdollBody { Bone = "arm", Radius = 0.1f, Mass = 2 };
        var added = edited.WithRagdoll(edited.Ragdoll.WithBody(arm));
        Assert.Null(added.Ragdoll!.FindBody("arm"));
        var removed = edited.WithRagdoll(edited.Ragdoll.WithoutBody("spine"));
        Assert.Equal(0.25f, removed.Ragdoll!.FindBody("spine")!.Radius);

        // Revert: the parent's body again; the last one gone, no ragdoll block.
        var reverted = edited.WithoutOverride("hips").WithoutOverride("spine");
        Assert.Null(reverted.RagdollOverrides);
        Assert.True(MeshRagdoll.Same(reverted.Ragdoll, reverted.InheritedRagdoll));
        Assert.DoesNotContain("ragdoll", reverted.Write());
    }

    // ---- a figure variant: import resolution ----

    private static string CopyFigure(out string folder)
    {
        folder = NewFolder();
        return RagdollTests.CopyFigure(folder);
    }

    private static SkinnedMeshDocument Open(string path)
    {
        var document = new SkinnedMeshDocument { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
        document.Load();
        return document;
    }

    private const string Thigh = "mixamorig:LeftUpLeg";

    // A figure variant as New variant writes it, then a few faces deleted and the left thigh's
    // capsule made thicker.
    private static (string Parent, string Variant) FigureVariant(out string folder)
    {
        var parentPath = CopyFigure(out folder);
        var parent = Open(parentPath);
        var variantPath = parent.WriteVariant("figure_test_variant", out var error);
        Assert.Null(error);
        Assert.Equal(Path.Combine(folder, "figure_test_variant.mesh"), variantPath);

        var own = MeshFile.Load(variantPath!);
        Assert.Equal("figure.mesh", own.Parent);
        own.Groups[0].Faces.RemoveRange(0, 40);
        var thigh = MeshFile.Load(parentPath).Ragdoll!.FindBody(Thigh)!.Clone();
        thigh.Radius *= 1.5f;
        thigh.EndRadius = (thigh.EndRadius ?? thigh.Radius) * 1.5f;
        own.RagdollOverrides = new MeshRagdoll { Bodies = [thigh] };
        File.WriteAllBytes(variantPath!, Encoding.UTF8.GetBytes(own.Write()));
        return (parentPath, variantPath!);
    }

    [Fact]
    public void NewVariantWritesTheSurfaceWeightsAndMetaWithoutAPosition()
    {
        var parentPath = CopyFigure(out var folder);
        File.AppendAllText(parentPath + ".meta", "position = 3,4\n".Replace("position", "\n[editor]\nposition"));
        var parent = Open(parentPath);
        Assert.Equal("figure_variant", parent.VariantName());
        var path = parent.WriteVariant(null, out var error)!;
        Assert.Null(error);
        Assert.Equal(Path.Combine(folder, "figure_variant.mesh"), path);
        Assert.Equal("figure_variant_2", parent.VariantName());

        var own = MeshFile.Load(path);
        var source = MeshFile.Load(parentPath);
        Assert.Equal("figure.mesh", own.Parent);
        Assert.Empty(own.Bones);
        Assert.Empty(own.Clips);
        Assert.Null(own.RagdollOverrides);
        Assert.Equal(source.Vertices, own.Vertices);
        Assert.Equal(source.FaceCount, own.FaceCount);
        for (var v = 0; v < source.Vertices.Count; v++)
            Assert.Equal(source.WeightsOf(v), own.WeightsOf(v));
        var text = File.ReadAllText(path);
        Assert.StartsWith("version 1\nparent \"figure.mesh\"\npalette palette\nvertices {", text);

        var meta = PropertySet.LoadFile(path + ".meta")!;
        Assert.Equal("180", meta.GetString("mesh", "yaw", ""));
        Assert.False(meta.HasKey("editor", "position"));
        Assert.Equal("false", meta.GetString("editor", "export", "").ToLowerInvariant());    // the parent's (figure.mesh isn't exported)

        // A variant has no variants; the name taken is refused.
        Assert.Null(Open(path).WriteVariant(null, out error));
        Assert.Contains("is a variant itself", error);
        Assert.Null(parent.WriteVariant("figure_variant", out error));
        Assert.Contains("exists already", error);
    }

    [Fact]
    public void AFigureVariantImportsAsTheParentButItsSurfaceAndOverride()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var (parentPath, variantPath) = FigureVariant(out _);
            var meta = PropertySet.LoadFile(parentPath + ".meta");
            var parent = Open(parentPath).ImportSkinned(meta!, []);
            var variant = Open(variantPath).ImportSkinned(PropertySet.LoadFile(variantPath + ".meta")!, []);

            // The skeleton.
            Assert.Equal(parent.JointNames, variant.JointNames);
            Assert.Equal(parent.Parents, variant.Parents);
            Assert.Equal(parent.InverseBindMatrices, variant.InverseBindMatrices);
            Assert.Equal(parent.RestPose, variant.RestPose);
            Assert.Equal(parent.RootTransform, variant.RootTransform);

            // The clips, with their edits, sample for sample.
            Assert.Equal(parent.Clips.Select(c => c.Name), variant.Clips.Select(c => c.Name));
            Assert.Contains("walk", variant.Clips.Select(c => c.Name));
            for (var i = 0; i < parent.Clips.Length; i++)
            {
                Assert.Equal(parent.Clips[i].FrameCount, variant.Clips[i].FrameCount);
                Assert.Equal(parent.Clips[i].Samples, variant.Clips[i].Samples);
                Assert.Equal(parent.Clips[i].Markers.Select(m => (m.Name, m.Time)), variant.Clips[i].Markers.Select(m => (m.Name, m.Time)));
            }

            // The ragdoll: the parent's but the thigh.
            var a = parent.Ragdoll!;
            var b = variant.Ragdoll!;
            Assert.Equal(a.BodyCount, b.BodyCount);
            var thighJoint = Array.IndexOf(variant.JointNames, Thigh);
            for (var i = 0; i < a.BodyCount; i++)
            {
                Assert.Equal(a.Bodies[i].Bone, b.Bodies[i].Bone);
                Assert.Equal(a.Joints[i].Type, b.Joints[i].Type);
                Assert.Equal(a.Joints[i].Axis, b.Joints[i].Axis);
                if (a.Bodies[i].Bone == thighJoint)
                {
                    Assert.Equal(a.Bodies[i].Radius * 1.5f, b.Bodies[i].Radius, 5);
                    Assert.True(b.Bodies[i].EndRadius > a.Bodies[i].EndRadius);
                    Assert.Equal(a.Bodies[i].Mass, b.Bodies[i].Mass);
                }
                else
                    Assert.Equal(a.Bodies[i], b.Bodies[i]);
            }
            Assert.Equal(a.TotalMass, b.TotalMass);

            // Its own geometry: fewer faces, so fewer indices.
            Assert.True(variant.Indices.Length < parent.Indices.Length);
            Assert.NotEqual(parent.Vertices.Length, variant.Vertices.Length);
        }
        finally { MeshDocument.Palettes = previous; }
    }

    // ---- dependencies: the parent changing re-exports the variant ----

    [Fact]
    public void TheParentAndItsClipsAreTheVariantsSourceDependencies()
    {
        var (parentPath, variantPath) = FigureVariant(out var folder);
        var document = Open(variantPath);
        var dependencies = document.SourceDependencies.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFullPath(parentPath), dependencies);
        // Inactive source takes can live beside a rig. Only listed clips are dependencies.
        var listed = MeshFile.Load(parentPath).AllClipFiles().Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(listed);
        foreach (var anim in Directory.GetFiles(Path.Combine(folder, "figure"), "*.anim"))
            Assert.Equal(listed.Contains(Path.GetFullPath(anim)), dependencies.Contains(Path.GetFullPath(anim)));

        // Project.QueueExport re-exports a document when SourceWriteTimeUtc is newer than its
        // exported asset: a change to the parent or to one of its clips makes it so.
        var exported = DateTime.UtcNow.AddMinutes(1);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(file, exported.AddMinutes(-5));
        Assert.True(document.SourceWriteTimeUtc <= exported);
        File.SetLastWriteTimeUtc(parentPath, exported.AddMinutes(1));
        Assert.True(document.SourceWriteTimeUtc > exported);
        File.SetLastWriteTimeUtc(parentPath, exported.AddMinutes(-5));
        File.SetLastWriteTimeUtc(Path.Combine(folder, "figure", "walk.anim"), exported.AddMinutes(2));
        Assert.True(document.SourceWriteTimeUtc > exported);
    }

    [Fact]
    public void AnOpenVariantTakesInAChangedParent()
    {
        var (parentPath, variantPath) = FigureVariant(out _);
        var document = Open(variantPath);
        Assert.Null(document.SourceError);
        // An unsaved edit of its own surface stays.
        var faces = document.Source.Faces.Select(f => f.WithColour("skin", Enumerable.Repeat(0.9f, f.Vertices.Length).ToArray())).ToList();
        document.SetFaces(faces);
        var own = document.Source;

        // The parent's hips mass changes on disk (a save of it).
        var text = File.ReadAllText(parentPath);
        var parentHips = MeshFile.Load(parentPath).Ragdoll!.FindBody("mixamorig:Hips")!;
        var changed = MeshFile.WithRagdollText(text, MeshFile.Load(parentPath).Ragdoll!.WithBody(WithMass(parentHips, 9)));
        File.WriteAllText(parentPath, changed);
        document.OnSourceDependencyChanged(parentPath);

        Assert.Null(document.SourceError);
        Assert.Equal(9, document.Source.Ragdoll!.FindBody("mixamorig:Hips")!.Mass);
        Assert.True(document.Source.IsOverridden(Thigh));
        Assert.Same(own.Groups, document.Source.Groups);
        Assert.Equal(0.9f, document.Source.Faces.First().Tone);
        // Not its parent: nothing happens.
        var before = document.Source;
        document.OnSourceDependencyChanged(Path.Combine(Path.GetDirectoryName(parentPath)!, "figure", "walk.anim"));
        Assert.Same(before, document.Source);
    }

    // ---- what the editor shows: the parent's unsaved edits (a nested editor closed) ----

    [Fact]
    public void AParentEditedInANestedEditorShowsInTheOpenVariantUnsavedButNeverInItsExport()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        var folder = NewFolder();
        var parentPath = Write(folder, "parent.mesh", Parent);
        var variantPath = Write(folder, "variant.mesh", Variant);
        var parentBytes = File.ReadAllBytes(parentPath);
        var variantBytes = File.ReadAllBytes(variantPath);
        var variant = Open(variantPath);
        var parent = Open(parentPath);
        MeshPropImports.Documents = file => new[] { variant, parent }.FirstOrDefault(d => MeshFile.SamePath(d.Path, file));
        try
        {
            Assert.False(variant.TakeOpenSources());
            var own = variant.Source;

            // The parent's surface moved and its hips body heavier, unsaved.
            var parentSnapshot = new SkinnedMeshDocument();
            parentSnapshot.Clone(parent);
            var up = new Vector3(0, 0.5f, 0);
            parent.SetVertexPositions([.. parent.Source.Vertices.Select(v => v + up)]);
            parent.SetRagdoll(parent.Source.Ragdoll!.WithBody(WithMass(parent.Source.Ragdoll.FindBody("hips")!, 12)));
            parent.IncrementVersion();
            Assert.True(variant.TakeOpenSources());
            Assert.Same(parent.Source, variant.Source.ParentMesh);                 // what the Body preview draws
            Assert.Equal(12, variant.Source.Ragdoll!.FindBody("hips")!.Mass);
            Assert.True(variant.Source.IsOverridden("spine"));
            Assert.Same(own.Vertices, variant.Source.Vertices);                    // its own surface as it was
            Assert.False(variant.IsModified);
            Assert.False(variant.TakeOpenSources());

            // The export reads the files: the parent's body as saved.
            var exported = variant.ImportSkinned(PropertySet.LoadFile(variantPath + ".meta") ?? new PropertySet(), []);
            Assert.Equal(18f, exported.Ragdoll!.TotalMass, 3);              // hips 10 + spine 8, not 12 + 8
            variant.Save();
            Assert.Equal(variantBytes, File.ReadAllBytes(variantPath));
            Assert.Equal(parentBytes, File.ReadAllBytes(parentPath));

            // A parent edit the variant no longer fits (its spine bone gone): said once, what it
            // showed kept; undone, taken in again.
            var shown = variant.Source;
            var broken = parent.Source.Copy();
            broken.Bones = [.. parent.Source.Bones.Where(b => b.Name == "hips")];
            parent.SetRig(broken);
            Assert.False(variant.TakeOpenSources());
            Assert.Same(shown, variant.Source);
            Assert.NotNull(variant.SourceError);
            parent.Clone(parentSnapshot);
            Assert.True(variant.TakeOpenSources());
            Assert.Null(variant.SourceError);
            Assert.Equal(10, variant.Source.Ragdoll!.FindBody("hips")!.Mass);

            // Saved: the file again (no unsaved edits left).
            parent.SetRagdoll(parent.Source.Ragdoll!.WithBody(WithMass(parent.Source.Ragdoll.FindBody("hips")!, 11)));
            parent.Save();
            Assert.False(parent.IsModified);
            Assert.True(variant.TakeOpenSources());
            Assert.NotSame(parent.Source, variant.Source.ParentMesh);
            Assert.Equal(11, variant.Source.Ragdoll!.FindBody("hips")!.Mass);
        }
        finally
        {
            MeshPropImports.Documents = null;
            MeshDocument.Palettes = previous;
        }
    }

    private static MeshRagdollBody WithMass(MeshRagdollBody body, float mass)
    {
        var b = body.Clone();
        b.Mass = mass;
        return b;
    }

    // ---- undo: overrides and Revert to parent ----

    [Fact]
    public void OverrideAndRevertUndoExactlyAndSaveOnlyTheRagdollLines()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var (_, variantPath) = FigureVariant(out _);
            var original = File.ReadAllBytes(variantPath);
            var document = Open(variantPath);
            var rig = document.Rig!;
            var source = document.Source;
            Assert.True(source.IsOverridden(Thigh));

            var snapshots = new List<SkinnedMeshDocument>();
            void Step(Action change)
            {
                var snapshot = new SkinnedMeshDocument();
                snapshot.Clone(document);
                snapshots.Add(snapshot);
                change();
            }
            // 1. The right shin thicker (with symmetry: the left one too): two new overrides.
            var shin = document.Source.Ragdoll!.FindBody("mixamorig:RightLeg")!.Clone();
            shin.Radius = 0.06f;
            Step(() => document.SetRagdoll(RagdollEdit.Edit(document.Source.Ragdoll!, shin, RagdollField.Radius, document.Source, rig, true, out _)));
            Assert.True(document.Source.IsOverridden("mixamorig:RightLeg"));
            Assert.True(document.Source.IsOverridden("mixamorig:LeftLeg"));
            Assert.Equal(3, document.Source.RagdollOverrides!.Bodies.Count);
            // 2. The thigh back to the parent's, 3. the right shin too.
            Step(() => Assert.True(document.RevertRagdollBody(Thigh)));
            Assert.False(document.Source.IsOverridden(Thigh));
            Assert.True(document.Source.Ragdoll!.FindBody(Thigh)!.SameAs(document.Source.InheritedRagdoll!.FindBody(Thigh)!));
            Step(() => Assert.True(document.RevertRagdollBody("mixamorig:RightLeg")));
            Assert.Equal(["mixamorig:LeftLeg"], document.Source.RagdollOverrides!.Bodies.Select(b => b.Bone));
            Assert.False(document.RevertRagdollBody("mixamorig:Hips"));
            // The rig and surface were kept throughout.
            Assert.Same(rig, document.Rig);
            Assert.Same(source.Vertices, document.Source.Vertices);

            // Undo all: the very Source the file gave; a save is the file's bytes.
            for (var i = snapshots.Count - 1; i >= 0; i--) document.Clone(snapshots[i]);
            Assert.Same(source, document.Source);
            document.Save();
            Assert.Equal(original, File.ReadAllBytes(variantPath));

            // Redo the revert of the thigh and save: only the ragdoll block's lines change (it goes).
            document.Clone(snapshots[0]);
            Assert.Same(source, document.Source);
            document.SetRagdoll(document.Source.Ragdoll);
            Assert.True(document.RevertRagdollBody(Thigh));
            document.Save();
            var saved = File.ReadAllText(variantPath);
            var before = Encoding.UTF8.GetString(original);
            Assert.DoesNotContain("ragdoll", saved);
            Assert.Equal(before[before.IndexOf("vertices {", StringComparison.Ordinal)..], saved[saved.IndexOf("vertices {", StringComparison.Ordinal)..]);
            Assert.Equal(before[..before.IndexOf("ragdoll {", StringComparison.Ordinal)], saved[..saved.IndexOf("vertices {", StringComparison.Ordinal)]);
            // And it reads back resolved, every body the parent's.
            var reread = MeshFile.LoadResolved(variantPath);
            Assert.Null(reread.RagdollOverrides);
            Assert.True(MeshRagdoll.Same(reread.Ragdoll, reread.InheritedRagdoll));
        }
        finally { MeshDocument.Palettes = previous; }
    }
}
