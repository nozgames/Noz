using System.Text.Json.Nodes;
using Xunit;

namespace MeshConvert.Tests;

// The character judge (README "The character judge"): the folder a fresh judge gets, the key outside it.
public class JudgeTests
{
    private static string Character(string mesh) => TestProject.Character(mesh);

    private static string Folder(string name)
    {
        var folder = TestPaths.Scratch(name);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        if (File.Exists(folder + ".key.json")) File.Delete(folder + ".key.json");
        return folder;
    }

    [Fact]
    public void TheJudgeGetsPicturesAndWordsAndTheKeyStaysOutside()
    {
        var folder = Folder("judge_two");
        var code = Program.Run(["judge", folder, "--versions", $"guard={Character("guard")},captain={Character("captain")}",
            "--clips", "walk", "--words", "foot slides\nfrozen upper body", "--seed", "3", "--frames", "4"]);
        Assert.Equal(0, code);
        foreach (var f in new[] { "look.png", "views.png", "clip_walk.png", "prompt.md" }) Assert.True(File.Exists(Path.Combine(folder, f)), f);
        Assert.Equal(4, Directory.GetFiles(folder).Length);
        var prompt = File.ReadAllText(Path.Combine(folder, "prompt.md"));
        Assert.Contains("- foot slides", prompt);
        Assert.DoesNotContain("guard", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("captain", prompt, StringComparison.OrdinalIgnoreCase);
        var key = JsonNode.Parse(File.ReadAllText(folder + ".key.json"))!;
        var names = new[] { key["versions"]!["A"]!["name"]!.GetValue<string>(), key["versions"]!["B"]!["name"]!.GetValue<string>() };
        Assert.Equal(["captain", "guard"], names.Order());
        Assert.Equal(2, key["clips"]!["walk"]!.AsObject().Count);
    }

    [Fact]
    public void TheWordsAreReadUnderTheirHeadingOfTheProjectsPage()
    {
        var words = Program.DefaultWords();
        Assert.Contains("stacked boxes", words);
        Assert.DoesNotContain("not one of them", words);
    }

    [Fact]
    public void AFolderThatNamesAVersionFails()
    {
        // The words name one of the versions: the judge would know which is which.
        var folder = Folder("judge_leak");
        Assert.Equal(2, Program.Run(["judge", folder, "--versions", $"captain={Character("captain")},other={Character("guard")}",
            "--words", "the captain's pauldron reads as a box", "--seed", "1"]));
    }

    // What somebody accepted (`art ready`) is said to whoever judges it, by the version's letter.
    [Fact]
    public void AReasonForAFaultIsReadByTheJudge()
    {
        var folder = Folder("judge_reasons");
        Directory.CreateDirectory(folder + "_mesh");
        var mesh = Path.Combine(folder + "_mesh", "one.mesh");
        File.WriteAllText(Path.ChangeExtension(mesh, ".ready"), "subject one\naccept rig.Hips size=\"40px\" why=\"The seat of the trousers is one plane\" by=\"Ada\" on=2026-12-25\n");
        var prompt = Judge.CharacterJudge.Prompt(new Judge.JudgeResult { Versions = [("A", new Judge.JudgeVersion("one", mesh))] }, new Judge.JudgeOptions());
        Assert.Contains("- A, rig.Hips: The seat of the trousers is one plane", prompt);
        Assert.Contains("which reasons do the pictures not bear out", prompt);
        Assert.DoesNotContain("Ada", prompt);
        Directory.Delete(folder + "_mesh", true);
    }

    [Fact]
    public void AKeyInsideTheJudgesFolderIsRefused()
    {
        var folder = Folder("judge_key_inside");
        Assert.Equal(2, Program.Run(["judge", folder, "--versions", Character("guard"), "--words", "foot slides", "--key", Path.Combine(folder, "key.json")]));
        Assert.False(Directory.Exists(folder));
    }
}
