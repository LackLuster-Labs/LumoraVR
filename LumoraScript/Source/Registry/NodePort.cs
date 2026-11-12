// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// port names are the C# parameter names with the first letter lowered, so payload property "Presser" and parameter
// "presser" are the same port
public sealed class NodePort
{
    public const int MaxNameLength = 64;

    public string Name { get; }
    public ScriptType Type { get; }
    public object? Default { get; }
    public bool HasDefault { get; }
    public bool IsSetting { get; }
    public bool TellsUnwired { get; }

    // card text for an unwired [TellsUnwired] value input's empty field, null shows its type's name
    public string? Unset { get; }

    // an input an old card under a [FormerName] never had, held at Default. no wire, no value, not on the card -xlinka
    public bool IsFixed { get; }

    // a setting a card placed now gets written, see SettingAttribute.NewCards. null for none
    public object? NewCard { get; init; }

    public NodePort(string name, ScriptType type, object? defaultValue, bool hasDefault, bool isSetting = false, bool tellsUnwired = false,
        string? unset = null, bool isFixed = false)
    {
        Name = name;
        Type = type;
        Default = defaultValue;
        HasDefault = hasDefault;
        IsSetting = isSetting;
        TellsUnwired = tellsUnwired;
        Unset = unset;
        IsFixed = isFixed;
    }

    internal NodePort Renamed(string name) => new(name, Type, Default, HasDefault, IsSetting, TellsUnwired, Unset, IsFixed) { NewCard = NewCard };

    internal NodePort FixedAt(object? value) => new(Name, Type, value, true, IsSetting, TellsUnwired, Unset, isFixed: true);

    public static string NormalizeName(string name)
    {
        if (!IsValidName(name))
            throw new ArgumentException($"'{name}' is not a usable port name");
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || !char.IsAsciiLetter(name[0]))
            return false;
        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                return false;
        }
        return true;
    }

    public override string ToString() => $"{Name}:{Type.Name}";
}
