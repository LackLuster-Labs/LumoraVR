// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;

namespace Lumora.Core.Components;

// poll each shared font once per frame and notify affected text before hooks run - xlinka
internal sealed class TextFontWatch
{
    private static readonly ConditionalWeakTable<World, TextFontWatch> ByWorld = new();
    private static readonly ConditionalWeakTable<World, TextFontWatch>.CreateValueCallback Attach = AttachTo;

    internal sealed class Group
    {
        public IAssetProvider<FontSet> Provider = null!;
        public FontSet? Font;
        public int Generation = -1;
        public readonly List<TextRenderer> Texts = new();
        public TextFontWatch Owner = null!;

        // the walk after a move: a copy of Texts, where it got to and how many still to see. each font's atlas epoch
        // from the last move, one of them moving makes the walk urgent -xlinka
        public readonly List<TextRenderer> Due = new();
        public int DueAt;
        public int DueLeft;
        public bool Urgent;
        public readonly List<(FontAsset Font, int Epoch)> Epochs = new();
    }

    private readonly Dictionary<IAssetProvider<FontSet>, Group> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly List<Group> _order = new();
    private readonly List<Group> _polling = new();

    private static TextFontWatch AttachTo(World world)
    {
        var watch = new TextFontWatch();
        world.AddFramePass(watch.Poll);
        return watch;
    }

    public static void Watch(World world, TextRenderer text, IAssetProvider<FontSet> provider)
    {
        var watch = ByWorld.GetValue(world, Attach);
        if (!watch._groups.TryGetValue(provider, out var group))
        {
            group = new Group { Provider = provider, Owner = watch, Font = Current(provider) };
            group.Generation = group.Font?.CacheGeneration ?? -1;
            NoteEpochs(group);
            watch._groups[provider] = group;
            watch._order.Add(group);
        }
        text.FontWatchGroup = group;
        text.FontWatchIndex = group.Texts.Count;
        group.Texts.Add(text);
    }

    // swap with the last so a thousand labels going at once isnt a thousand list shifts
    public static void Unwatch(TextRenderer text)
    {
        var group = text.FontWatchGroup;
        if (group == null)
            return;
        var texts = group.Texts;
        int at = text.FontWatchIndex;
        int last = texts.Count - 1;
        if (at >= 0 && at <= last && ReferenceEquals(texts[at], text))
        {
            if (at != last)
            {
                var moved = texts[last];
                texts[at] = moved;
                moved.FontWatchIndex = at;
            }
            texts.RemoveAt(last);
        }
        text.FontWatchGroup = null;
        text.FontWatchIndex = -1;
        if (texts.Count == 0)
        {
            group.Owner._groups.Remove(group.Provider);
            group.Owner._order.Remove(group);
        }
    }

    private static FontSet? Current(IAssetProvider<FontSet> provider)
        => provider is IWorldElement { IsDestroyed: true } ? null : provider.Asset;

    // a move used to put every text of the font through in one frame. an avatar's two dozen labels picking up a
    // machine font rebuilt together for 1.3 s on a host, about 12 ms a new glyph. texts the move can't touch now let it
    // be in one check and the rest share a few ms a frame, carrying on next frame. a font already in the set moving
    // glyphs it drew (the atlas grew, a reload) still finishes in the frame, a text left on the old uvs would draw the
    // wrong glyphs -xlinka
    private const double WalkBudgetMs = 2.0;

    private void Poll()
    {
        _polling.Clear();
        _polling.AddRange(_order);
        for (int g = 0; g < _polling.Count; g++)
        {
            var group = _polling[g];
            var font = Current(group.Provider);
            int generation = font?.CacheGeneration ?? -1;
            if (ReferenceEquals(font, group.Font) && generation == group.Generation)
                continue;
            group.Urgent |= !ReferenceEquals(font, group.Font) || DrawnGlyphsMoved(group, font);
            group.Font = font;
            group.Generation = generation;
            NoteEpochs(group);

            // a text can rewatch or go while it rebuilds, so walk a copy. a walk still going carries on from where it
            // got to, every text gets one more look
            group.Due.Clear();
            group.Due.AddRange(group.Texts);
            group.DueLeft = group.Due.Count;
        }

        long budgetEnd = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(WalkBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        for (int g = 0; g < _polling.Count; g++)
        {
            var group = _polling[g];
            while (group.DueLeft > 0)
            {
                if (!group.Urgent && System.Diagnostics.Stopwatch.GetTimestamp() >= budgetEnd)
                    break;
                if (group.DueAt >= group.Due.Count)
                    group.DueAt = 0;
                var text = group.Due[group.DueAt++];
                group.DueLeft--;
                if (text.IsDestroyed || !ReferenceEquals(text.FontWatchGroup, group))
                    continue;
                try
                {
                    text.FontMoved();
                }
                catch (System.Exception ex)
                {
                    Logging.Logger.Error($"TextFontWatch: '{text.Slot?.SlotName?.Value}' failed to follow its font: {ex.Message}");
                }
            }
            if (group.DueLeft == 0)
            {
                group.Due.Clear();
                group.DueAt = 0;
                group.Urgent = false;
            }
        }
        _polling.Clear();
    }

    // a font that was in the set at the last move with a different atlas epoch now. one that just joined doesn't count,
    // nothing was drawn from it yet
    private static bool DrawnGlyphsMoved(Group group, FontSet? font)
    {
        if (font == null)
            return false;
        var fonts = font.Fonts;
        for (int i = 0; i < fonts.Count; i++)
            if (EpochMoved(group, fonts[i]))
                return true;
        var fallbacks = font.Fallbacks;
        for (int i = 0; i < fallbacks.Count; i++)
            if (EpochMoved(group, fallbacks[i]))
                return true;
        return false;
    }

    private static bool EpochMoved(Group group, FontAsset font)
    {
        var epochs = group.Epochs;
        for (int i = 0; i < epochs.Count; i++)
            if (ReferenceEquals(epochs[i].Font, font))
                return epochs[i].Epoch != font.AtlasEpoch;
        return false;
    }

    private static void NoteEpochs(Group group)
    {
        group.Epochs.Clear();
        var font = group.Font;
        if (font == null)
            return;
        var fonts = font.Fonts;
        for (int i = 0; i < fonts.Count; i++)
            group.Epochs.Add((fonts[i], fonts[i].AtlasEpoch));
        var fallbacks = font.Fallbacks;
        for (int i = 0; i < fallbacks.Count; i++)
            group.Epochs.Add((fallbacks[i], fallbacks[i].AtlasEpoch));
    }
}
