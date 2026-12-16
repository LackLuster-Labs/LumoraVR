// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Localization;

public readonly struct LocaleText : IEquatable<LocaleText>
{
    public static readonly LocaleText Empty = default;

    public readonly string? Key;

    // literal text for a plain value, the English source string for a keyed one
    public readonly string? Fallback;

    // positional string.Format args, null for nearly every string
    public readonly object[]? Args;

    public LocaleText(string? key, string? fallback, object[]? args)
    {
        Key = string.IsNullOrEmpty(key) ? null : key;
        Fallback = fallback;
        Args = args != null && args.Length > 0 ? args : null;
    }

    public bool IsKey => Key != null;

    public bool IsEmpty => Key == null && string.IsNullOrEmpty(Fallback);

    public static LocaleText Keyed(string key, string english, params object[] args)
        => new LocaleText(key, english, args);

    public static LocaleText Plain(string? text) => new LocaleText(null, text, null);

    // same key, new args, for labels whose numbers change
    public LocaleText WithArgs(params object[] args) => new LocaleText(Key, Fallback, args);

    public string Resolve() => LocaleManager.Resolve(in this);

    public override string ToString() => Resolve();

    public bool Equals(LocaleText other)
    {
        if (!string.Equals(Key, other.Key, StringComparison.Ordinal)
            || !string.Equals(Fallback, other.Fallback, StringComparison.Ordinal))
        {
            return false;
        }
        if (ReferenceEquals(Args, other.Args))
            return true;
        if (Args == null || other.Args == null || Args.Length != other.Args.Length)
            return false;
        for (int i = 0; i < Args.Length; i++)
        {
            if (!Equals(Args[i], other.Args[i]))
                return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is LocaleText other && Equals(other);

    public override int GetHashCode()
    {
        var comparer = EqualityComparer<string?>.Default;
        int hash = comparer.GetHashCode(Key!) * 397;
        hash ^= comparer.GetHashCode(Fallback!);
        return Args == null ? hash : hash * 397 ^ Args.Length;
    }

    public static bool operator ==(in LocaleText left, in LocaleText right) => left.Equals(right);

    public static bool operator !=(in LocaleText left, in LocaleText right) => !left.Equals(right);

    public static implicit operator LocaleText(string? text) => new LocaleText(null, text, null);

    // a bare null can bind to the string conversion and produce empty text instead of no value.
    // require (LocaleText?)null so conditional expressions preserve the unset state - xlinka
    public static implicit operator LocaleText(NullGuard? guard) => default;

    public sealed class NullGuard
    {
        private NullGuard() { }
    }
}

public static class LocaleTextExtensions
{
    // "Settings.Category.General".AsLocale("General")
    public static LocaleText AsLocale(this string key, string english, params object[] args)
        => new LocaleText(key, english, args);

    // uppercased on every resolve so it still follows the language
    public static LocaleText InCapitals(this LocaleText text)
        => new LocaleText(null, "{0}", new object[] { new Capitals(text) });

    private sealed class Capitals
    {
        private readonly LocaleText _text;

        public Capitals(in LocaleText text) => _text = text;

        public override string ToString() => _text.Resolve().ToUpperInvariant();

        public override bool Equals(object? obj) => obj is Capitals other && other._text == _text;

        public override int GetHashCode() => _text.GetHashCode();
    }
}
