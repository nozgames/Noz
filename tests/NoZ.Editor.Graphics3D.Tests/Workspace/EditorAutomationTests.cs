//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An automated run (a script, --open, --screenshot) saves nothing unless it says `save`, and a
//  script stops at its first failed step.
//

using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class EditorAutomationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]      // another test left the manifest to be written: with no project open the save fell over it
    public void AnAutomatedRunSavesOnlyWhenItSaysSave(bool manifestLeftModified)
    {
        AssetManifest.IsModified = manifestLeftModified;
        try
        {
            AssetManifest.IsModified = false;       // nothing for the manifest here
            EditorAutomation.SetAutomated(false);
            Assert.False(EditorAutomation.BlocksSave);              // a person's editor saves as always
            AssetManifest.IsModified = false;                       // another test may have left it; there is no project to write
            EditorAutomation.SetAutomated(true);
            Assert.True(EditorAutomation.BlocksSave);               // quitting, leaving a document: nothing
            EditorAutomation.Save();                                 // the `save` step (nothing open here)
            Assert.True(EditorAutomation.BlocksSave);               // and only for that step
        }
        finally { EditorAutomation.SetAutomated(false); }
    }

    [Fact]
    public void AScriptStopsAtItsFirstFailedStep()
    {
        var ran = new List<string>();
        EditorAutomation.RegisterVerb("probe_ok", a => { ran.Add(string.Join(' ', a)); return null; });
        EditorAutomation.RegisterVerb("probe_fail", a => { ran.Add(string.Join(' ', a)); return "no such field"; });

        EditorAutomation.RunSteps(["# a comment", "probe_ok 1", "", "probe_fail 2", "probe_ok 3", "save", "quit"]);

        Assert.True(EditorAutomation.Failed);
        Assert.Equal(4, EditorAutomation.FailedLine);               // the script's line, comments and blanks counted
        Assert.Equal("no such field", EditorAutomation.Failure);
        Assert.Equal(["probe_ok 1", "probe_fail 2"], ran);         // nothing after it ran: not the click, not the save

        // A step's number that isn't one fails it too (it used to act at 0).
        ran.Clear();
        EditorAutomation.RunSteps(["probe_ok a", "wait soon", "probe_ok b"]);
        Assert.True(EditorAutomation.Failed);
        Assert.Equal(2, EditorAutomation.FailedLine);
        Assert.Contains("'soon' is not a number", EditorAutomation.Failure);
        Assert.Equal(["probe_ok a"], ran);

        // A run that goes through leaves no failure behind.
        EditorAutomation.RunSteps(["probe_ok c", "log fine"]);
        Assert.False(EditorAutomation.Failed);
        Assert.Equal(0, EditorAutomation.FailedLine);
    }

    [Fact]
    public void ALiveCallAnswersEachStepAndAFailureEndsOnlyThatCall()
    {
        var ran = new List<string>();
        EditorAutomation.RegisterVerb("probe_live", a => { ran.Add(a[1]); Log.Info($"probe said {a[1]}"); return a[1] == "bad" ? "it went bad" : null; });
        EditorAutomation.RegisterJsonVerb("probe_json", a => new System.Text.Json.Nodes.JsonObject { ["words"] = a.Length - 1 });
        EditorAutomation.RegisterJsonVerb("probe_throws", _ => throw new InvalidOperationException("no document open"));

        var answer = EditorAutomation.RunLiveSteps(["# a comment", "probe_live a", "probe_json x y", "probe_live bad", "probe_live never"]);
        Assert.False(answer["ok"]!.GetValue<bool>());
        Assert.Equal(2, answer["failedAt"]!.GetValue<int>());              // a step of the call, comments not counted
        Assert.Equal("probe_live bad: it went bad", answer["error"]!.GetValue<string>());
        Assert.Equal(1, answer["skipped"]!.GetValue<int>());
        var steps = answer["steps"]!.AsArray();
        Assert.Equal(["probe said a"], steps[0]!["log"]!.AsArray().Select(l => l!.GetValue<string>()));
        Assert.Equal(2, steps[1]!["result"]!["words"]!.GetValue<int>());
        Assert.Equal(["a", "bad"], ran);
        // Nothing latched: the script's failure state is untouched, and the next call runs.
        Assert.False(EditorAutomation.Failed);
        var next = EditorAutomation.RunLiveSteps(["probe_live c"]);
        Assert.True(next["ok"]!.GetValue<bool>());
        Assert.Equal(["a", "bad", "c"], ran);

        // A JSON verb that throws fails its step with the message; a step that throws (a number
        // that is not one) fails the call the same way.
        var thrown = EditorAutomation.RunLiveSteps(["probe_throws"]);
        Assert.Equal("probe_throws: no document open", thrown["error"]!.GetValue<string>());
        var bad = EditorAutomation.RunLiveSteps(["frames soon", "probe_live never"]);
        Assert.Contains("'soon' is not a number", bad["error"]!.GetValue<string>());
        Assert.Equal(["a", "bad", "c"], ran);
    }
}
