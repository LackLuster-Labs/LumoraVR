// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one card over the market page, an item or a store. the same kinds the world reports use, copyright first since a
// ripped avatar put up as someone's own is the one this place will see most
internal sealed class MarketReportForm
{
    private const float Width = 460f;
    private const float Pad = 18f;
    private const float FieldTall = 70f;

    public static readonly LocaleText ItemHeading = "Market.Report.Item".AsLocale("Report this item");
    public static readonly LocaleText StoreHeading = "Market.Report.Store".AsLocale("Report this store");

    private static readonly (string Code, LocaleText Label)[] Kinds =
    {
        ("copyright", WorldReportForm.Copyright), ("sexual", ReportLocale.Sexual), ("hate", ReportLocale.Hate),
        ("impersonation", ReportLocale.Impersonation), ("spam", ReportLocale.Spam), ("other", ReportLocale.Other),
    };

    public readonly Slot Slot;
    private readonly Worker _owner;
    private readonly Slot _card;
    private readonly Text _heading;
    private readonly Text _status;
    private readonly TextInput _reason;
    private readonly List<(string Code, PickChip Chip)> _chips = new();
    private readonly BigAction _send;
    private readonly BigAction _cancel;
    private string _target = string.Empty;
    private bool _store;
    private string? _kind;
    private bool _busy;

    public bool Open => Slot.ActiveSelf.Value;

    public MarketReportForm(Worker owner, Dashboard dash, Slot area)
    {
        _owner = owner;
        Slot = SettingsUI.Fill(area, "Report");
        Slot.OrderOffset.Value = 40;
        Slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(Slot, DashTheme.ModalScrim, color.Transparent, 0f);
        Slot.AttachComponent<PointerElement>().Pressed += _ => Close();
        _card = SettingsUI.Child(Slot, "Card", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        _card.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_card, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        _card.AttachComponent<PointerElement>();
        var bold = dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target;
        _heading = SettingsUI.Label(_card, "Heading", bold, 18f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(Pad + 24f)), new float2(-Pad, -Pad));
        _heading.HitTarget.Value = false;
        var sub = SettingsUI.Label(_card, "Sub", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(Pad + 44f)), new float2(-Pad, -(Pad + 26f)));
        sub.HitTarget.Value = false;
        LocaleTextRegistry.Bind(sub, ReportLocale.Sub);
        foreach (var (code, label) in Kinds)
            _chips.Add((code, new PickChip(dash, _card, "Kind " + code, label.Resolve(), ActionColour.Of(ActionColour.Report), () => Pick(code))));
        var field = SettingsUI.Child(_card, "Reason", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _reason = DashTextField.Attach(field, dash.Font.Target, DashTheme.FontSmall, WorldReportForm.ReasonHint.Resolve(), 1000);
        _status = SettingsUI.Label(_card, "Status", dash.Font.Target, 12.5f, DashTheme.Warning, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0f), new float2(Pad, Pad + BigAction.Height + 8f), new float2(-Pad, Pad + BigAction.Height + 26f));
        _status.HitTarget.Value = false;
        _cancel = new BigAction(dash, SettingsUI.Child(_card, "Cancel", float2.Zero, float2.Zero, new float2(Pad, Pad), new float2(Pad + 120f, Pad + BigAction.Height)),
            string.Empty, WorldReportForm.Cancel, DashTheme.TextDim, BigAction.Look.Plain, Close, centred: true);
        _send = new BigAction(dash, SettingsUI.Child(_card, "Send", new float2(1f, 0f), new float2(1f, 0f), new float2(-(Pad + 150f), Pad), new float2(-Pad, Pad + BigAction.Height)),
            "alert", WorldReportForm.Send, ActionColour.Of(ActionColour.Report), BigAction.Look.Main, Send, centred: true);
        Slot.ActiveSelf.Value = false;
    }

    public void Show(string target, bool store)
    {
        _target = target;
        _store = store;
        _kind = null;
        _busy = false;
        _reason.Text.Value = string.Empty;
        ListingStyle.SetText(_status, string.Empty);
        LocaleTextRegistry.Bind(_heading, store ? StoreHeading : ItemHeading);
        foreach (var (_, chip) in _chips)
            chip.Pick(false);
        ListingStyle.SetActive(Slot, true);
        Lay();
    }

    public void Close() => ListingStyle.SetActive(Slot, false);

    private void Pick(string code)
    {
        _kind = code;
        foreach (var (each, chip) in _chips)
            chip.Pick(each == code);
    }

    private void Lay()
    {
        float inner = Width - Pad * 2f;
        float chips = PickChip.Flow(ChipList(), Pad, Pad + 56f, inner);
        float fieldTop = Pad + 56f + chips + 12f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_reason.Slot), new float2(Pad, -(fieldTop + FieldTall)), new float2(-Pad, -fieldTop));
        float tall = fieldTop + FieldTall + 34f + BigAction.Height + Pad;
        SettingsUI.SetOffsets(SettingsUI.Rect(_card), new float2(-Width * 0.5f, -tall * 0.5f), new float2(Width * 0.5f, tall * 0.5f));
    }

    private IEnumerable<PickChip> ChipList()
    {
        foreach (var (_, chip) in _chips)
            yield return chip;
    }

    private void Send()
    {
        if (_busy)
            return;
        string reason = (_reason.Text.Value ?? string.Empty).Trim();
        if (_kind == null || reason.Length == 0)
        {
            LocaleTextRegistry.Bind(_status, _kind == null ? WorldReportForm.NeedKind : WorldReportForm.NeedReason);
            return;
        }
        var client = Engine.Current?.CDNClient;
        if (client is not { IsAuthenticated: true })
        {
            LocaleTextRegistry.Bind(_status, ReportLocale.SignInToReport);
            return;
        }
        _busy = true;
        LocaleTextRegistry.Bind(_status, WorldReportForm.Sending);
        string target = _target, kind = _kind;
        bool store = _store;
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = store ? await client.ReportMarketStore(target, kind, reason).ConfigureAwait(false)
                : await client.ReportMarketListing(target, kind, reason).ConfigureAwait(false);
            await WorldContext.ToWorld();
            _busy = false;
            if (answer.Success)
            {
                LocaleTextRegistry.Bind(_status, WorldReportForm.Thanks);
                ListingStyle.SetTextColor(_status, DashTheme.Positive);
                return;
            }
            ListingStyle.SetTextColor(_status, DashTheme.Warning);
            ListingStyle.SetText(_status, Market.MarketWords.Problem(answer.Error, answer.Message));
        });
    }
}
