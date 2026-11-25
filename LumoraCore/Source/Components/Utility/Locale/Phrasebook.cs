// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

// Creator lookups fall back to game tables. Game UI never consults phrasebooks. Entries report changes individually.
[ComponentCategory("Utility/Locale")]
public sealed class Phrasebook : Component
{
    public readonly SyncList<PhrasebookEntry> Lines;

    // key -> language -> text, rebuilt on the first lookup after any line changes
    private readonly Dictionary<string, Dictionary<string, string>> _index = new(StringComparer.Ordinal);
    private bool _indexStale = true;

    // on this world's thread, listeners re-show
    public event Action<Phrasebook>? LinesChanged;

    public Phrasebook()
    {
        Lines = new SyncList<PhrasebookEntry>();
        Lines.ElementsAdded += OnLinesAdded;
        Lines.ElementsRemoving += OnLinesRemoving;
        Lines.ElementsRemoved += OnLinesRemoved;
    }

    // this machine's language, then it without the region, then English, then any language the key has
    public bool TryFind(string? key, string? language, out string text, out string lineLanguage)
    {
        text = string.Empty;
        lineLanguage = LocaleManager.BaseLocale;
        if (string.IsNullOrEmpty(key))
            return false;
        if (_indexStale)
            RebuildIndex();
        if (!_index.TryGetValue(key!, out var byLanguage) || byLanguage.Count == 0)
            return false;

        string wanted = string.IsNullOrWhiteSpace(language) ? LocaleManager.BaseLocale : language!.Trim();
        if (Pick(byLanguage, wanted, out text, out lineLanguage))
            return true;
        string main = LocaleManager.MainLanguage(wanted);
        if (Pick(byLanguage, main, out text, out lineLanguage))
            return true;
        if (Pick(byLanguage, LocaleManager.BaseLocale, out text, out lineLanguage))
            return true;
        foreach (var pair in byLanguage)
        {
            text = pair.Value;
            lineLanguage = pair.Key;
            return true;
        }
        return false;
    }

    private static bool Pick(Dictionary<string, string> byLanguage, string language, out string text, out string lineLanguage)
    {
        lineLanguage = language;
        return byLanguage.TryGetValue(language, out text!);
    }

    private void RebuildIndex()
    {
        _indexStale = false;
        _index.Clear();
        for (int i = 0; i < Lines.Count; i++)
        {
            var entry = Lines[i];
            string? key = entry?.Key.Value;
            if (entry == null || string.IsNullOrEmpty(key))
                continue;
            if (!_index.TryGetValue(key!, out var byLanguage))
            {
                byLanguage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _index[key!] = byLanguage;
            }
            string language = string.IsNullOrWhiteSpace(entry.Language.Value) ? LocaleManager.BaseLocale : entry.Language.Value.Trim();
            // first line wins like the game's tables
            if (!byLanguage.ContainsKey(language))
                byLanguage[language] = entry.Text.Value ?? string.Empty;
        }
    }

    internal void EntryChanged()
    {
        _indexStale = true;
        if (IsDestroyed)
            return;
        LinesChanged?.Invoke(this);
    }

    private void OnLinesAdded(SyncElementList<PhrasebookEntry> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var entry = list[i];
            if (entry != null)
                entry.Owner = this;
        }
        EntryChanged();
    }

    private void OnLinesRemoving(SyncElementList<PhrasebookEntry> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var entry = list[i];
            if (entry != null)
                entry.Owner = null;
        }
    }

    private void OnLinesRemoved(SyncElementList<PhrasebookEntry> list, int index, int count) => EntryChanged();

    public override void OnDestroy()
    {
        LinesChanged = null;
        base.OnDestroy();
    }
}
