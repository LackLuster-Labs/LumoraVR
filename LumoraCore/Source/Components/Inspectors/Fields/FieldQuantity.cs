// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components;

// Resolve QuantityAttribute once per declaring member through its worker; editors store no copy. Invalid unit/kind pairs are ignored.
public sealed class FieldQuantity
{
    private const int TipUnits = 5;

    private static readonly LocaleText TipText = LocaleText.Keyed("FieldQuantity.Tip", "Units work too: {0}");
    private static readonly LocaleText HintText = LocaleText.Keyed("FieldQuantity.Hint", "try a value like {0}");

    private static readonly ConcurrentDictionary<MemberInfo, FieldQuantity?> ByMember = new();

    private readonly ScriptUnit[] _units;
    private readonly ScriptUnit _stored;
    private readonly ScriptUnit? _shown;
    private readonly string? _shownAs;
    private readonly ScriptUnit? _imperial;
    private readonly string? _imperialAs;
    private readonly bool _hasImperial;
    private readonly string? _format;

    private FieldQuantity(ScriptUnit[] units, ScriptUnit stored, ScriptUnit? shown, string? shownAs, ScriptUnit? imperial,
        string? imperialAs, string? format)
    {
        _units = units;
        _stored = stored;
        _shown = shown;
        _shownAs = shownAs;
        _imperial = imperial;
        _imperialAs = imperialAs;
        _hasImperial = imperial != null || Array.Exists(units, u => u.Imperial);
        _format = string.IsNullOrWhiteSpace(format) ? null : format.Trim();
    }

    public ScriptUnit StoredUnit => _stored;

    public static FieldQuantity? Of(IField? field) => DeclaringMember(field) is { } member ? Of(member) : null;

    public static FieldQuantity? Of(MemberInfo member)
        => ByMember.GetOrAdd(member, static m => m.GetCustomAttribute<QuantityAttribute>() is { } attribute ? From(attribute) : null);

    public static FieldQuantity? From(QuantityAttribute attribute)
    {
        if (attribute.Kind == null || !typeof(IScriptQuantityKind).IsAssignableFrom(attribute.Kind)
            || attribute.Kind.GetProperty("Units", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not ScriptUnit[] { Length: > 0 } units)
            return null;
        var stored = string.IsNullOrWhiteSpace(attribute.Stored) ? units[0] : ScriptQuantities.FindUnit(units, attribute.Stored);
        if (stored == null || !TryUnit(units, attribute.Unit, out var shown, out var shownAs)
            || !TryUnit(units, attribute.Imperial, out var imperial, out var imperialAs))
            return null;
        if (!IsNumberFormat(attribute.Format))
            return null;
        return new FieldQuantity(units, stored, shown, shownAs, imperial, imperialAs, attribute.Format);
    }

    // single = the field holds a float so show the shortest number that keeps float precision in the shown unit, 0.05
    // m reads 5 cm not float noise
    public string Show(double stored, bool single = false)
    {
        double value = _stored.ToBase(stored);
        ScriptUnit unit;
        string? shownAs;
        if (EngineSettings.ImperialUnits && _hasImperial)
        {
            unit = _imperial ?? ScriptQuantities.AutoUnit(_units, value, true);
            shownAs = _imperial != null ? _imperialAs : null;
        }
        else
        {
            unit = _shown ?? ScriptQuantities.AutoUnit(_units, value);
            shownAs = _shown != null ? _shownAs : null;
        }
        if (_format != null)
            return ScriptQuantities.Format(value, unit, -1, _format, false, shownAs);
        double inUnit = unit.FromBase(value);
        string number = single
            ? ShortestSingle(inUnit, unit, stored)
            : inUnit.ToString("G15", CultureInfo.InvariantCulture);
        // format with the unit's spacing and sign rules, then drop the number in at the placeholder
        return ScriptQuantities.Format(value, unit, -1, "'#'", false, shownAs).Replace("-#", "#").Replace("#", number);
    }

    // the fewest decimals in the shown unit that read back as the very float the field holds
    // the float nearest the shown number has its own noise, fucking floats, 0.3 m read 30.000002 cm, 0.6 m 60.000004
    // cm, 0.15 m 15.000001 cm -xlinka
    private const int MostPlaces = 12;
    private const double PlainBelow = 1e15;

    private string ShortestSingle(double inUnit, ScriptUnit unit, double stored)
    {
        float held = (float)stored;
        if (double.IsFinite(inUnit) && System.Math.Abs(inUnit) < PlainBelow)
        {
            for (int places = 0; places <= MostPlaces; places++)
            {
                string text = inUnit.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                double typed = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
                if ((float)StoredFrom(typed, unit) == held)
                    return text;
            }
        }
        return ((float)inUnit).ToString("R", CultureInfo.InvariantCulture);
    }

    // text with units to the stored number, a bare number is in the stored unit
    // 15 digits so 60 deg into a degree field stays 60 not radians round trip noise
    public bool TryRead(string? text, out double stored)
    {
        stored = 0d;
        if (!ScriptQuantities.TryParse(text, _units, _stored, out double value))
            return false;
        double held = _stored.FromBase(value);
        if (!double.IsFinite(held))
            return false;
        stored = Fifteen(held);
        return true;
    }

    // what typing this number in that unit stores, the same steps TryRead takes
    private double StoredFrom(double inUnit, ScriptUnit unit)
    {
        double held = _stored.FromBase(unit.ToBase(inUnit));
        return double.IsFinite(held) ? Fifteen(held) : held;
    }

    private static double Fifteen(double value) =>
        double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    public string Tip()
    {
        var symbols = new List<string>(TipUnits);
        foreach (var unit in _units)
        {
            if (unit.Symbol.Length > 0 && symbols.Count < TipUnits)
                symbols.Add(unit.Symbol);
        }
        return TipText.WithArgs(string.Join(", ", symbols)).Resolve();
    }

    public string Hint(double stored) => HintText.WithArgs(Show(stored)).Resolve();

    // auto or empty gives null, a name with no unit in this kind fails
    // a symbol or short spelling shows as written (° or °C), a long name shows the symbol
    private static bool TryUnit(ScriptUnit[] units, string? name, out ScriptUnit? unit, out string? shownAs)
    {
        unit = null;
        shownAs = null;
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            return true;
        name = name.Trim();
        unit = ScriptQuantities.FindUnit(units, name);
        if (unit == null)
            return false;
        if (name != unit.Symbol && Array.IndexOf(unit.Aliases, name) >= 0 && !IsWord(name))
            shownAs = name;
        return true;
    }

    private static bool IsWord(string text)
    {
        if (text.Length < 3)
            return false;
        foreach (char c in text)
        {
            if (!char.IsLetter(c) && c != ' ')
                return false;
        }
        return true;
    }

    private static bool IsNumberFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
            return true;
        try
        {
            _ = 1.5d.ToString(format.Trim(), CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // on the field's worker, on the sync object holding it, or the list it's an entry of
    private static MemberInfo? DeclaringMember(IField? field)
    {
        IWorldElement? element = field;
        for (int depth = 0; depth < 8 && element is SyncElement member; depth++)
        {
            switch (member.Parent)
            {
                case Worker worker:
                    int index = worker.IndexOfMember(member);
                    return index >= 0 ? worker.GetSyncMemberFieldInfo(index) : null;
                case ISyncList list:
                    element = list as IWorldElement;
                    continue;
                case SyncElement holder:
                    return HolderField(holder.GetType(), member);
                default:
                    return null;
            }
        }
        return null;
    }

    private static FieldInfo? HolderField(Type holder, SyncElement member)
    {
        for (var type = holder; type != null && type != typeof(object); type = type.BaseType)
        {
            foreach (var info in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (typeof(ISyncMember).IsAssignableFrom(info.FieldType) && ReferenceEquals(info.GetValue(member.Parent), member))
                    return info;
            }
        }
        return null;
    }
}
