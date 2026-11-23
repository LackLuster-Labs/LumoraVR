// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class InventoryFavourites : IDisposable
{
    private const string BadgeName = "FavouriteBadge";
    private const float BadgeHeight = 20f;
    private const float BadgeInset = 6f;
    private const float IconSize = 12f;
    private const float BadgePad = 7f;
    private const float CharWidth = 6.6f;
    private const float ButtonChar = 7.4f;
    private const float ButtonPad = 30f;

    public static readonly color Pink = DashTheme.IconPink;

    private readonly BrowserParts _parts;
    private readonly Action<Action> _onUi;
    private readonly Action _redraw;
    private readonly HashSet<string> _asking = new(StringComparer.Ordinal);
    private readonly Dictionary<Slot, (Text label, RoundedPanel panel)> _badges = new();
    private int _queued;

    // onUi runs an action on the screen's world, redraw repaints cards and rebuilds the bar
    public InventoryFavourites(BrowserParts parts, Action<Action> onUi, Action redraw)
    {
        _parts = parts;
        _onUi = onUi;
        _redraw = redraw;
        Favourites.Changed += OnChanged;
    }

    public void Dispose() => Favourites.Changed -= OnChanged;

    // an account change raises every kind at once, one redraw covers them
    private void OnChanged(FavouriteKind kind) => Redraw();

    private void Redraw()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1)
            return;
        _onUi(() =>
        {
            Interlocked.Exchange(ref _queued, 0);
            _redraw();
        });
    }

    // BUTTONS

    public void AddButtons(Slot tools, InventoryEntry entry, Func<Slot, string, color, float, Action, Slot> addButton, Action<string, color> status)
    {
        if (!Favourites.SignedIn || entry.IsFolder)
            return;
        var kinds = FavouriteFit.Known(entry);
        if (kinds == null)
        {
            Ask(entry);
            return;
        }
        foreach (var kind in kinds)
        {
            bool on = Favourites.IsFavourite(kind, entry);
            string label = (on ? InventoryScreenLocale.FavouriteRemove(kind) : InventoryScreenLocale.FavouriteAdd(kind)).Resolve();
            var picked = entry;
            addButton(tools, label, on ? Pink : DashTheme.Surface, ButtonPad + label.Length * ButtonChar,
                () => Toggle(kind, picked, status));
        }
    }

    // once per hash while the screen is up, a failed read isn't retried every redraw
    private void Ask(InventoryEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Hash) || !_asking.Add(entry.Hash))
            return;
        _ = FavouriteFit.KindsAsync(entry).ContinueWith(_ => _onUi(_redraw));
    }

    private static void Toggle(FavouriteKind kind, InventoryEntry entry, Action<string, color> status)
    {
        if (Favourites.IsFavourite(kind, entry))
        {
            Favourites.Clear(kind);
            status((kind switch
            {
                FavouriteKind.Avatar => InventoryScreenLocale.ClearedAvatar(entry.Name),
                FavouriteKind.Home => InventoryScreenLocale.ClearedHome(entry.Name),
                _ => InventoryScreenLocale.ClearedOther(entry.Name, kind),
            }).Resolve(), DashTheme.TextDim);
            return;
        }
        if (!Favourites.Set(kind, entry))
        {
            status(InventoryScreenLocale.FavouriteSignIn.Resolve(), DashTheme.Warning);
            return;
        }
        status((kind switch
        {
            FavouriteKind.Avatar => InventoryScreenLocale.SetAvatar(entry.Name),
            FavouriteKind.Home => InventoryScreenLocale.SetHome(entry.Name),
            FavouriteKind.Inspector => FavouriteLocale.InspectorPicked(entry.Name),
            FavouriteKind.Keyboard => FavouriteLocale.KeyboardPicked(entry.Name),
            _ => InventoryScreenLocale.SetOther(entry.Name, kind),
        }).Resolve(), DashTheme.TextDim);
    }

    // BADGE

    // bottom left of the picture, clear of the kind chip top right. shares and links get it when their target is the favourite
    public void Badge(Slot card, InventoryEntry? entry)
    {
        if (card == null || card.IsDestroyed)
            return;
        var kinds = entry is { } shown ? Favourites.KindsOf(shown) : new List<FavouriteKind>();
        var badge = card.FindChild(BadgeName, recursive: true);
        if (kinds.Count == 0)
        {
            if (badge != null)
                BrowserParts.SetActive(badge, false);
            return;
        }
        if (badge == null || !_badges.TryGetValue(badge, out var parts))
            (badge, parts) = BuildBadge(card);

        string text = kinds.Count == 1 ? Short(kinds[0]) : $"{Short(kinds[0])} +{kinds.Count - 1}";
        BrowserParts.SetText(parts.label, text);
        float width = BadgePad * 2f + IconSize + 4f + text.Length * CharWidth;
        var rect = badge.GetComponent<RectTransform>()!;
        var min = new float2(BadgeInset, BadgeInset);
        var max = new float2(BadgeInset + width, BadgeInset + BadgeHeight);
        if (rect.OffsetMin.Value != min)
            rect.OffsetMin.Value = min;
        if (rect.OffsetMax.Value != max)
            rect.OffsetMax.Value = max;
        BrowserParts.SetActive(badge, true);
    }

    private static string Short(FavouriteKind kind) => InventoryScreenLocale.FavouriteBadge(kind).Resolve();

    private (Slot, (Text, RoundedPanel)) BuildBadge(Slot card)
    {
        var host = card.FindChild("ArtFrame", recursive: false) ?? card;
        var badge = host.AddSlot(BadgeName);
        var rect = badge.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.Zero;
        var panel = BrowserParts.Panel(badge, Pink, BadgeHeight * 0.5f, DashTheme.OnAccent.WithAlpha(0.35f), 1f);

        var icon = badge.AddSlot("Star");
        var iconRect = icon.AttachComponent<RectTransform>();
        iconRect.AnchorMin.Value = new float2(0f, 0.5f);
        iconRect.AnchorMax.Value = new float2(0f, 0.5f);
        iconRect.OffsetMin.Value = new float2(BadgePad, -IconSize * 0.5f);
        iconRect.OffsetMax.Value = new float2(BadgePad + IconSize, IconSize * 0.5f);
        var picture = icon.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/star.svg");
        var image = icon.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = DashTheme.OnAccent;

        var label = _parts.Label(badge, string.Empty, DashTheme.FontLabel, DashTheme.OnAccent, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, BadgePad + IconSize + 4f, BadgePad);
        label.Ellipsis.Value = false;
        _badges[badge] = (label, panel);
        return (badge, (label, panel));
    }
}
