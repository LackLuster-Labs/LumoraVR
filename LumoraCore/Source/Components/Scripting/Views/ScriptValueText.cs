// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

public static class ScriptValueText
{
    private const int ReadoutLength = 60;

    // chars of list/dictionary items before it falls back to the count
    private const int ReadoutItemsLength = 40;

    // Display text is the values contents, never its class name
    public static string Readout(object? value) => value switch
    {
        null => "null",
        bool flag => flag ? "true" : "false",
        float single => single.ToString("0.###", CultureInfo.InvariantCulture),
        double precise => precise.ToString("0.#####", CultureInfo.InvariantCulture),
        string text => Clip(text),
        ScriptJson json => ScriptJsonWriter.Preview(json, ReadoutLength),
        Slot slot => slot.IsDestroyed ? Gone : string.IsNullOrEmpty(slot.Name.Value) ? "Loom.Value.Slot".AsLocale("(slot)").Resolve() : slot.Name.Value,
        User user => user.IsDestroyed ? Gone : user.UserName.Value ?? "Loom.Value.User".AsLocale("(user)").Resolve(),
        Component component => component.IsDestroyed ? Gone : Clip(OwnText(component) ?? NameOf(component)),
        ISyncRef reference => reference.Target is { } target ? Clip(NameOf(target)) : "null",
        ScriptCollection collection => Clip(CollectionText(collection)),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Plain(value),
    };

    private static string Gone => "Loom.Value.Gone".AsLocale("(gone)").Resolve();

    private static string Clip(string text)
        => text.Length > ReadoutLength ? text[..(ReadoutLength - 3)] + "..." : text;

    // null when ToString only gives the class name
    private static string? OwnText(object value)
    {
        var text = value.ToString();
        return string.IsNullOrEmpty(text) || text == value.GetType().ToString() ? null : text;
    }

    private static string Plain(object value)
    {
        var type = value.GetType();
        if (OwnText(value) is { } text)
            return type.IsValueType ? text : Clip(text);
        if (ScriptTypes.TryGet(type, out var known))
            return ScriptTextForm.Has(known) ? ScriptTextForm.Format(known, value) : known.Name;
        return ComponentLibrary.DisplayName(type);
    }

    private static string CollectionText(ScriptCollection collection)
    {
        var text = new StringBuilder();
        int shown = 0;
        if (collection is IScriptBoxedDictionary dictionary)
        {
            text.Append('{');
            foreach (var (key, value) in dictionary.BoxedEntries())
            {
                if (text.Length >= ReadoutItemsLength)
                    break;
                text.Append(shown++ > 0 ? ", " : string.Empty).Append(Inside(key)).Append(": ").Append(Inside(value));
            }
            return Closed(text, '}', shown, collection.Count);
        }
        text.Append('[');
        if (collection is IScriptBoxedList list)
        {
            foreach (var item in list.BoxedItems())
            {
                if (text.Length >= ReadoutItemsLength)
                    break;
                text.Append(shown++ > 0 ? ", " : string.Empty).Append(Inside(item));
            }
        }
        return Closed(text, ']', shown, collection.Count);
    }

    private static string Closed(StringBuilder text, char close, int shown, int count)
    {
        if (shown == count)
            return text.Append(close).ToString();
        return text.Append(shown > 0 ? ", ..." : "...").Append(close).Append(' ')
            .Append("Loom.Value.Items".AsLocale("{0, plural, one {# item} other {# items}}", count).Resolve()).ToString();
    }

    private static string Inside(object? value) => value is string text ? $"\"{Clip(text)}\"" : Readout(value);

    public static string Display(ScriptGraphValue? entry)
    {
        if (entry == null)
            return string.Empty;
        if (!entry.Reference.Value.IsNull)
            return entry.Reference.Target is { } target ? NameOf(target) : Gone;
        if (string.IsNullOrEmpty(entry.Json.Value))
            return string.Empty;
        try
        {
            return Display(GraphValue.ParseJson(entry.Json.Value));
        }
        catch (GraphFormatException)
        {
            return entry.Json.Value;
        }
    }

    public static string Display(GraphValue value) => value.Kind switch
    {
        GraphValueKind.Bool => value.Bool ? "true" : "false",
        GraphValueKind.Number => value.Number.ToString("R", CultureInfo.InvariantCulture),
        GraphValueKind.String => value.String ?? string.Empty,
        GraphValueKind.Numbers => string.Join(", ", Array.ConvertAll(value.Numbers, n => n.ToString("R", CultureInfo.InvariantCulture))),
        GraphValueKind.Binding => "Loom.Value.Binding".AsLocale("binding {0}", value.Binding).Resolve(),
        _ => string.Empty,
    };

    public static string NameOf(IWorldElement element) => element switch
    {
        Slot slot => slot.Name.Value ?? "slot",
        User user => user.UserName.Value ?? "user",
        Component component => string.IsNullOrEmpty(component.Slot?.Name.Value)
            ? ComponentLibrary.DisplayName(component.GetType())
            : $"{component.Slot.Name.Value}.{ComponentLibrary.DisplayName(component.GetType())}",
        Assets.ShaderUniformParam property when property.Parent is SyncElement { Parent: Component material }
            => $"{material.Slot?.Name.Value}.{property.Name.Value}",
        SyncElement member when member.Parent is Slot owner => $"{owner.Name.Value}.{((ISyncMember)member).Name}",
        SyncElement member when member.Parent is Component owner => $"{owner.Slot?.Name.Value}.{((ISyncMember)member).Name}",
        _ => element.GetType().Name,
    };

    // false for object types, those arrive by drop. big integers are typed as digits
    public static bool IsTyped(ScriptType type)
        => type.Kind != ScriptTypeKind.Handle || type == ScriptTypes.String || type.ClrType == typeof(ScriptBigInt);

    public static bool TryParse(string text, ScriptType type, out GraphValue value, out string? error)
        => TryParse(text, type, 0d, out value, out error);

    public static bool IsNumber(ScriptType type)
        => type.Kind is ScriptTypeKind.Int or ScriptTypeKind.Long or ScriptTypeKind.Float or ScriptTypeKind.Double;

    public static bool TryParse(string text, ScriptType type, double current, out GraphValue value, out string? error)
    {
        value = GraphValue.Null;
        error = null;
        // strings taken as is, every other type trims spaces
        string raw = text ?? string.Empty;
        text = raw.Trim();
        switch (type.Kind)
        {
            case ScriptTypeKind.Bool:
                if (text is "true" or "1" or "yes" or "on")
                    value = GraphValue.Of(true);
                else if (text is "false" or "0" or "no" or "off")
                    value = GraphValue.Of(false);
                else
                    error = "Loom.Value.Hint.Bool".AsLocale("true or false").Resolve();
                return error == null;

            case ScriptTypeKind.Int:
            case ScriptTypeKind.Long:
            case ScriptTypeKind.Float:
            case ScriptTypeKind.Double:
                {
                    var result = Helio.UI.FieldMath.Evaluate(text, current);
                    if (!result.Ok)
                    {
                        error = NumberHint;
                        return false;
                    }
                    double number = result.Value;
                    if (type.Kind == ScriptTypeKind.Int)
                        number = System.Math.Clamp(System.Math.Round(number, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
                    else if (type.Kind == ScriptTypeKind.Long)
                        number = System.Math.Clamp(System.Math.Round(number, MidpointRounding.AwayFromZero), long.MinValue, long.MaxValue);
                    value = GraphValue.Of(number);
                    return true;
                }

            case ScriptTypeKind.Vector:
                {
                    if (!ScriptTextForm.TryParse(type, text, out var boxed))
                    {
                        error = VectorHint(type);
                        return false;
                    }
                    var numbers = ScriptTextForm.Numbers(type, boxed);
                    if (Array.Exists(numbers, n => !double.IsFinite(n)))
                    {
                        error = VectorHint(type);
                        return false;
                    }
                    value = GraphValue.Of(numbers);
                    return true;
                }

            case ScriptTypeKind.Coded:
                if (!type.Codec!.TryParse(text, out var decoded) || decoded == null)
                {
                    error = CodedHint(type);
                    return false;
                }
                value = type.Codec.ToGraph(decoded);
                return true;
        }

        if (type == ScriptTypes.String)
        {
            value = GraphValue.Of(raw);
            return true;
        }
        if (type.ClrType == typeof(ScriptBigInt))
        {
            if (ScriptBigInt.TryParse(text, out var number))
            {
                value = GraphValue.Of(number.ToString());
                return true;
            }
            error = "Loom.Value.Hint.BigInt".AsLocale("a whole number, or hex after 0x").Resolve();
            return false;
        }
        error = "Loom.Value.Hint.Drop".AsLocale("drop an object here").Resolve();
        return false;
    }

    private static string NumberHint => "Loom.Value.Hint.Number".AsLocale("a number").Resolve();

    private static string VectorHint(ScriptType type)
    {
        if (type.Name.StartsWith("bool", StringComparison.Ordinal))
            return "Loom.Value.Hint.Bools".AsLocale("{0} of true or false", type.LaneCount).Resolve();
        if (type.Name.StartsWith("int", StringComparison.Ordinal))
            return "Loom.Value.Hint.Ints".AsLocale("{0} whole numbers", type.LaneCount).Resolve();
        return "Loom.Value.Hint.Numbers".AsLocale("{0} numbers", type.LaneCount).Resolve();
    }

    private static string CodedHint(ScriptType type)
    {
        if (type.ClrType.IsEnum)
        {
            var names = Enum.GetNames(type.ClrType);
            return names.Length <= 6
                ? "Loom.Value.Hint.OneOf".AsLocale("one of {0}", string.Join(", ", names)).Resolve()
                : "Loom.Value.Hint.OneOfMore".AsLocale("one of {0}, ...", string.Join(", ", names[..6])).Resolve();
        }
        return type.Name switch
        {
            "datetime" => "Loom.Value.Hint.Date".AsLocale("a date like 2026-09-28 or 2026-09-28T14:30:00Z").Resolve(),
            "timespan" => "Loom.Value.Hint.Time".AsLocale("a time like 1:30:00, 90s or 2h").Resolve(),
            "guid" => "Loom.Value.Hint.Guid".AsLocale("a guid like 0f8fad5b-d9cb-469f-a165-70867728950e").Resolve(),
            "char" => "Loom.Value.Hint.Char".AsLocale("one character, or space, tab, \\n, U+00E9").Resolve(),
            "half" => NumberHint,
            "byte" or "sbyte" or "short" or "ushort" or "uint" or "ulong"
                => "Loom.Value.Hint.Fits".AsLocale("a whole number that fits a {0}", type.Name).Resolve(),
            _ => "Loom.Value.Hint.Amount".AsLocale("an amount like {0}", AmountLike(QuantityUnits(type))).Resolve(),
        };
    }

    private static string AmountLike(ScriptUnit[] units)
    {
        var unit = Array.Find(units, u => u.Symbol.Length > 0) ?? units[0];
        return ScriptQuantities.Format(unit.ToBase(1.5d), unit, -1, null, false);
    }

    private static ScriptUnit[] QuantityUnits(ScriptType type)
        => type.ClrType.GetProperty("Units")?.GetValue(null) as ScriptUnit[] ?? new[] { new ScriptUnit("", 1d) };
}
