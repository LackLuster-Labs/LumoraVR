// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Utility;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Helio.UI;

// update userspace and local translated fields in place so locale changes retain focus, rebind capture and scroll state
// other fields use TranslatedText to save and sync keys plus arguments while each peer renders its own language - xlinka
public static class LocaleTextRegistry
{
    // destroyed panels leave dead entries. sweeping per registration is quadratic on a screen build, so sweep once
    // the table grows this much past the last swept size
    // a locale change always sweeps
    private const int SweepGrowth = 256;

    private sealed class Entry
    {
        public LocaleText Source;
        // what this wrote last, a field holding anything else was written over and gets left alone
        public string Written = string.Empty;
    }

    private static readonly Dictionary<IField<string>, Entry> _live = new();
    private static readonly List<IField<string>> _stale = new();

    // text -> slot -> world so one leftover entry pins a whole bloody closed world in memory. a worlds entries go
    // when it closes not at the next sweep -xlinka
    private static readonly HashSet<World> _watched = new();
    private static readonly Action<World> _onWorldGone = WorldGone;
    private static bool _hooked;
    private static int _sweptAt;

    public static int LiveCount
    {
        get
        {
            lock (_live)
                return _live.Count;
        }
    }

    public static Text Bind(Text? text, in LocaleText source)
    {
        if (text == null || text.IsDestroyed)
            return text!;
        Bind(text.Content, in source);
        return text;
    }

    // a plain value clears what was keyed before, so the same call shows a name one moment and a line the next
    public static void Bind(IField<string>? field, in LocaleText source)
    {
        if (field == null || field.IsDestroyed)
            return;

        if (SharesWorld(field))
        {
            Unbind(field);
            TranslatedText.Bind(field, in source);
            return;
        }

        string resolved = source.Resolve();
        if (field.Value != resolved)
            field.Value = resolved;

        if (!source.IsKey)
        {
            Unbind(field);
            return;
        }

        if (field.World is not { IsDestroyed: false } world)
            return;

        lock (_live)
        {
            EnsureHooked();
            _live[field] = new Entry { Source = source, Written = resolved };
            if (_watched.Add(world))
                world.WhenDestroyed += _onWorldGone;
            if (_live.Count - _sweptAt >= SweepGrowth)
                Sweep();
        }
    }

    // a field other machines see or a save keeps, it needs the key not this machine's words
    public static bool SharesWorld(IField<string> field)
        => field.World is { IsUserspace: false } && field is not SyncElement { IsLocalElement: true };

    public static void Unbind(Text? text)
    {
        if (text == null)
            return;
        Unbind(text.Content);
    }

    public static void Unbind(IField<string>? field)
    {
        if (field == null)
            return;
        lock (_live)
        {
            if (_live.Remove(field) && _sweptAt > _live.Count)
                _sweptAt = _live.Count;
        }
    }

    public static void Clear()
    {
        lock (_live)
        {
            _live.Clear();
            foreach (var world in _watched)
                world.WhenDestroyed -= _onWorldGone;
            _watched.Clear();
            _sweptAt = 0;
        }
    }

    // rewrite every registered string against the active locale
    private static void Reresolve()
    {
        HashSet<Canvas>? dirty = null;
        lock (_live)
        {
            Sweep();
            foreach (var pair in _live)
            {
                var field = pair.Key;
                var entry = pair.Value;
                if (!string.Equals(field.Value, entry.Written, StringComparison.Ordinal))
                {
                    // written over since, the old line would clobber it
                    _stale.Add(field);
                    continue;
                }
                string resolved = entry.Source.Resolve();
                entry.Written = resolved;
                if (field.Value == resolved)
                    continue;
                field.Value = resolved;
                var canvas = SlotOf(field)?.GetComponentInParents<Canvas>();
                if (canvas == null || canvas.IsDestroyed)
                    continue;
                dirty ??= new HashSet<Canvas>();
                dirty.Add(canvas);
            }
            for (int i = 0; i < _stale.Count; i++)
                _live.Remove(_stale[i]);
            _stale.Clear();
            _sweptAt = _live.Count;
        }

        if (dirty == null)
            return;
        // outside the lock, a layout pass can build UI and building UI registers text
        foreach (var canvas in dirty)
            canvas.MarkLayoutDirty();
    }

    private static void EnsureHooked()
    {
        if (_hooked)
            return;
        _hooked = true;
        LocaleManager.Changed += Reresolve;
    }

    private static void WorldGone(World world)
    {
        lock (_live)
        {
            _watched.Remove(world);
            _stale.Clear();
            foreach (var pair in _live)
            {
                // an already destroyed text has no World any more but its slot still has one
                if (pair.Key.IsDestroyed || ReferenceEquals(pair.Key.World, world))
                    _stale.Add(pair.Key);
            }
            for (int i = 0; i < _stale.Count; i++)
                _live.Remove(_stale[i]);
            _stale.Clear();
            if (_sweptAt > _live.Count)
                _sweptAt = _live.Count;
        }
    }

    private static void Sweep()
    {
        _stale.Clear();
        foreach (var pair in _live)
        {
            var field = pair.Key;
            var slot = SlotOf(field);
            if (field.IsDestroyed || slot == null || slot.IsDestroyed || field.World is not { IsDestroyed: false })
                _stale.Add(field);
        }
        for (int i = 0; i < _stale.Count; i++)
            _live.Remove(_stale[i]);
        _stale.Clear();
        _sweptAt = _live.Count;
    }

    public static Slot? SlotOf(IField<string> field)
    {
        IWorldElement? node = (field as SyncElement)?.Parent;
        while (node is SyncElement element)
            node = element.Parent;
        return node switch
        {
            Component component => component.Slot,
            Slot slot => slot,
            _ => null,
        };
    }
}
