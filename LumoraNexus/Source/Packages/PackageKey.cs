// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Lumora.Nexus.Packages;

// the key people type to open a locked package. 120 random bits in an alphabet with no I L O U, plus a check letter so
// a typo is caught before the file is touched
// always made here, a word somebody picks would be guessed in an afternoon -xlinka
public static class PackageKey
{
    public const int Size = 15;
    public const int Letters = 25;
    private const int Group = 5;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string New() => Write(RandomNumberGenerator.GetBytes(Size));

    public static string Write(ReadOnlySpan<byte> bits)
    {
        if (bits.Length != Size)
            throw new ArgumentException($"A package key is {Size} bytes.", nameof(bits));
        var text = new StringBuilder(Letters + Letters / Group);
        int held = 0, count = 0, letters = 0;
        foreach (byte b in bits)
        {
            held = (held << 8) | b;
            count += 8;
            while (count >= 5)
            {
                count -= 5;
                Put(text, (held >> count) & 31, ref letters);
            }
            held &= (1 << count) - 1;
        }
        Put(text, CheckOf(bits), ref letters);
        return text.ToString();
    }

    private static void Put(StringBuilder text, int value, ref int letters)
    {
        if (letters > 0 && letters % Group == 0)
            text.Append('-');
        text.Append(Alphabet[value]);
        letters++;
    }

    // spaces, dashes and case don't matter. O reads as 0, I and L as 1
    public static bool TryRead(string? typed, out byte[] bits)
    {
        bits = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(typed))
            return false;
        Span<int> values = stackalloc int[Letters];
        int found = 0;
        foreach (char raw in typed)
        {
            if (char.IsWhiteSpace(raw) || char.IsControl(raw) || char.GetUnicodeCategory(raw) == System.Globalization.UnicodeCategory.DashPunctuation)
                continue;
            char letter = char.ToUpperInvariant(raw) switch { 'O' => '0', 'I' or 'L' => '1', var other => other };
            int value = Alphabet.IndexOf(letter);
            if (value < 0 || found == Letters)
                return false;
            values[found++] = value;
        }
        if (found != Letters)
            return false;

        var read = new byte[Size];
        int held = 0, count = 0, at = 0;
        for (int i = 0; i < Letters - 1; i++)
        {
            held = (held << 5) | values[i];
            count += 5;
            if (count < 8)
                continue;
            count -= 8;
            read[at++] = (byte)(held >> count);
            held &= (1 << count) - 1;
        }
        if (CheckOf(read) != values[Letters - 1])
            return false;
        bits = read;
        return true;
    }

    private static int CheckOf(ReadOnlySpan<byte> bits)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(bits, hash);
        return hash[0] & 31;
    }
}
