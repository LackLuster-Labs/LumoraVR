// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Input;

public enum HeightTextResult
{
    Empty,
    Unreadable,
    OutOfRange,
    Good,
}

// standing height, metres everywhere, derived from eye height, shown and typed in either unit
public static class BodyHeight
{
    // eye height as a fraction of standing height
    public const float EyeShare = 0.936f;
    public const float MetresPerInch = 0.0254f;
    private const float MetresPerFoot = MetresPerInch * 12f;
    private const int MaxParts = 2;

    // metres, past this it isn't the default height anymore
    private const float DefaultReach = 0.005f;

    public static float FromEyes(float eyes) => SettingsCatalog.UserHeight.Clamp(eyes / EyeShare);

    public static bool IsDefault(float metres) => MathF.Abs(metres - InputInterface.DEFAULT_USER_HEIGHT) < DefaultReach;

    public static string Metric(float metres) => $"{metres:0.00} m";

    // round to whole inches before splitting so 1.80 m reads 5 ft 11 in, never 5 ft 12 in
    public static string Imperial(float metres)
    {
        int inches = (int)MathF.Round(metres / MetresPerInch);
        return $"{inches / 12} ft {inches % 12} in";
    }

    public static string Describe(float metres) => EngineSettings.ImperialUnits ? Imperial(metres) : Metric(metres);

    public static string DescribeOther(float metres) => EngineSettings.ImperialUnits ? Metric(metres) : Imperial(metres);

    public static float Step => EngineSettings.ImperialUnits ? MetresPerInch : SettingsCatalog.UserHeight.Step;

    public static float Snap(float metres)
        => SettingsCatalog.UserHeight.Clamp(MathF.Round(metres / Step) * Step);

    // accepts 1.75, 1,75, 1.75 m, 175, 175 cm, 1 m 75, 5'9, 5'9", 5 ft 9 in, 5 ft, 69 in, 5 9, 5.75
    // bare number under 3 = metres, under 9 = feet, above that cm, inches under 100 while imperial is on
    // out of range is refused not clamped, a typo mustnt become a size
    public static HeightTextResult Read(string? text, out float metres)
    {
        metres = 0f;
        string value = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0)
            return HeightTextResult.Empty;
        if (!Split(value, out var parts) || !Combine(parts, out float read))
            return HeightTextResult.Unreadable;
        var range = SettingsCatalog.UserHeight;
        if (!float.IsFinite(read) || read < range.Min || read > range.Max)
            return HeightTextResult.OutOfRange;
        metres = read;
        return HeightTextResult.Good;
    }

    private static bool Split(string text, out List<(float Number, string Unit)> parts)
    {
        parts = new List<(float, string)>(MaxParts);
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            if (i >= text.Length)
                break;
            int start = i;
            while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.' || text[i] == ','))
                i++;
            if (i == start)
                return false;
            string digits = text.Substring(start, i - start).Replace(',', '.');
            if (!float.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float number))
                return false;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            start = i;
            while (i < text.Length && !char.IsAsciiDigit(text[i]) && !char.IsWhiteSpace(text[i]))
                i++;
            if (parts.Count == MaxParts)
                return false;
            parts.Add((number, text.Substring(start, i - start)));
        }
        return parts.Count > 0;
    }

    private enum Unit { None, Metres, Centimetres, Feet, Inches, Unknown }

    private static Unit UnitOf(string name) => name switch
    {
        "" => Unit.None,
        "m" or "meter" or "metre" or "meters" or "metres" => Unit.Metres,
        "cm" or "cm." or "centimeter" or "centimetre" or "centimeters" or "centimetres" or "zentimeter" => Unit.Centimetres,
        "'" or "’" or "′" or "ft" or "ft." or "foot" or "feet" or "fuß" or "fuss" => Unit.Feet,
        "\"" or "”" or "″" or "''" or "in" or "in." or "inch" or "inches" or "zoll" => Unit.Inches,
        _ => Unit.Unknown,
    };

    private static bool Combine(List<(float Number, string Unit)> parts, out float metres)
    {
        metres = 0f;
        var first = UnitOf(parts[0].Unit);
        float a = parts[0].Number;
        if (parts.Count == 1)
        {
            switch (first)
            {
                case Unit.None: metres = Bare(a); return true;
                case Unit.Metres: metres = a; return true;
                case Unit.Centimetres: metres = a / 100f; return true;
                case Unit.Feet: metres = a * MetresPerFoot; return true;
                case Unit.Inches: metres = a * MetresPerInch; return true;
                default: return false;
            }
        }

        var second = UnitOf(parts[1].Unit);
        float b = parts[1].Number;
        // 5 9 and 1 75 must be whole numbers, nobody means 5 feet 9.5 without units
        bool wholeFirst = first != Unit.None || a == MathF.Floor(a);
        switch (first)
        {
            case Unit.Feet or Unit.None when wholeFirst && b < 12f && a >= 3f && a < 9f
                && second is Unit.Inches or Unit.None:
                metres = a * MetresPerFoot + b * MetresPerInch;
                return true;
            case Unit.Metres or Unit.None when wholeFirst && a < 3f && b < 100f
                && second is Unit.Centimetres or Unit.None:
                metres = a + b / 100f;
                return true;
            default:
                return false;
        }
    }

    private static float Bare(float number)
    {
        if (number < 3f)
            return number;
        if (number < 9f)
            return number * MetresPerFoot;
        return EngineSettings.ImperialUnits && number < 100f ? number * MetresPerInch : number / 100f;
    }
}
