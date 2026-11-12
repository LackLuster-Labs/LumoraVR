// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// base = value * Factor + Offset. Offset is only for temperatures
public sealed class ScriptUnit
{
    public string Symbol { get; }
    public double Factor { get; }
    public double Offset { get; }
    public string[] Aliases { get; }

    // written-out unit, singular and plural, "metre", "metres". text reads either
    public string? Name { get; init; }
    public string? Plural { get; init; }

    // one of the steps auto unit picks between like mm, cm, m, km
    public bool Auto { get; init; }

    // same for imperial, in, ft, mi
    public bool Imperial { get; init; }

    // every case of the symbol reads this unit, "FT" is still feet
    // off where case is the meaning, mW isnt MW, b isnt B, Cal is a thousand cal. right mess
    public bool AnyCase { get; init; }

    public ScriptUnit(string symbol, double factor, params string[] aliases)
        : this(symbol, factor, 0d, aliases)
    {
    }

    public ScriptUnit(string symbol, double factor, double offset, params string[] aliases)
    {
        Symbol = symbol;
        Factor = factor;
        Offset = offset;
        Aliases = aliases ?? Array.Empty<string>();
    }

    public double ToBase(double value) => value * Factor + Offset;

    public double FromBase(double value) => (value - Offset) / Factor;

    public bool Names(string text, StringComparison comparison)
    {
        if (string.Equals(Symbol, text, comparison) || string.Equals(Name, text, comparison) || string.Equals(Plural, text, comparison))
            return true;
        foreach (var alias in Aliases)
        {
            if (string.Equals(alias, text, comparison))
                return true;
        }
        return false;
    }

    // other case = words always, a symbol or short alias only with AnyCase
    public bool NamesInAnyCase(string text)
    {
        const StringComparison any = StringComparison.OrdinalIgnoreCase;
        if (string.Equals(Name, text, any) || string.Equals(Plural, text, any) || (AnyCase && string.Equals(Symbol, text, any)))
            return true;
        foreach (var alias in Aliases)
        {
            if ((AnyCase || IsWord(alias)) && string.Equals(alias, text, any))
                return true;
        }
        return false;
    }

    private static bool IsWord(string alias)
    {
        if (alias.Length < 3)
            return false;
        foreach (char c in alias)
        {
            if (!char.IsLetter(c) && c != ' ')
                return false;
        }
        return true;
    }
}
