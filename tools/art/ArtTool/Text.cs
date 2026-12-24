//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;

namespace NoZ.Art;

internal static class Text
{
    public static bool Number(string text, out float value) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
