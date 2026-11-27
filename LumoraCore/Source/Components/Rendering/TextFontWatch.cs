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
    }

    private readonly Dictionary<IAssetProvider<FontSet>, Group> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly List<Group> _order = new();
    private readonly List<TextRenderer> _due = new();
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
            group.Font = font;
            group.Generation = generation;

            // a text can rewatch or go while it rebuilds, so walk a copy
            _due.Clear();
            _due.AddRange(group.Texts);
            for (int i = 0; i < _due.Count; i++)
            {
                var text = _due[i];
                if (text.IsDestroyed)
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
            _due.Clear();
        }
        _polling.Clear();
    }
}
