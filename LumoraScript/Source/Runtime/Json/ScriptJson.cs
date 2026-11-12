// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// Immutable edits share untouched parts. Cap nesting before recursive walks can overflow the process stack. - xlinka
public abstract class ScriptJson : ScriptCollection, IEquatable<ScriptJson>
{
    public const int MaxDepth = 64;

    private int _hash;

    private protected ScriptJson(ScriptCollectionBudget budget) : base(budget)
    {
    }

    public abstract ScriptJsonKind Kind { get; }

    // count of every value inside, itself included
    public abstract long Size { get; }

    // array/object nesting depth, 0 for a plain value
    public abstract int Depth { get; }

    public bool Equals(ScriptJson? other)
        => other is not null && (ReferenceEquals(this, other) || (other.Kind == Kind && other.GetHashCode() == GetHashCode() && Same(other)));

    public override bool Equals(object? obj) => obj is ScriptJson other && Equals(other);

    public override int GetHashCode()
    {
        if (_hash == 0)
        {
            int hash = Hash();
            _hash = hash == 0 ? 1 : hash;
        }
        return _hash;
    }

    // compact JSON cut at 1024 chars, To Text gives the whole thing
    public override string ToString() => ScriptJsonWriter.Preview(this, 1024);

    // Kind already matches here
    private protected abstract bool Same(ScriptJson other);

    private protected abstract int Hash();

    public static string Describe(ScriptJson? json) => json?.Kind switch
    {
        ScriptJsonKind.Object => "an object",
        ScriptJsonKind.Array => "an array",
        ScriptJsonKind.String => "text",
        ScriptJsonKind.Number => "a number",
        ScriptJsonKind.Bool => "true or false",
        ScriptJsonKind.Null => "null",
        _ => "nothing",
    };

    internal static void CheckDepth(int depth)
    {
        if (depth > MaxDepth)
            throw new ScriptJsonTooDeepException($"JSON nests at most {MaxDepth} deep");
    }
}
