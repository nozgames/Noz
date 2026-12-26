//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .meta or a settings file saved again unchanged is the file it was (PropertySet).
//

using System.Globalization;
using System.Numerics;
using Xunit;

namespace NoZ.Engine.Tests;

public class PropertySetTests
{
    [Fact]
    public void ANumberThatIsThereKeepsItsText()
    {
        var props = PropertySet.Load("[a]\nplace = (0.5,6.5)\nsize = 2\nat = (1,2,3)\n")!;
        props.SetVec2("a", "place", new Vector2(0.5f, 6.5f));
        props.SetFloat("a", "size", 2f);
        props.SetVec3("a", "at", new Vector3(1f, 2f, 3f));
        Assert.Equal(("(0.5,6.5)", "2", "(1,2,3)"), (props.GetString("a", "place", ""), props.GetString("a", "size", ""), props.GetString("a", "at", "")));

        props.SetVec2("a", "place", new Vector2(0.5f, 6.75f));
        props.SetFloat("a", "size", 2.001f);
        props.SetFloat("a", "new", 0f);
        Assert.Equal(new Vector2(0.5f, 6.75f), props.GetVector2("a", "place", default));
        Assert.Equal(2.001f, props.GetFloat("a", "size", 0f), 5);
        Assert.Equal(0f, props.GetFloat("a", "new", 1f));
    }

    // A PC that writes a comma in its numbers, and a minus of its own, reads and writes the same file.
    [Fact]
    public void ThePCsLanguageChangesNothing()
    {
        var before = CultureInfo.CurrentCulture;
        var other = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        (other.NumberFormat.NumberDecimalSeparator, other.NumberFormat.NumberGroupSeparator, other.NumberFormat.NegativeSign) = (",", ".", "\u2212");
        try
        {
            CultureInfo.CurrentCulture = other;
            var props = PropertySet.Load("[a]\nsize = 1.5\nat = (0.25,-2.5,3)\n")!;
            Assert.Equal(1.5f, props.GetFloat("a", "size", 0f));
            Assert.Equal(new Vector3(0.25f, -2.5f, 3f), props.GetVector3("a", "at", default));

            props.SetFloat("a", "size", -2.25f);
            props.SetVec2("a", "place", new Vector2(0.5f, -6.5f));
            props.SetInt("a", "count", -7);
            props.SetLong("a", "long", -8);
            var again = PropertySet.Load(props.SaveToString())!;
            Assert.Equal((-2.25f, new Vector2(0.5f, -6.5f), -7, -8L), (again.GetFloat("a", "size", 0f), again.GetVector2("a", "place", default), again.GetInt("a", "count", 0), again.GetLong("a", "long", 0)));
            Assert.Equal("-2.250000", again.GetString("a", "size", ""));
            Assert.Equal(new Vector2Double(0.5, -1.5), Vector2Double.Parse(new Vector2Double(0.5, -1.5).ToString()));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void AFileThatSaysTheSameIsNotWritten()
    {
        var path = Path.Combine(Path.GetTempPath(), $"noz-props-{Guid.NewGuid():N}.meta");
        const string Text = "[editor]\r\nposition = (0.5,6.5)\r\n\r\nexport = true\r\n";
        try
        {
            File.WriteAllText(path, Text);
            var props = PropertySet.LoadFile(path)!;
            props.SetVec2("editor", "position", new Vector2(0.5f, 6.5f));
            props.SetBool("editor", "export", true);
            Assert.False(props.SaveIfChanged(path));
            Assert.Equal(Text, File.ReadAllText(path));

            props.SetBool("editor", "export", false);
            Assert.True(props.SaveIfChanged(path));
            Assert.False(PropertySet.LoadFile(path)!.GetBool("editor", "export", true));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ALineThatBeginsWithAHashIsACommentAndAColourAValue()
    {
        var props = PropertySet.Load("# the game's own\n[camera]\n# from above\n  # [other]\nmatch = pitch 64\n#[off]\n[vfx]\nground = #7FA05A\nname = a # b\n")!;
        Assert.Equal(["camera", "vfx"], props.GetGroups());
        Assert.Equal(["match"], props.GetKeys("camera"));
        Assert.Equal("#7FA05A", props.GetString("vfx", "ground", ""));
        Assert.Equal("a # b", props.GetString("vfx", "name", ""));
    }
}
