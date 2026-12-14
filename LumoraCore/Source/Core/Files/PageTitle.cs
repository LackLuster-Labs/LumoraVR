// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Files;

// sanitise titles on every display because both remote sites and peers control their contents - xlinka
public static class PageTitle
{
    public const int MaxChars = 160;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex TitleTag = new(@"<title\b[^>]*>(.*?)</title\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex OpenGraphFirst = new(@"<meta\s[^>]*?(?:property|name)\s*=\s*[""']og:title[""'][^>]*?content\s*=\s*""([^""]*)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex OpenGraphLast = new(@"<meta\s[^>]*?content\s*=\s*""([^""]*)""[^>]*?(?:property|name)\s*=\s*[""']og:title[""']",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex MetaCharset = new(@"<meta\s[^>]*?charset\s*=\s*[""']?([A-Za-z0-9_\-:.]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    // once the head is over the title isnt coming
    public static bool Ended(ReadOnlySpan<byte> html)
        => IndexOfLower(html, "</title") >= 0 || IndexOfLower(html, "</head") >= 0 || IndexOfLower(html, "<body") >= 0;

    public static string? Find(ReadOnlySpan<byte> html, string? charset)
    {
        if (html.Length == 0)
            return null;
        string text;
        try
        {
            text = Decode(html, charset);
        }
        catch (Exception ex) when (ex is ArgumentException or DecoderFallbackException)
        {
            return null;
        }

        try
        {
            var title = TitleTag.Match(text);
            if (title.Success && Tidy(WebUtility.HtmlDecode(title.Groups[1].Value)) is { Length: > 0 } found)
                return found;
            var graph = OpenGraphFirst.Match(text);
            if (!graph.Success)
                graph = OpenGraphLast.Match(text);
            if (graph.Success && Tidy(WebUtility.HtmlDecode(graph.Groups[1].Value)) is { Length: > 0 } named)
                return named;
        }
        catch (RegexMatchTimeoutException)
        {
        }
        return null;
    }

    // one line, no control or direction-flipping chars, no tags drawn, capped
    public static string Tidy(string? value, int max = MaxChars)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var kept = new StringBuilder(System.Math.Min(value.Length, max + 8));
        bool space = false;
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                space = kept.Length > 0;
                continue;
            }
            if (IsBidiOrInvisible(c))
                continue;
            if (space)
            {
                kept.Append(' ');
                space = false;
            }
            kept.Append(c);
            if (kept.Length >= max)
            {
                // never leave half a surrogate pair on the end
                if (char.IsHighSurrogate(kept[^1]))
                    kept.Length--;
                kept.Append('…');
                break;
            }
        }
        return kept.ToString();
    }

    private static string Decode(ReadOnlySpan<byte> html, string? charset)
    {
        var encoding = EncodingFor(charset);
        if (encoding == null)
        {
            if (html.Length >= 3 && html[0] == 0xEF && html[1] == 0xBB && html[2] == 0xBF)
                encoding = Encoding.UTF8;
            else if (html.Length >= 2 && html[0] == 0xFF && html[1] == 0xFE)
                encoding = Encoding.Unicode;
            else if (html.Length >= 2 && html[0] == 0xFE && html[1] == 0xFF)
                encoding = Encoding.BigEndianUnicode;
            else
            {
                // the meta tag sits in the first kilobyte or so, read it as latin1 to find it
                var peek = Encoding.Latin1.GetString(html.Slice(0, System.Math.Min(html.Length, 4096)));
                var meta = MetaCharset.Match(peek);
                encoding = meta.Success ? EncodingFor(meta.Groups[1].Value) : null;
            }
        }
        encoding ??= Encoding.UTF8;
        return encoding.GetString(html);
    }

    private static Encoding? EncodingFor(string? charset)
    {
        var name = charset?.Trim().Trim('"', '\'');
        if (string.IsNullOrEmpty(name))
            return null;
        try
        {
            return Encoding.GetEncoding(name, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        }
        catch (ArgumentException)
        {
        }
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(name, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        }
        catch (ArgumentException)
        {
        }
        return null;
    }

    private static int IndexOfLower(ReadOnlySpan<byte> data, string ascii)
    {
        for (int i = 0; i + ascii.Length <= data.Length; i++)
        {
            int k = 0;
            for (; k < ascii.Length; k++)
            {
                byte b = data[i + k];
                if (b >= (byte)'A' && b <= (byte)'Z')
                    b = (byte)(b + 32);
                if (b != (byte)ascii[k])
                    break;
            }
            if (k == ascii.Length)
                return i;
        }
        return -1;
    }

    private static bool IsBidiOrInvisible(char c)
        => c is '؜' or '​' or '‌' or '‍' or '‎' or '‏' or '﻿' or '⁠'
           || (c >= '‪' && c <= '‮')
           || (c >= '⁦' && c <= '⁩');
}
