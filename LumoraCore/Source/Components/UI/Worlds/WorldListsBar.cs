// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldListsBar
{
    private const float ToolGap = 8f;

    private static readonly LocaleText AllWord = "Worlds.Saved.All".AsLocale("All");
    private static readonly LocaleText RenameLabel = "Worlds.Saved.Rename".AsLocale("Rename");
    private static readonly LocaleText DeleteLabel = "Worlds.Saved.Delete".AsLocale("Delete list");

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Action<string?> _pick;
    private readonly Slot _chipHost;
    private readonly List<(string? Id, PickChip Chip)> _chips = new();
    private readonly BigTool _rename;
    private readonly BigTool _delete;
    private string _key = "(none)";
    private string? _picked;
    private float _width;

    public IReadOnlyList<(string? Id, PickChip Chip)> Chips => _chips;
    public BigTool Rename => _rename;
    public BigTool Delete => _delete;

    public WorldListsBar(Dashboard dash, Slot host, Action<string?> pick, Action rename, Action delete)
    {
        Slot = host;
        _dash = dash;
        _pick = pick;
        _chipHost = SettingsUI.Fill(host, "Lists");
        _rename = new BigTool(dash, host, "pencil", RenameLabel, ActionColour.Of(ActionColour.Keep), rename);
        _delete = new BigTool(dash, host, "trash", DeleteLabel, DashTheme.Negative, delete);
    }

    // true when it came out taller or shorter and what is under it has to move
    public bool Set(IReadOnlyList<SavedWorldList> lists, string? picked)
    {
        var key = new System.Text.StringBuilder();
        foreach (var list in lists)
            key.Append(list.Id).Append(':').Append(list.Name).Append(':').Append(list.Count).Append(';');
        key.Append(AllWord.Resolve());
        bool changed = key.ToString() != _key;
        if (changed)
        {
            _key = key.ToString();
            foreach (var (_, chip) in _chips)
                chip.Slot.Destroy();
            _chips.Clear();
            Add(null, AllWord.Resolve());
            foreach (var list in lists)
                Add(list.Id, (list.Name.Length > 28 ? list.Name[..27].TrimEnd() + "…" : list.Name) + "  " + list.Count);
        }
        if (picked != _picked)
        {
            _picked = picked;
            changed = true;
        }
        foreach (var (id, chip) in _chips)
            chip.Pick(id == picked);
        ListingStyle.SetActive(_rename.Slot, picked != null);
        ListingStyle.SetActive(_delete.Slot, picked != null);
        return changed;
    }

    private void Add(string? id, string word)
        => _chips.Add((id, new PickChip(_dash, _chipHost, id ?? "all", word, ActionColour.Of(ActionColour.Keep), () => _pick(id))));

    public float Layout(float width)
    {
        _width = width;
        float right = 0f;
        if (_picked != null)
        {
            bool tight = width < 560f;
            right += _delete.Place(0f, 0f, tight) + ToolGap;
            right += _rename.Place(right, 0f, tight) + ToolGap;
        }
        float tall = PickChip.Flow(Only(), 0f, 2f, MathF.Max(120f, _width - right)) + 4f;
        return MathF.Max(BigTool.Height, tall);
    }

    private IEnumerable<PickChip> Only()
    {
        foreach (var (_, chip) in _chips)
            yield return chip;
    }
}
