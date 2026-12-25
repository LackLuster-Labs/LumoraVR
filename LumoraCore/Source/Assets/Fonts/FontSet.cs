// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public sealed class FontSet : DynamicAsset
{
    // immutable array, swapped never edited, font loads rebuild on any thread mid glyph walk on the world thread
    // a swap cant be seen half-applied, a walker always gets one whole generation. dont fuck with it -xlinka
    private FontAsset[] _fonts = Array.Empty<FontAsset>();

    // machine fonts this set has drawn from via FontFallback, tried after every font of the set
    // kept per set so a glyph landing in one only reshapes the texts using it -xlinka
    private FontAsset[] _fallbacks = Array.Empty<FontAsset>();
    private volatile bool _awaitsFallback;
    private volatile bool _useFallbackOnly;

    public IReadOnlyList<FontAsset> Fonts => Volatile.Read(ref _fonts);
    public IReadOnlyList<FontAsset> Fallbacks => Volatile.Read(ref _fallbacks);
    public bool IsValid => Volatile.Read(ref _fonts).Length > 0 || (_useFallbackOnly && FontFallback.Source != null);

    // atlas generation across member fonts, bumps when any of them gains a glyph -xlinka
    public int CacheGeneration
    {
        get
        {
            var fonts = Volatile.Read(ref _fonts);
            int g = FontFallback.Selected.Revision;
            for (int i = 0; i < fonts.Length; i++)
                g += fonts[i].CacheGeneration;
            var fallbacks = Volatile.Read(ref _fallbacks);
            for (int i = 0; i < fallbacks.Length; i++)
                g += fallbacks[i].CacheGeneration;
            if (_awaitsFallback && FontFallback.Source is { } source)
                g += source.Generation;
            return g;
        }
    }

    public void AddFont(FontAsset font)
    {
        if (font == null)
            return;

        var current = Volatile.Read(ref _fonts);
        var grown = new FontAsset[current.Length + 1];
        Array.Copy(current, grown, current.Length);
        grown[current.Length] = font;
        Volatile.Write(ref _fonts, grown);
    }

    internal void SetFonts(IReadOnlyList<FontAsset> fonts, bool useFallbackOnly = false)
    {
        _useFallbackOnly = useFallbackOnly;
        if (fonts == null || fonts.Count == 0)
        {
            Volatile.Write(ref _fonts, Array.Empty<FontAsset>());
            return;
        }

        var next = new FontAsset[fonts.Count];
        for (int i = 0; i < next.Length; i++)
            next[i] = fonts[i];
        Volatile.Write(ref _fonts, next);
    }

    // background: the set's own fonts draw it on the glyph thread, see FontAsset.RequestGlyphInBackground
    public void RequestGlyph(int codepoint, float size, bool background = false)
    {
        // per-glyph hot path so no alloc, no enumerator, nothing
        // if the set got swapped mid walk walk the new one so the glyph is resident in whatever generation gets drawn -xlinka
        var fonts = Volatile.Read(ref _fonts);
        while (true)
        {
            for (int i = 0; i < fonts.Length; i++)
            {
                if (background)
                    fonts[i].RequestGlyphInBackground(codepoint, size);
                else
                    fonts[i].RequestGlyph(codepoint, size);
            }

            var current = Volatile.Read(ref _fonts);
            if (ReferenceEquals(current, fonts))
                break;
            fonts = current;
        }
        RequestFallback(fonts, codepoint, size);
    }

    // only after every font of the set misses, a glyph any of them has never touches the machine fonts
    private void RequestFallback(FontAsset[] fonts, int codepoint, float size)
    {
        if ((fonts.Length == 0 && !_useFallbackOnly) || FontFallback.Source is not { } source || FontFallback.IsInvisible(codepoint))
            return;
        // one of them still drawing it counts as having it, its answer decides once it lands
        for (int i = 0; i < fonts.Length; i++)
            if (fonts[i].TryGetGlyph(codepoint, size, out _, out _) || fonts[i].GlyphPending(codepoint))
                return;
        int generation = source.Generation;
        var font = source.FontFor(codepoint);
        if (font == null)
        {
            if (source.Pending(codepoint) || generation != source.Generation)
                _awaitsFallback = true;
            return;
        }
        var fallbacks = Volatile.Read(ref _fallbacks);
        if (Array.IndexOf(fallbacks, font) < 0)
        {
            var grown = new FontAsset[fallbacks.Length + 1];
            Array.Copy(fallbacks, grown, fallbacks.Length);
            grown[fallbacks.Length] = font;
            Volatile.Write(ref _fallbacks, grown);
        }
        if (!font.TryGetGlyph(codepoint, size, out _, out _))
            font.RequestGlyph(codepoint, size);
    }

    public bool TryGetGlyph(int codepoint, float size, out GlyphMetrics metrics, out Rect uvRect, out FontAsset? font)
    {
        var fonts = Volatile.Read(ref _fonts);
        while (true)
        {
            for (int i = 0; i < fonts.Length; i++)
            {
                var candidate = fonts[i];
                if (candidate.TryGetGlyph(codepoint, size, out metrics, out uvRect))
                {
                    font = candidate;
                    return true;
                }
                // still drawing on the glyph thread: a gap for now, never a later font's letter or a '?' that turns into
                // this one a frame later
                if (candidate.GlyphPending(codepoint))
                {
                    metrics = default;
                    uvRect = default;
                    font = null;
                    return false;
                }
            }

            var current = Volatile.Read(ref _fonts);
            if (ReferenceEquals(current, fonts))
                break;
            fonts = current;
        }

        if (fonts.Length > 0 || _useFallbackOnly)
        {
            // A cached glyph in a previously selected face must not outrank the current choice.
            var selected = FontFallback.Source?.CachedFontFor(codepoint);
            if (selected != null && selected.TryGetGlyph(codepoint, size, out metrics, out uvRect))
            {
                font = selected;
                return true;
            }
            // a gap while the machine's font loads, never a '?' that turns into the letter a moment later
            if (FontFallback.IsInvisible(codepoint) || FontFallback.Source?.Pending(codepoint) == true)
            {
                metrics = default;
                uvRect = default;
                font = null;
                return false;
            }
        }

        if (fonts.Length > 0 && codepoint != '?')
        {
            var fallback = fonts[0];
            fallback.RequestGlyph('?', size);
            if (fallback.TryGetGlyph('?', size, out metrics, out uvRect))
            {
                font = fallback;
                return true;
            }
        }

        metrics = default;
        uvRect = default;
        font = null;
        return false;
    }

    // AN EMOJI CLUSTER IS ONE GLYPH FROM THE FONT THAT DRAWS ITS FIRST CODEPOINT
    // false = draw it codepoint by codepoint as ever. pending = that font is still working it out or drawing it, the
    // text gets another look when it lands -xlinka
    public bool TryGetCluster(string cluster, int first, float size, out GlyphMetrics metrics, out Rect uvRect, out FontAsset? font,
        out bool pending)
    {
        pending = false;
        metrics = default;
        uvRect = default;
        font = null;
        if (!TryGetGlyph(first, size, out _, out _, out var host) || host == null)
            return false;
        if (!host.TryGetCluster(cluster, out int key))
        {
            pending = host.ClusterPending(cluster);
            return false;
        }
        if (host.TryGetGlyph(key, size, out metrics, out uvRect))
        {
            font = host;
            return true;
        }
        pending = host.GlyphPending(key);
        return false;
    }

    // the cluster's own codepoints are asked for as usual, this adds the joined glyph once the font says it has one
    public void RequestCluster(string cluster, int first, float size, bool background = false)
    {
        if (!TryGetGlyph(first, size, out _, out _, out var host) || host == null)
            return;
        if (!host.TryGetCluster(cluster, out int key))
        {
            host.RequestCluster(cluster);
            return;
        }
        if (host.TryGetGlyph(key, size, out _, out _))
            return;
        if (background)
            host.RequestGlyphInBackground(key, size);
        else
            host.RequestGlyph(key, size);
    }

    public float GetLineHeight(float size)
    {
        var fonts = Volatile.Read(ref _fonts);
        return fonts.Length > 0 ? fonts[0].GetLineHeight(size) : size;
    }

    public float GetAscent(float size)
    {
        var fonts = Volatile.Read(ref _fonts);
        return fonts.Length > 0 ? fonts[0].GetAscent(size) : size * 0.8f;
    }

    public float GetDescent(float size)
    {
        var fonts = Volatile.Read(ref _fonts);
        return fonts.Length > 0 ? fonts[0].GetDescent(size) : size * 0.2f;
    }

    public float GetKerning(FontAsset? font, int leftCodepoint, int rightCodepoint, float size)
        => font?.GetKerning(leftCodepoint, rightCodepoint, size) ?? 0f;

    public override void Unload()
    {
        // member fonts are owned by the AssetManager, released via ReleaseAsset, never fucking unload here
        Volatile.Write(ref _fonts, Array.Empty<FontAsset>());
        Volatile.Write(ref _fallbacks, Array.Empty<FontAsset>());
        _useFallbackOnly = false;
        _awaitsFallback = false;
        base.Unload();
    }
}
