//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Pictures to an .mp4 by the system's own writer: its size, how long it lasts, its colours; and the one a film call puts beside its page.
//

using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class Mp4Tests(TestGame game) : IClassFixture<TestGame>
{
    // Seconds, and the picture's sides, from the boxes of the file.
    private static (double Seconds, int Width, int Height) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Equal("ftyp", Encoding.ASCII.GetString(bytes, 4, 4));
        int Find(string box) => bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(box)) is >= 0 and var at ? at + 4 : throw new InvalidDataException(box);
        uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));
        var head = Find("mvhd");
        var seconds = bytes[head] == 0 ? U32(head + 16) / (double)U32(head + 12) : BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(head + 24)) / (double)U32(head + 20);
        // The sample table's first entry: its size and name, then what every picture has.
        var entry = Find("stsd") + 8 + 8;
        return (seconds, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(entry + 24)), BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(entry + 26)));
    }

    [Fact]
    public void Each_picture_stands_for_as_many_frames_as_it_is_given()
    {
        using var red = new Image<Rgba32>(160, 120, new Rgba32(220, 30, 30));
        using var blue = new Image<Rgba32>(160, 120, new Rgba32(30, 30, 220));
        var path = Path.Combine(game.Root, "two.mp4");
        if (Mp4.Write(path, 160, 120, 30, [(red, 15), (blue, 30)]) is { Length: > 0 } why) { Assert.False(File.Exists(path)); Assert.Contains("Media", why); return; }
        var (seconds, width, height) = Read(path);
        Assert.Equal((160, 120), (width, height));
        Assert.Equal(1.5, seconds, 1);
    }

    [Fact]
    public void Its_planes_are_those_of_BT_709()
    {
        var bytes = new byte[2 * 2 * 3 / 2];
        void Of(byte r, byte g, byte b, int y, int cb, int cr)
        {
            using var image = new Image<Rgba32>(2, 2, new Rgba32(r, g, b));
            Mp4.Planes(image, 2, 2, bytes);
            foreach (var (its, want) in bytes.Zip([y, y, y, y, cb, cr])) Assert.InRange(its, want - 1, want + 1);
        }
        Of(0, 0, 0, 16, 128, 128);
        Of(255, 255, 255, 235, 128, 128);
        Of(255, 0, 0, 63, 102, 240);
        Of(0, 255, 0, 173, 42, 26);
        Of(0, 0, 255, 32, 240, 118);
    }

    [Fact]
    public void A_film_has_one_beside_its_page_twice_at_full_speed_and_once_at_a_quarter()
    {
        game.Write("assets/filmed.mesh", MotionTests.Figure("    clip wave \"filmed/wave.anim\"\n"));
        game.Write("assets/filmed/wave.anim", MotionTests.Clip("fps=30 end=29", ("RightArm", "r 0 0 0 0; r 10 -90 0 0; r 29 -90 0 0")));
        var answer = game.Call("look", "filmed", "clip=wave", "film=true", "size=120");
        Assert.False(answer.Failed, answer.Text);
        if (Regex.Match(answer.Text, @"^mp4: (.+?\.mp4)", RegexOptions.Multiline) is not { Success: true } said) { Assert.Contains("no mp4: ", answer.Text); return; }
        // Thirty pictures: twice a second, once four, and a third of one that each stands at its end.
        Assert.Equal(7.0, Read(said.Groups[1].Value).Seconds, 1);
        Assert.True(File.Exists(Path.ChangeExtension(said.Groups[1].Value, ".html")));
    }
}
