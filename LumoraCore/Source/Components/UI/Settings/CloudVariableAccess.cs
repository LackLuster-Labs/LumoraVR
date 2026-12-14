// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// World use adds _unsafe to read/write scopes except anyone. Unmatched scope sets remain -1 and unchanged until a choice is made.
internal static class CloudVariableAccess
{
    public const string Anyone = "anyone";
    public const string GroupPrefix = "G-";
    private const string Unsafe = "_unsafe";

    public sealed record Choice(LocaleText Label, LocaleText Detail, string[] Words);

    private static readonly Choice[] UserRead =
    {
        new("Settings.CloudVars.Read.Own".AsLocale("Each Person Their Own"),
            "Settings.CloudVars.Read.Own.Hint".AsLocale("Everyone reads their own value and nobody else's"), new[] { "variable_owner" }),
        new("Settings.CloudVars.Read.OwnAndYou".AsLocale("Each Person and You"),
            "Settings.CloudVars.Read.OwnAndYou.Hint".AsLocale("Everyone reads their own value, and you read all of them"), new[] { "variable_owner", "definition_owner" }),
        new("Settings.CloudVars.Read.Anyone".AsLocale("Anyone"),
            "Settings.CloudVars.Read.Anyone.Hint".AsLocale("Anyone can read every value. Right for something you publish, like a version number"), new[] { Anyone }),
        new("Settings.CloudVars.Read.You".AsLocale("Only You"),
            "Settings.CloudVars.Read.You.Hint".AsLocale("Only you read any value of it"), new[] { "definition_owner" }),
    };

    private static readonly Choice[] UserWrite =
    {
        new("Settings.CloudVars.Write.Own".AsLocale("Each Person Their Own"),
            "Settings.CloudVars.Write.Own.Hint".AsLocale("Everyone changes their own value"), new[] { "variable_owner" }),
        new("Settings.CloudVars.Write.You".AsLocale("Only You"),
            "Settings.CloudVars.Write.You.Hint".AsLocale("Only you, and only your own value"), new[] { "definition_owner_only" }),
        new("Settings.CloudVars.Write.Friends".AsLocale("Friends, Their Own"),
            "Settings.CloudVars.Write.Friends.Hint".AsLocale("People on your friends list change their own value"), new[] { "variable_owner_only_contacts" }),
    };

    private static readonly Choice[] UserList =
    {
        new("Settings.CloudVars.List.You".AsLocale("Only You"),
            "Settings.CloudVars.List.You.Hint".AsLocale("Only you see everyone's values, here in settings"), new[] { "definition_owner" }),
        new("Settings.CloudVars.List.Anyone".AsLocale("Anyone"),
            "Settings.CloudVars.List.Anyone.Hint".AsLocale("Anyone can see the list of every value"), new[] { Anyone }),
    };

    private static readonly Choice[] GroupRead =
    {
        new("Settings.CloudVars.Read.Own".AsLocale("Each Person Their Own"),
            "Settings.CloudVars.Read.GroupOwn.Hint".AsLocale("Each person or group reads their own value and nobody else's"), new[] { "variable_owner" }),
        new("Settings.CloudVars.Read.OwnAndMembers".AsLocale("Each Person and Members"),
            "Settings.CloudVars.Read.OwnAndMembers.Hint".AsLocale("Everyone reads their own value, and the group's members read all of them"), new[] { "variable_owner", "definition_owner" }),
        new("Settings.CloudVars.Read.Anyone".AsLocale("Anyone"),
            "Settings.CloudVars.Read.Anyone.Hint".AsLocale("Anyone can read every value. Right for something you publish, like a version number"), new[] { Anyone }),
        new("Settings.CloudVars.Read.Members".AsLocale("Members Only"),
            "Settings.CloudVars.Read.Members.Hint".AsLocale("Only the group's members read any value of it"), new[] { "definition_owner" }),
    };

    private static readonly Choice[] GroupWrite =
    {
        new("Settings.CloudVars.Write.Own".AsLocale("Each Person Their Own"),
            "Settings.CloudVars.Write.GroupOwn.Hint".AsLocale("Each person or group changes their own value"), new[] { "variable_owner" }),
        new("Settings.CloudVars.Write.Members".AsLocale("Members"),
            "Settings.CloudVars.Write.Members.Hint".AsLocale("Any member of the group changes any value of it"), new[] { "definition_owner" }),
        new("Settings.CloudVars.Write.GroupOnly".AsLocale("The Group's Own"),
            "Settings.CloudVars.Write.GroupOnly.Hint".AsLocale("Only the group's own value, changed by its members"), new[] { "definition_owner_only" }),
    };

    private static readonly Choice[] GroupList =
    {
        new("Settings.CloudVars.List.Members".AsLocale("Members"),
            "Settings.CloudVars.List.Members.Hint".AsLocale("Only the group's members see everyone's values"), new[] { "definition_owner" }),
        new("Settings.CloudVars.List.Anyone".AsLocale("Anyone"),
            "Settings.CloudVars.List.Anyone.Hint".AsLocale("Anyone can see the list of every value"), new[] { Anyone }),
    };

    public static bool IsGroup(string? ownerId) => ownerId != null && ownerId.StartsWith(GroupPrefix, StringComparison.Ordinal);

    public static IReadOnlyList<Choice> Read(bool group) => group ? GroupRead : UserRead;

    public static IReadOnlyList<Choice> Write(bool group) => group ? GroupWrite : UserWrite;

    public static IReadOnlyList<Choice> List(bool group) => group ? GroupList : UserList;

    // new variable defaults, a value per user from any world, listed only for its owner
    public const int DefaultRead = 0, DefaultWrite = 0, DefaultList = 0;

    // the words to store, list words stay plain since theyre only used here in settings
    public static List<string> Words(Choice choice, bool worlds)
    {
        var words = new List<string>(choice.Words.Length);
        foreach (var word in choice.Words)
            words.Add(worlds && word != Anyone ? word + Unsafe : word);
        return words;
    }

    // the choice the words are, ignoring the world form. -1 when theyre none of them
    public static int Find(IReadOnlyList<Choice> choices, IReadOnlyList<string>? words)
    {
        if (words == null || words.Count == 0)
            return -1;
        var bases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in words)
            bases.Add(Base(word));
        for (int i = 0; i < choices.Count; i++)
        {
            if (bases.SetEquals(choices[i].Words))
                return i;
        }
        return -1;
    }

    // the list choice is exact, a world form of a listing word is none of the choices
    public static int FindExact(IReadOnlyList<Choice> choices, IReadOnlyList<string>? words)
    {
        if (words == null || words.Count == 0)
            return -1;
        var set = new HashSet<string>(words, StringComparer.Ordinal);
        for (int i = 0; i < choices.Count; i++)
        {
            if (set.SetEquals(choices[i].Words))
                return i;
        }
        return -1;
    }

    // true when every read and write word but anyone has its world form, false when none has, null when mixed
    public static bool? Worlds(IReadOnlyList<string>? read, IReadOnlyList<string>? write)
    {
        bool any = false, plain = false;
        Count(read, ref any, ref plain);
        Count(write, ref any, ref plain);
        if (any && plain)
            return null;
        return any || !plain;
    }

    // the same words with the world form put on or taken off
    public static List<string> WithWorlds(IReadOnlyList<string>? words, bool worlds)
    {
        var result = new List<string>();
        if (words == null)
            return result;
        foreach (var word in words)
        {
            string next = word == Anyone ? word : worlds ? Base(word) + Unsafe : Base(word);
            if (!result.Contains(next))
                result.Add(next);
        }
        return result;
    }

    public static string Base(string word)
        => word.EndsWith(Unsafe, StringComparison.Ordinal) ? word[..^Unsafe.Length] : word;

    private static void Count(IReadOnlyList<string>? words, ref bool any, ref bool plain)
    {
        if (words == null)
            return;
        foreach (var word in words)
        {
            if (word == Anyone)
                continue;
            if (word.EndsWith(Unsafe, StringComparison.Ordinal))
                any = true;
            else
                plain = true;
        }
    }
}
