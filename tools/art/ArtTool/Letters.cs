//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Words on a picture: a 5 x 7 pixel face of its own, so that no font is needed.
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

internal static class Letters
{
    public const int Wide = 6, High = 8;                // a letter's place, the gaps in it

    // ' ' to '~', five columns each, the lowest bit on top.
    private static readonly byte[] Columns = Convert.FromHexString(
        "0000000000" + "00005F0000" + "0007000700" + "147F147F14" + "242A7F2A12" + "2313086462" + "3649552250" + "0005030000" +
        "001C224100" + "0041221C00" + "14083E0814" + "08083E0808" + "0050300000" + "0808080808" + "0060600000" + "2010080402" +
        "3E5149453E" + "00427F4000" + "4261514946" + "2141454B31" + "1814127F10" + "2745454539" + "3C4A494930" + "0171090503" +
        "3649494936" + "064949291E" + "0036360000" + "0056360000" + "0814224100" + "1414141414" + "0041221408" + "0201510906" +
        "324979413E" + "7E1111117E" + "7F49494936" + "3E41414122" + "7F4141221C" + "7F49494941" + "7F09090901" + "3E4149497A" +
        "7F0808087F" + "00417F4100" + "2040413F01" + "7F08142241" + "7F40404040" + "7F020C027F" + "7F0408107F" + "3E4141413E" +
        "7F09090906" + "3E4151215E" + "7F09192946" + "4649494931" + "01017F0101" + "3F4040403F" + "1F2040201F" + "3F4038403F" +
        "6314081463" + "0708700807" + "6151494543" + "007F414100" + "0204081020" + "0041417F00" + "0402010204" + "4040404040" +
        "0001020400" + "2054545478" + "7F48444438" + "3844444420" + "384444487F" + "3854545418" + "087E090102" + "0C5252523E" +
        "7F08040478" + "00447D4000" + "2040443D00" + "7F10284400" + "00417F4000" + "7C04180478" + "7C08040478" + "3844444438" +
        "7C14141408" + "081414187C" + "7C08040408" + "4854545420" + "043F444020" + "3C4040207C" + "1C2040201C" + "3C4030403C" +
        "4428102844" + "0C5050503C" + "4464544C44" + "0008364100" + "00007F0000" + "0041360800" + "0804080408");

    public static int Width(string text, int scale) => text.Length * Wide * scale;

    public static void Draw(Image<Rgba32> image, int x, int y, string text, int scale, Rgba32 ink)
    {
        foreach (var c in text)
        {
            var letter = c is >= ' ' and <= '~' ? c - ' ' : '?' - ' ';
            for (var column = 0; column < 5; column++)
                for (var row = 0; row < 7; row++)
                    if ((Columns[letter * 5 + column] >> row & 1) != 0)
                        Fill(image, x + column * scale, y + row * scale, scale, scale, ink);
            x += Wide * scale;
        }
    }

    public static void Fill(Image<Rgba32> image, int x, int y, int width, int height, Rgba32 ink)
    {
        for (var j = Math.Max(y, 0); j < Math.Min(y + height, image.Height); j++)
            for (var i = Math.Max(x, 0); i < Math.Min(x + width, image.Width); i++)
                image[i, j] = ink;
    }
}
