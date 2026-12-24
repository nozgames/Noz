//
//  What the tool knows of a game (Project.cs): read from art.cfg beside editor.cfg, and without one
//  every command that needs an entry says which.
//

using System.Numerics;
using Xunit;

namespace MeshConvert.Tests;

public class ProjectTests
{
    private static Project Load(string text)
    {
        var path = TestPaths.Scratch(Project.FileName);
        File.WriteAllText(path, text);
        return Project.Load(Path.GetDirectoryName(path)!);
    }

    [Fact]
    public void ACharacterAndAGunAreReadWithTheirDefaults()
    {
        var project = Load("""
            [character npc.captain]
            model = assets/character/captain.mesh
            height = 1.7
            scale = 1.1
            weapon = axe assets/prop/axe.mesh RightHand 0 0.1 0
            turns = turn_left 90, turn_right -90

            [gun rifle]
            optic = 0 0.1 0 0 0.1 0.2
            hidden = Sleeve
            hidden reload = Magazine
            hold _empty = shell LeftHand

            [arms]
            converge = 20
            """);
        var captain = project.ById("npc.captain")!;
        Assert.Equal(("captain", 1.7f * 1.1f, true, false), (captain.Name, captain.DrawnHeight, captain.Weighed, captain.Player));
        Assert.Equal(new ProjectWeapon("axe", "assets/prop/axe.mesh", "RightHand", new Vector3(0, 0.1f, 0)), captain.Weapon);
        Assert.Equal(-90, captain.Turns["turn_right"]);
        Assert.Same(captain, project.Of("D:/drafts/captain.mesh"));
        Assert.Null(project.Of("other.mesh"));

        var rifle = project.Gun("rifle");
        Assert.Equal(new Vector3(0, 0.1f, 0.2f), rifle.Optic!.Value.Front);
        Assert.Equal([("reload", "Magazine"), ("", "Sleeve")], rifle.Hidden);
        Assert.Equal([("_empty", "shell", "LeftHand")], rifle.Holds);
        Assert.Equal((20, 20), (project.Converge("rifle"), project.Converge("none")));
    }

    [Fact]
    public void AMissingOrWrongEntryIsNamedWithItsFile()
    {
        var none = Project.Load(Path.GetDirectoryName(TestPaths.Scratch("x"))!);
        Assert.Empty(none.Characters);
        Assert.Null(none.PaletteRows);
        var missing = Assert.Throws<ArgumentException>(() => none.Arms("rig arms")).Message;
        Assert.Contains("no art.cfg in " + none.Root, missing);
        Assert.Contains("`arms = ...` under [paths]", missing);
        Assert.Contains("says none", Assert.Throws<ArgumentException>(() => Load("[paths]\nicons = ui\n").Arms("rig arms")).Message);

        Assert.Contains("[character a] model", Assert.Throws<ArgumentException>(() => Load("[character a]\nheight = 2\n")).Message);
        Assert.Contains("[character a] height: tall is not a number", Assert.Throws<ArgumentException>(() => Load("[character a]\nmodel = a.mesh\nheight = tall\n")).Message);
        Assert.Contains("[gun a] optic", Assert.Throws<ArgumentException>(() => Load("[gun a]\noptic = 1 2 3\n")).Message);
    }
}
