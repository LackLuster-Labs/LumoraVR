// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Wasm;

namespace Lumora.Script;

// "1.5 m", "30cm" and "5 ft 3 in" all read, a bare number is in the base unit
// units match exactly first. other cases only match whole words and unambiguous symbols, "METRES" and "FT" do, "mW"
// on a power doesnt since it isnt a megawatt -xlinka
public static class ScriptQuantities
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static IEnumerable<(string Name, ScriptValueCodec Codec)> Codecs
    {
        get
        {
            yield return Codec<DistanceKind>();
            yield return Codec<AngleKind>();
            yield return Codec<MassKind>();
            yield return Codec<SpeedKind>();
            yield return Codec<AccelerationKind>();
            yield return Codec<TemperatureKind>();
            yield return Codec<AreaKind>();
            yield return Codec<VolumeKind>();
            yield return Codec<ForceKind>();
            yield return Codec<EnergyKind>();
            yield return Codec<PowerKind>();
            yield return Codec<FrequencyKind>();
            yield return Codec<PressureKind>();
            yield return Codec<DataSizeKind>();
            yield return Codec<TimeKind>();
            yield return Codec<RatioKind>();
            yield return Codec<CurrentKind>();
            yield return Codec<VoltageKind>();
            yield return Codec<ResistanceKind>();
            yield return Codec<DensityKind>();
            yield return Codec<LuminanceKind>();
            yield return Codec<TorqueKind>();
        }
    }

    public static ScriptUnit? FindUnit(ScriptUnit[] units, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return units[0];
        name = name.Trim();
        foreach (var unit in units)
        {
            if (unit.Names(name, StringComparison.Ordinal))
                return unit;
        }
        // two matching units is a guess, a guess gets null
        ScriptUnit? found = null;
        foreach (var unit in units)
        {
            if (!unit.NamesInAnyCase(name))
                continue;
            if (found != null)
                return null;
            found = unit;
        }
        return found;
    }

    // terms add up, each a number and optional unit, like "5 ft 3 in", "-12.5", "1e3 m", "10 nautical miles"
    // a unit runs until whitespace followed by the next number
    public static bool TryParse(string? text, ScriptUnit[] units, out double baseValue)
        => TryParse(text, units, units[0], out baseValue);

    // same, but a number with no unit is taken in bare, not the base unit
    public static bool TryParse(string? text, ScriptUnit[] units, ScriptUnit bare, out double baseValue)
    {
        baseValue = 0d;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        int i = 0;
        int terms = 0;
        while (true)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            if (i >= text.Length)
                break;

            int start = i;
            if (text[i] is '+' or '-')
                i++;
            int digits = i;
            while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.'))
                i++;
            if (i == digits)
                return false;
            if (i < text.Length && text[i] is 'e' or 'E')
            {
                int mark = i++;
                if (i < text.Length && text[i] is '+' or '-')
                    i++;
                int exponent = i;
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                    i++;
                if (i == exponent)
                    i = mark;
            }
            if (!double.TryParse(text[start..i], NumberStyles.Float, Invariant, out double amount) || !double.IsFinite(amount))
                return false;

            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            int unitStart = i;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    int next = i;
                    while (next < text.Length && char.IsWhiteSpace(text[next]))
                        next++;
                    if (next >= text.Length || char.IsAsciiDigit(text[next]) || text[next] is '+' or '-' or '.')
                        break;
                    i = next;
                    continue;
                }
                i++;
            }
            var unit = unitStart == i ? bare : FindUnit(units, text[unitStart..i]);
            if (unit == null)
                return false;
            baseValue += unit.ToBase(amount);
            terms++;
        }
        return terms > 0 && double.IsFinite(baseValue);
    }

    // decimals < 0 writes every digit needed to round-trip
    public static string Format(double baseValue, ScriptUnit[] units, ScriptUnit unit, int decimals)
        => Format(baseValue, unit, decimals, null, false);

    // a number format like "0.00" or "N1" wins over decimals. long names write the unit out, "1 metre", "2.5 metres",
    // where it has one
    public static string Format(double baseValue, ScriptUnit unit, int decimals, string? format, bool longName)
        => Format(baseValue, unit, decimals, format, longName, null);

    // shown replaces the symbol with one of the unit's own spellings, e.g. ° for degrees
    // a unit with no symbol writes the bare number, signs like % or ° sit against it: 25%, 90°
    public static string Format(double baseValue, ScriptUnit unit, int decimals, string? format, bool longName, string? shown)
    {
        double value = unit.FromBase(baseValue);
        string number = string.IsNullOrWhiteSpace(format)
            ? decimals < 0 ? value.ToString("R", Invariant) : value.ToString("F" + Math.Clamp(decimals, 0, 15), Invariant)
            : Number(value, format.Trim());
        string words = longName ? (number is "1" or "-1" ? unit.Name : unit.Plural) ?? unit.Symbol : shown ?? unit.Symbol;
        if (words.Length == 0)
            return number;
        return !longName && IsSign(words) ? number + words : $"{number} {words}";
    }

    private static bool IsSign(string symbol) => symbol is "%" or "‰" or "‱" or "°" or "′" or "″" or "'" or "\"";

    // of the steps marked for it, the largest that leaves a number >= 1, or the smallest if none does
    // base unit for 0, non-finite values and kinds with no steps
    public static ScriptUnit AutoUnit(ScriptUnit[] units, double baseValue)
        => AutoUnit(units, baseValue, false);

    // imperial picks from the imperial steps where the kind has any, 0 there is the step nearest the base unit, ft not in
    public static ScriptUnit AutoUnit(ScriptUnit[] units, double baseValue, bool imperial)
    {
        imperial = imperial && Array.Exists(units, u => u.Imperial);
        if (baseValue == 0d || !double.IsFinite(baseValue))
            return imperial ? NearestBase(units) : units[0];
        ScriptUnit? best = null;
        ScriptUnit? smallest = null;
        foreach (var unit in units)
        {
            if (imperial ? !unit.Imperial : !unit.Auto)
                continue;
            if (smallest == null || unit.Factor < smallest.Factor)
                smallest = unit;
            if (Math.Abs(unit.FromBase(baseValue)) >= 1d && (best == null || unit.Factor > best.Factor))
                best = unit;
        }
        return best ?? smallest ?? units[0];
    }

    private static ScriptUnit NearestBase(ScriptUnit[] units)
    {
        ScriptUnit? nearest = null;
        foreach (var unit in units)
        {
            if (unit.Imperial && (nearest == null || Math.Abs(Math.Log(unit.Factor)) < Math.Abs(Math.Log(nearest.Factor))))
                nearest = unit;
        }
        return nearest ?? units[0];
    }

    // standard format precision past 17 digits is clamped to 17, a double holds no more
    private static string Number(double value, string format)
    {
        bool standard = format.Length > 1 && char.IsAsciiLetter(format[0]);
        if (standard && int.TryParse(format.AsSpan(1), NumberStyles.None, Invariant, out int digits))
            format = format[0] + Math.Min(digits, 17).ToString(Invariant);
        try
        {
            return value.ToString(format, Invariant);
        }
        catch (FormatException)
        {
            var shown = format.Length > 32 ? format[..32] + "..." : format;
            throw new InvalidOperationException($"'{shown}' is not a number format");
        }
    }

    private static (string, ScriptValueCodec) Codec<TKind>() where TKind : IScriptQuantityKind
    {
        var units = TKind.Units;
        var codec = new ScriptScalarCodec<ScriptQuantity<TKind>>(WasmValueType.F64,
            raw => new ScriptQuantity<TKind>(LaneCodec.ToDouble(raw)),
            value => LaneCodec.FromDouble(value.BaseValue),
            (string text, out ScriptQuantity<TKind> value) =>
            {
                bool ok = TryParse(text, units, out double parsed);
                value = new ScriptQuantity<TKind>(parsed);
                return ok;
            },
            value => Format(value.BaseValue, units, units[0], -1),
            value => value.BaseValue);
        return (TKind.Name, codec);
    }
}
