//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Nested editors (docs/NestedEditors.md): an editor opens a document it refers to nested in
//  itself, the workspace keeps the chain. Opening suspends the parent and closing resumes it as
//  it was (its commands back, the closed one disposed, nothing saved); the chain is at most
//  Workspace.MaxNestedDepth deep (deeper replaces the top); a document already in the chain is a
//  crumb back to it; a crumb click (CloseNestedTo) closes back to it; Tab (LeaveOne) closes one;
//  each link's frame is taken every frame after the parents advanced their backdrops, so the
//  child follows a playing clip, composed down the chain until a parent has no frame; the context
//  toggle shows the top in isolation; an editor that does nothing about nesting still nests (in
//  isolation); a mesh drawn as a backdrop leaves out the prop or effect nested over it.
//

using System.Numerics;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection("Workspace")]
public class NestedEditorTests : IDisposable
{
    private static readonly AssetType StubType = AssetType.FromString("NST_");
    private const string Extension = ".nesttest";
    private static readonly DocumentDef Def = new()
    {
        Type = StubType,
        Name = "NestTest",
        Extensions = [Extension],
        Factory = _ => new StubDocument(),
    };

    private sealed class StubDocument : Document;

    static NestedEditorTests()
    {
        Project.RegisterDef(Def);
        DocumentView.Set<StubDocument>(new DocumentView { EditorFactory = document => new Stub(document) });
    }

    private readonly List<Document> _documents = [];

    public void Dispose()
    {
        Workspace.EndChainForTests();
        foreach (var document in _documents) Project.Remove(document);
    }

    private Document NewDocument(string name)
    {
        var document = Project.Create(Path.Combine(Path.GetTempPath(), name + Extension))!;
        _documents.Add(document);
        return document;
    }

    // An editor that records what the chain does to it, and (when placed) puts each document it
    // opens at Offset + Time along x, Time advanced by each UpdateBackdrop (a playing clip).
    private sealed class Stub(Document document) : DocumentEditor(document)
    {
        public bool Placed;
        public Vector3 Offset;
        public float Time;
        public int Suspends, Resumes, Backdrops, ContextChanges;
        public bool Disposed;
        public DocumentEditor? ClosedOver;

        public Stub Commanded()
        {
            Commands = [new Command(Document.Name, () => { })];
            return this;
        }

        public override bool TryGetContextFrame(NestedContext context, out Matrix4x4 frame)
        {
            frame = Matrix4x4.CreateTranslation(Offset + new Vector3(Time, 0, 0));
            return Placed;
        }

        public override void UpdateBackdrop()
        {
            Backdrops++;
            Time += 1f;
        }

        public override void OnSuspend() => Suspends++;
        public override void OnResume(DocumentEditor closed)
        {
            Resumes++;
            ClosedOver = closed;
            Assert.False(((Stub)closed).Disposed);                 // still alive: take what to keep of it
        }
        public override void OnContextShownChanged(bool shown) => ContextChanges++;
        public override void Dispose()
        {
            Disposed = true;
            base.Dispose();
        }
    }

    private Stub Root(string name = "root")
    {
        var root = new Stub(NewDocument(name)).Commanded();
        Workspace.BeginChainForTests(root);
        return root;
    }

    private Stub Open(DocumentEditor parent, string name, string kind = "prop")
    {
        var document = _documents.FirstOrDefault(d => d.Name == name) ?? NewDocument(name);
        Assert.True(parent.OpenNested(document, new NestedContext(kind, name)));
        Workspace.StepNestedForTests();
        return (Stub)Workspace.ActiveEditor!;
    }

    [Fact]
    public void OpeningSuspendsTheParentAndClosingResumesItAsItWas()
    {
        var root = Root();
        var document = NewDocument("staff");
        root.OpenNested(document, new NestedContext("prop", "staff"));
        Assert.Equal(1, Workspace.NestedDepth);                    // at the start of the next frame
        Workspace.StepNestedForTests();

        var child = (Stub)Workspace.ActiveEditor!;
        Assert.Equal(2, Workspace.NestedDepth);
        Assert.Same(root, child.NestedParent);
        Assert.Equal("prop staff", child.Context!.Text);
        Assert.True(root.IsSuspended);
        Assert.Equal(1, root.Suspends);
        Assert.True(root.Document.IsEditing);                      // the parent's document stays open (its undo too)
        Assert.True(document.IsEditing);
        Assert.Equal("root > staff", Workspace.ChainText());

        Assert.False(Workspace.LeaveOneForTests());               // Tab: one closes, the workspace stays
        Workspace.StepNestedForTests();
        Assert.Same(root, Workspace.ActiveEditor);
        Assert.Equal(1, Workspace.NestedDepth);
        Assert.False(root.IsSuspended);
        Assert.Equal(1, root.Resumes);
        Assert.Same(child, root.ClosedOver);
        Assert.True(child.Disposed);
        Assert.False(document.IsEditing);
        Assert.True(root.Document.IsEditing);
        Assert.Contains(CommandManager.Filtered(""), c => c.Name == "root");   // the parent's commands back
        Assert.True(Workspace.LeaveOneForTests());                // at the root: the workspace leaves
    }

    [Fact]
    public void TheChainIsAtMostFourDeepAndDeeperReplacesTheTop()
    {
        var root = Root();
        var a = Open(root, "a");
        var b = Open(a, "b");
        var c = Open(b, "c");
        Assert.Equal(Workspace.MaxNestedDepth, Workspace.NestedDepth);
        var d = Open(c, "d");
        Assert.Equal(Workspace.MaxNestedDepth, Workspace.NestedDepth);
        Assert.Equal("root > a > b > d", Workspace.ChainText());
        Assert.True(c.Disposed);
        Assert.Same(b, d.NestedParent);
    }

    [Fact]
    public void ADocumentAlreadyInTheChainIsACrumbBackAndACrumbClickClosesBackToIt()
    {
        var root = Root();
        var a = Open(root, "a");
        var b = Open(a, "b");
        var c = Open(b, "c");

        // The holder opened from its prop: back to it, not a second editor.
        b.OpenNested(a.Document, new NestedContext("parent", "a"));
        Workspace.StepNestedForTests();
        Assert.Equal("root > a", Workspace.ChainText());
        Assert.Same(a, Workspace.ActiveEditor);
        Assert.True(b.Disposed && c.Disposed);

        Open(a, "b2");
        Workspace.CloseNestedTo(0);                                 // the root's crumb
        Workspace.StepNestedForTests();
        Assert.Equal("root", Workspace.ChainText());
        Assert.Same(root, Workspace.ActiveEditor);
        Assert.False(root.IsSuspended);
    }

    [Fact]
    public void TheFrameFollowsTheParentsClipAndComposesDownTheChain()
    {
        var root = Root();
        root.Placed = true;
        root.Offset = new Vector3(0, 1, 0);
        var a = Open(root, "a");
        a.Placed = true;
        a.Offset = new Vector3(0, 0, 2);
        var b = Open(a, "b");

        // Each frame the parents advance first (UpdateBackdrop), then the frames are taken.
        var before = Workspace.NestedFrame(b).Translation;
        Workspace.StepNestedForTests();
        var after = Workspace.NestedFrame(b).Translation;
        Assert.Equal(root.Time + a.Time, after.X, 4);
        Assert.Equal(1f, after.Y, 4);
        Assert.Equal(2f, after.Z, 4);
        Assert.Equal(2f, after.X - before.X, 4);                 // both parents' clips moved it on
        Assert.Equal(Vector3.Zero, Workspace.NestedFrame(root).Translation);
        Assert.Equal(new Vector3(root.Time, 1, 0), Workspace.NestedFrame(a).Translation);
        Assert.True(Workspace.IsInContext(b));
        Assert.Equal(2, Workspace.BackdropCount);
        Assert.Same(root, Workspace.BackdropEditor(0));
        Assert.Equal("a", Workspace.BackdropOmit(root)!.Name);    // each backdrop leaves out what is over it
        Assert.Equal("b", Workspace.BackdropOmit(a)!.Name);
        Assert.Same(a, Workspace.NestedChild(root));               // the editor over each one
        Assert.Same(b, Workspace.NestedChild(a));
        Assert.Null(Workspace.NestedChild(b));
        Assert.True(Workspace.IsBackdropEditor(root));
        Assert.True(Workspace.IsBackdropEditor(a));
        Assert.False(Workspace.IsBackdropEditor(b));              // the top is not its own backdrop

        // A parent with no frame for its child breaks the chain there: only what is above it.
        root.Placed = false;
        Workspace.StepNestedForTests();
        Assert.Equal(1, Workspace.BackdropCount);
        Assert.Same(a, Workspace.BackdropEditor(0));
        Assert.False(Workspace.IsBackdropEditor(root));
        Assert.True(Workspace.IsBackdropEditor(a));
        Assert.Equal(new Vector3(a.Time, 0, 2), Workspace.NestedFrame(b).Translation);
    }

    [Fact]
    public void ASeamlessEditorHasNoCrumbStaysInContextAndTabClosesIt()
    {
        var root = Root("kit");
        root.Placed = true;
        Assert.Equal(1, Workspace.CrumbCount);
        var body = NewDocument("body");
        Assert.True(root.OpenNested(body, new NestedContext("parent", "body") { Seamless = true }));
        Workspace.StepNestedForTests();
        var child = (Stub)Workspace.ActiveEditor!;
        Assert.Equal(body, child.Document);
        Assert.True(Workspace.IsSeamless(child));
        Assert.False(Workspace.IsSeamless(root));

        // No crumb of its own: the kit's crumb is the current one, a strip of one (none drawn).
        Assert.Equal(2, Workspace.NestedDepth);
        Assert.Equal(1, Workspace.CrumbCount);
        Assert.Same(root, Workspace.CrumbTop);
        Assert.Equal("kit + body", Workspace.ChainText());
        Assert.True(Workspace.IsInContext(child));
        Assert.True(Workspace.IsBackdropEditor(root));

        // The context toggle doesn't take its parent away (nor tells it).
        Workspace.SetNestedContextShown(false);
        Workspace.StepNestedForTests();
        Assert.Equal(0, child.ContextChanges);
        Assert.True(Workspace.IsInContext(child));
        Assert.Equal(1, Workspace.BackdropCount);
        Workspace.SetNestedContextShown(true);

        // Deeper: a normal nested editor over a seamless one has its crumb; the toggle hides its
        // context as ever; Tab closes it back to the body.
        var item = Open(child, "pauldron", "item");
        Assert.Equal(2, Workspace.CrumbCount);
        Assert.Same(item, Workspace.CrumbTop);
        Assert.Equal("kit + body > pauldron", Workspace.ChainText());
        Assert.False(Workspace.LeaveOneForTests());
        Workspace.StepNestedForTests();
        Assert.Same(child, Workspace.ActiveEditor);

        // Tab (LeaveOne) closes it as any nested editor: back to the kit.
        Assert.False(Workspace.LeaveOneForTests());
        Workspace.StepNestedForTests();
        Assert.Same(root, Workspace.ActiveEditor);
        Assert.Equal(1, Workspace.NestedDepth);
        Assert.Equal(1, Workspace.CrumbCount);
    }

    [Fact]
    public void TheContextToggleShowsTheTopInIsolation()
    {
        var root = Root();
        root.Placed = true;
        root.Offset = new Vector3(3, 0, 0);
        var a = Open(root, "a");
        Workspace.StepNestedForTests();
        Assert.True(Workspace.IsInContext(a));

        Workspace.SetNestedContextShown(false);
        Workspace.StepNestedForTests();
        Assert.Equal(1, a.ContextChanges);
        Assert.False(Workspace.IsInContext(a));
        Assert.Equal(0, Workspace.BackdropCount);
        Assert.False(Workspace.IsBackdropEditor(root));
        Assert.Equal(Matrix4x4.Identity, Workspace.NestedFrame(a));
        Assert.True(root.Backdrops > 0);                          // the parent still advances

        Workspace.SetNestedContextShown(true);
        Workspace.StepNestedForTests();
        Assert.Equal(2, a.ContextChanges);
        Assert.True(Workspace.IsInContext(a));
        Assert.Equal(1, Workspace.BackdropCount);
    }

    [Fact]
    public void AnEditorThatDoesNothingAboutNestingStillNests()
    {
        var root = Root();                                          // Placed false: no frame, no backdrop
        var a = Open(root, "a", "item");
        Assert.Equal(2, Workspace.NestedDepth);
        Assert.False(Workspace.IsInContext(a));
        Assert.Equal(0, Workspace.BackdropCount);
        Assert.Equal(Matrix4x4.Identity, Workspace.NestedFrame(a));
        Assert.Equal("root > a", Workspace.ChainText());

        var none = new FontDocument();                             // no editor: nothing opens
        Assert.False(a.OpenNested(none, new NestedContext("prop", "none")));
    }

    [Fact]
    public void LeavingTheRootDisposesTheWholeChainTopFirst()
    {
        var root = Root();
        var a = Open(root, "a");
        var b = Open(a, "b");
        Workspace.EndChainForTests();
        Assert.True(root.Disposed && a.Disposed && b.Disposed);
        Assert.Equal(0, Workspace.NestedDepth);
        Assert.False(root.Document.IsEditing || a.Document.IsEditing || b.Document.IsEditing);
    }

    [Fact]
    public void AMeshBackdropLeavesOutWhatIsNestedOverIt()
    {
        var prop = new NestedContext(MeshBackdropOmit.PropContext, "staff");
        var effect = new NestedContext(MeshBackdropOmit.EffectContext, "wisp");
        Assert.Equal("staff", MeshBackdropOmit.Prop(prop));
        Assert.Null(MeshBackdropOmit.Prop(effect));
        Assert.True(MeshBackdropOmit.Effect(effect, "wisp"));          // its own effect, nested
        Assert.False(MeshBackdropOmit.Effect(effect, "staff/wisp"));
        Assert.True(MeshBackdropOmit.Effect(prop, "staff/wisp"));      // the prop's effects go with it
        Assert.True(MeshBackdropOmit.Effect(prop, "staff/gem/spark"));
        Assert.False(MeshBackdropOmit.Effect(prop, "staffx/wisp"));
        Assert.False(MeshBackdropOmit.Effect(prop, "wisp"));
        Assert.False(MeshBackdropOmit.Effect(null, "wisp"));
        Assert.False(MeshBackdropOmit.Effect(new NestedContext(MeshBackdropOmit.ItemContext, "wisp"), "wisp"));
    }
}
