// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Templates;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickStartPage : QuickPage
{
    private const float PadTop = 16f;
    private const float HeadHeight = 40f;
    private const float Side = 20f;
    private const float Gap = 12f;
    private const float BarHeight = 102f;
    private const float BarHeightStacked = 190f;
    private const float BarHeightShort = 64f;
    // a phone on its side, the cards need the height more than the words do
    private const float ShortUnder = 360f;
    private const float GoShort = 44f;
    private const float StackUnder = 620f;
    private const float PickerWidth = 440f;

    private readonly object _gate = new();
    private readonly List<QuickWorldEntry> _offered = new();
    private BigTitleRow? _head;
    private Slot? _gridHost;
    private QuickWorldGrid? _grid;
    private Slot? _bar;
    private QuickAccessPicker? _access;
    private BigGoButton? _go;
    private QuickWorldEntry? _picked;
    private Task<string?>? _starting;
    private string? _failure;
    private int _drawn = -1;
    private float2 _laidFor;
    private bool _short;

    internal Action? GoBack;

    public override LocaleText Title => QuickWorldLocale.StartTitle;

    internal QuickWorldGrid? Grid => _grid;
    internal BigTitleRow? Head => _head;
    internal QuickAccessPicker? AccessPicker => _access;
    internal BigGoButton? GoButton => _go;
    internal QuickWorldEntry? Picked => _picked;

    protected override void Build(Slot root, Dashboard dash)
    {
        var head = SettingsUI.Child(root, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + HeadHeight)), new float2(-Side, -PadTop));
        _head = new BigTitleRow(dash, head, () => GoBack?.Invoke());
        _gridHost = SettingsUI.Fill(root, "Grid", Side, BarHeight, Side, PadTop + HeadHeight + Gap);
        _grid = new QuickWorldGrid(dash, _gridHost, Menu!.WorldFeed, Line, Pick, () => Menu?.WorldFeed.Further(QuickWorldFeed.List.Mine));

        _bar = SettingsUI.Child(root, "Bar", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, BarHeight));
        var rule = SettingsUI.Child(_bar, "Rule", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -1f), float2.Zero);
        rule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        _access = new QuickAccessPicker(dash, SettingsUI.Child(_bar, "Who", float2.Zero, float2.Zero, float2.Zero, float2.Zero), () => Poll());
        _go = new BigGoButton(dash, SettingsUI.Child(_bar, "Go", float2.Zero, float2.Zero, float2.Zero, float2.Zero), "forward",
            ActionColour.Of(ActionColour.Host), PressGo, () => { });
    }

    private static string Line(QuickWorldEntry entry)
        => entry.Template != null ? QuickWorldWords.TemplateLine(entry.Template) : QuickWorldWords.MineLine(entry);

    private void Pick(QuickWorldEntry entry)
    {
        _picked = entry;
        lock (_gate)
            _failure = null;
        _grid!.PickedKey = entry.Key;
        Poll();
    }

    private void PressGo()
    {
        if (_picked is not { } entry || _access == null || _starting is { IsCompleted: false })
            return;
        lock (_gate)
            _failure = null;
        var ui = World;
        _starting = QuickWorldJoin.Open(entry, _access.Level);
        _starting.ContinueWith(task =>
        {
            string? why = task.IsCompletedSuccessfully ? task.Result : PublishedWorldWords.Failed.Resolve();
            if (why != null)
            {
                lock (_gate)
                    _failure = QuickWorldLocale.StartFailed(why).Resolve();
                return;
            }
            ui?.RunSynchronously(QuickActions.CloseDash);
        }, TaskScheduler.Default);
        Poll();
    }

    protected override void OnShown()
    {
        Menu?.WorldFeed.Show(QuickWorldFeed.List.Mine);
        _drawn = -1;
    }

    protected internal override bool Back()
    {
        GoBack?.Invoke();
        return true;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Built && RectTransform?.ArrangedRect is { width: > 101f } rect && (rect.width != _laidFor.x || rect.height != _laidFor.y))
            Lay(rect.width, rect.height);
    }

    protected override void Poll()
    {
        var feed = Menu?.WorldFeed;
        if (feed == null || _grid == null)
            return;
        _head!.Set(QuickWorldLocale.StartTitle.Resolve(), _short ? string.Empty : QuickWorldLocale.StartLine.Resolve(), back: true);
        int version = feed.Version;
        if (version != _drawn)
        {
            _drawn = version;
            Offer(feed);
        }
        _grid.Refresh();
        _access!.Refresh();
        string? failure;
        lock (_gate)
            failure = _failure;
        bool busy = _starting is { IsCompleted: false };
        string name = _picked?.Name ?? string.Empty;
        _go!.Set((busy ? QuickWorldLocale.Starting(name) : QuickWorldLocale.StartGo(name)).Resolve(), failure ?? string.Empty,
            available: _picked != null && !busy, warning: failure != null);
    }

    private void Offer(QuickWorldFeed feed)
    {
        _offered.Clear();
        foreach (var template in WorldTemplates.AvailableTemplates)
            _offered.Add(QuickWorldEntry.FromTemplate(template, WorldsLocale.Template(template).Resolve(), QuickWorldWords.TemplateIcon(template)));
        if (feed.SignedIn)
            _offered.AddRange(feed.Entries(QuickWorldFeed.List.Mine));
        if (_picked != null)
            _picked = _offered.Find(e => e.Key == _picked.Key) ?? _picked;
        _picked ??= _offered[0];
        _grid!.Set(new List<QuickWorldEntry>(_offered), feed.HasMore(QuickWorldFeed.List.Mine));
        _grid.PickedKey = _picked.Key;
    }

    private void Lay(float width, float height)
    {
        _laidFor = new float2(width, height);
        if (_head == null)
            return;
        bool stacked = width < StackUnder;
        _short = !stacked && height < ShortUnder;
        float bar = stacked ? BarHeightStacked : _short ? BarHeightShort : BarHeight;
        float room = width - Side * 2f;
        _head.Set(QuickWorldLocale.StartTitle.Resolve(), _short ? string.Empty : QuickWorldLocale.StartLine.Resolve(), back: true);
        _head.Layout(room);
        float top = PadTop + _head.Height + Gap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_gridHost!), new float2(Side, bar), new float2(-Side, -top));
        SettingsUI.SetOffsets(SettingsUI.Rect(_bar!), float2.Zero, new float2(0f, bar));
        _grid!.Layout(room, MathF.Max(40f, height - top - bar));
        float picker = stacked ? room : MathF.Min(PickerWidth, room * 0.56f);
        _access!.SetShort(_short);
        SettingsUI.Place(_access.Slot, Side, _short ? (bar - QuickAccessPicker.ShortHeight) * 0.5f : 12f, picker, _short ? QuickAccessPicker.ShortHeight : QuickAccessPicker.Height);
        if (_short)
            SettingsUI.Place(_go!.Slot, Side + picker + 20f, (bar - GoShort) * 0.5f, room - picker - 20f, GoShort);
        else if (stacked)
            SettingsUI.Place(_go!.Slot, Side, 12f + QuickAccessPicker.Height + 8f, room, BigGoButton.Height);
        else
            SettingsUI.Place(_go!.Slot, Side + picker + 20f, 15f, room - picker - 20f, BigGoButton.Height);
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }
}
