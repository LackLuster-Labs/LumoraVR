// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickWorldPage
{
    private const float FactHeight = 24f;
    private const float TagHeight = 28f;
    private const float FormHeight = 280f;

    private bool _moreOpen;
    private Slot? _facts;
    private readonly List<(Slot Slot, Text Name, Text Value)> _factLines = new();
    private Text? _tagHead;
    private readonly List<(Slot Slot, BigAction Button, string Tag)> _tags = new();
    private BigAction? _report;
    private BigAction? _serverCopy;
    private DateTime _copiedUntil;
    private bool _copyFailed;
    private Slot? _formHost;
    private WorldReportForm? _form;
    private int _factCount;
    private float _formTall = FormHeight;

    internal bool MoreOpen => _moreOpen;
    internal BigAction? ReportButton => _report;
    internal WorldReportForm? ReportForm => _form;

    public List<string> FactsShown
    {
        get
        {
            var facts = new List<string>();
            foreach (var (slot, name, value) in _factLines)
            {
                if (slot.ActiveSelf.Value)
                    facts.Add(name.Content.Value + " " + value.Content.Value);
            }
            return facts;
        }
    }

    internal IReadOnlyList<(Slot Slot, BigAction Button, string Tag)> TagButtons => _tags;

    private void BuildMore(Dashboard dash, Slot body)
    {
        _facts = Part(body, "Facts");
        _facts.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_facts, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var head = SettingsUI.Label(_facts, "Head", Semibold(dash), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad, -(CardPad + 20f)), new float2(-CardPad, -CardPad));
        head.HitTarget.Value = false;
        LocaleTextRegistry.Bind(head, QuickWorldLocale.FactsTitle);
        for (int i = 0; i < 5; i++)
        {
            float top = CardPad + 28f + i * FactHeight;
            var slot = SettingsUI.Child(_facts, "Fact" + i, new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad, -(top + FactHeight)), new float2(-CardPad, -top));
            var name = SettingsUI.Label(slot, "Name", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
                float2.Zero, new float2(0.45f, 1f), float2.Zero, float2.Zero).Shrinks();
            name.HitTarget.Value = false;
            var value = SettingsUI.Label(slot, "Value", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                new float2(0.45f, 0f), float2.One, new float2(8f, 0f), float2.Zero).Shrinks();
            value.HitTarget.Value = false;
            _factLines.Add((slot, name, value));
        }
        _tagHead = SettingsUI.Label(_facts, "TagHead", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero).Shrinks();
        _tagHead.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_tagHead, QuickWorldLocale.FactTags);
        _facts.ActiveSelf.Value = false;
        _serverCopy = new BigAction(dash, Part(body, "CopyUrl"), "copy", ServerWorldUrl.Label, ActionColour.Of(ActionColour.CopyWorldUrl), BigAction.Look.Plain, PressCopyUrl, centred: true);
        _serverCopy.Slot.ActiveSelf.Value = false;
        _report = new BigAction(dash, Part(body, "Report"), "alert", WorldReportForm.Report, ActionColour.Of(ActionColour.Report), BigAction.Look.Plain, PressReport, centred: true);
        _report.Slot.ActiveSelf.Value = false;
        _formHost = Part(body, "FormHost");
        _formHost.ActiveSelf.Value = false;
    }

    private void PressMore()
    {
        if (_moreOpen)
            CloseMore();
        else
            _moreOpen = true;
        _relay = true;
        Poll();
    }

    private bool CloseMore()
    {
        if (!_moreOpen)
            return false;
        _moreOpen = false;
        _form?.Close();
        _relay = true;
        return true;
    }

    private void PressReport()
    {
        if (_entry?.WorldId is not { } worldId || Dash is not { } dash)
            return;
        if (Rich && _form is { IsOpen: true })
        {
            _form.Close();
            _relay = true;
            Poll();
            return;
        }
        if (_form == null)
        {
            var column = _formHost!.AttachComponent<VerticalLayout>();
            column.StretchWidth.Value = true;
            column.StretchHeight.Value = false;
            var parts = new BrowserParts { Regular = Regular(dash), Semibold = Semibold(dash), Bold = Bold(dash) };
            _form = new WorldReportForm(this, parts, _formHost, () => _relay = true);
        }
        _form.Open(worldId);
        if (Rich)
        {
            _openedAt = DateTime.UtcNow;
            _relay = true;
        }
        Poll();
    }

    private void PressCopyUrl()
    {
        if (_entry is not { } entry || UrlOf(entry) is not { } url)
            return;
        bool copied = ServerWorldUrl.Copy(url);
        if (Rich)
        {
            Worlds?.Say((copied ? ServerWorldUrl.Copied : ServerWorldUrl.Failed).Resolve(), warn: !copied);
            return;
        }
        _copyFailed = !copied;
        _copiedUntil = DateTime.UtcNow.AddSeconds(2);
        Poll();
        World?.RunInSeconds(2.1f, Poll);
    }

    // a world open here goes by what it was opened from, a published one by its id, your own save by its place - xlinka
    internal static string? UrlOf(QuickWorldEntry entry)
    {
        if (entry.Open is { IsDestroyed: false } open)
            return ServerWorldUrl.For(open);
        if (entry.Published)
            return WorldDirectory.RefusalOf(entry.WorldId!) == null ? ServerWorldUrl.Published(entry.WorldId!) : null;
        if (entry.IsSave && InventorySync.Account is { Length: > 0 } me)
            return ServerWorldUrl.Item(me, entry.ItemFolder ?? Inventory.Root, entry.ItemId!);
        return null;
    }

    private void PollMore(QuickWorldEntry entry)
    {
        bool reporting = _moreOpen && _form?.IsOpen == true;
        Show(_facts!, _moreOpen && !reporting && entry.Published);
        Show(_report!.Slot, _moreOpen && !reporting && entry.Published);
        Show(_serverCopy!.Slot, _moreOpen && !reporting && UrlOf(entry) != null);
        bool flipped = DateTime.UtcNow < _copiedUntil;
        _serverCopy.Set(!flipped ? ServerWorldUrl.Label : _copyFailed ? ServerWorldUrl.FailedShort : ServerWorldUrl.CopiedShort,
            !flipped ? "copy" : _copyFailed ? "alert" : "check");
        Show(_formHost!, reporting);
        _more!.Set(_moreOpen ? QuickLocale.Back : QuickWorldLocale.More, _moreOpen ? "back" : "more");
        if (!_moreOpen)
            return;
        // the form only knows its height after a layout because its choices wrap
        if (reporting && SettingsUI.Rect(_form!.Root).ArrangedRect.height is > 120f and var tall && MathF.Abs(tall - _formTall) > 0.5f)
        {
            _formTall = tall;
            _relay = true;
        }
        int at = 0;
        void Fact(in LocaleText name, string value)
        {
            if (at >= _factLines.Count || value.Length == 0)
                return;
            var line = _factLines[at++];
            Show(line.Slot, true);
            ListingStyle.SetText(line.Name, name.Resolve());
            ListingStyle.SetText(line.Value, value);
        }
        var record = entry.Record;
        var culture = PlayerCulture.Current;
        Fact(QuickWorldLocale.FactVisits, entry.Visits.ToString("N0", culture));
        if (record != null)
        {
            Fact(QuickWorldLocale.FactLikes, record.Likes.ToString("N0", culture));
            Fact(QuickWorldLocale.FactPublished, PlayerCulture.Day(record.FirstPublishedAt ?? record.CreatedAt));
            Fact(QuickWorldLocale.FactChanged, PlayerCulture.Day(record.UpdatedAt));
        }
        Fact(QuickWorldLocale.FactDevice, WorldBrowsing.WorldBrowsingWords.Platform(entry.Platform));
        if (at != _factCount)
        {
            _factCount = at;
            _relay = true;
        }
        for (int i = at; i < _factLines.Count; i++)
            Show(_factLines[i].Slot, false);
        ShowTags(record?.Tags);
    }

    private void ShowTags(IReadOnlyList<string>? tags)
    {
        int count = tags?.Count ?? 0;
        bool same = count == _tags.Count;
        for (int i = 0; same && i < count; i++)
            same = _tags[i].Tag == tags![i];
        Show(_tagHead!.Slot, count > 0);
        if (same)
            return;
        foreach (var (slot, _, _) in _tags)
            slot.Destroy();
        _tags.Clear();
        for (int i = 0; i < count; i++)
        {
            string tag = tags![i];
            string word = WorldTagWords.Label(tag);
            var slot = Part(_facts!, "Tag" + i);
            var button = new BigAction(Dash!, slot, string.Empty, LocaleText.Plain(word), DashTheme.TextDim, BigAction.Look.Plain, () => SearchFor?.Invoke(tag), centred: true);
            _tags.Add((slot, button, tag));
        }
        _relay = true;
    }

    private float LayMore(float x, float y, float width)
    {
        if (!_moreOpen)
            return y;
        if (_formHost!.ActiveSelf.Value)
            return Place(_formHost, x, y, width, _formTall);
        if (!_facts!.ActiveSelf.Value)
            return _serverCopy!.Slot.ActiveSelf.Value ? Place(_serverCopy.Slot, x, y, width, BigAction.Height) : y;
        float inner = CardPad + 28f + _factCount * FactHeight;
        if (_tags.Count > 0)
        {
            inner += 8f;
            SettingsUI.Place(_tagHead!.Slot, CardPad, inner, width - CardPad * 2f, 18f);
            inner += 24f;
            float at = 0f;
            float room = width - CardPad * 2f;
            foreach (var (slot, button, _) in _tags)
            {
                float wide = MathF.Min(room, button.Word.Length * 7.4f + 26f);
                if (at > 0f && at + wide > room)
                {
                    at = 0f;
                    inner += TagHeight + 6f;
                }
                SettingsUI.Place(slot, CardPad + at, inner, wide, TagHeight);
                at += wide + 6f;
            }
            inner += TagHeight;
        }
        y = Place(_facts!, x, y, width, inner + CardPad);
        if (!_serverCopy!.Slot.ActiveSelf.Value)
            return Place(_report!.Slot, x, y, width, BigAction.Height);
        // side by side, two centred ones stacked start their icons at different x - xlinka
        float half = (width - 8f) * 0.5f;
        Place(_serverCopy.Slot, x, y, half, BigAction.Height);
        return Place(_report!.Slot, x + half + 8f, y, half, BigAction.Height);
    }
}
