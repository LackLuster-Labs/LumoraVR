// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

// report kinds come from the service
// reporting the same world again from one account changes nothing on the server or on screen
internal sealed class WorldReportForm
{
    private const float LabelHeight = 18f;
    private const float PillHeight = 30f;
    private const float PillGap = 6f;
    private const float ReasonHeight = 76f;
    private const float StatusHeight = 20f;

    public static readonly LocaleText Report = "Worlds.Report.Button".AsLocale("Report");
    public static readonly LocaleText Heading = "Worlds.Report.Heading".AsLocale("Report this world");
    public static readonly LocaleText ReasonHint = "Worlds.Report.Reason".AsLocale("Tell staff what is wrong with it.");
    public static readonly LocaleText Send = "Worlds.Report.Send".AsLocale("Send report");
    public static readonly LocaleText Cancel = "Worlds.Report.Cancel".AsLocale("Cancel");
    public static readonly LocaleText NeedKind = "Worlds.Report.NeedKind".AsLocale("Pick what is wrong first.");
    public static readonly LocaleText NeedReason = "Worlds.Report.NeedReason".AsLocale("Say what is wrong, a sentence is enough.");
    public static readonly LocaleText Sending = "Worlds.Report.Sending".AsLocale("Sending…");
    public static readonly LocaleText Thanks = "Worlds.Report.Thanks".AsLocale("Thanks. Staff will take a look.");
    public static readonly LocaleText Copyright = "Worlds.Report.Copyright".AsLocale("Copyright");

    private static readonly (string Code, LocaleText Label)[] Kinds =
    {
        ("harassment", ReportLocale.Harassment), ("hate", ReportLocale.Hate), ("sexual", ReportLocale.Sexual), ("underage", ReportLocale.Underage),
        ("impersonation", ReportLocale.Impersonation), ("spam", ReportLocale.Spam),
        ("self-harm", ReportLocale.SelfHarm), ("copyright", Copyright), ("other", ReportLocale.Other),
    };

    public readonly Slot Root;

    private readonly Worker _owner;
    private readonly Action _dirty;
    private readonly List<(string Code, PillButton Pill)> _pills = new();
    private readonly TextInput _reason;
    private readonly Text _status;
    private string _worldId = string.Empty;
    private string? _kind;
    private bool _busy;
    private int _ticket;

    public WorldReportForm(Worker owner, BrowserParts parts, Slot parent, Action dirty)
    {
        _owner = owner;
        _dirty = dirty;
        Root = parent.AddSlot("Report");
        Root.AttachComponent<RectTransform>();
        Root.AttachComponent<DrawBatchRoot>();
        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = PillGap;
        column.PaddingLeft.Value = DashTheme.GapLarge;
        column.PaddingRight.Value = DashTheme.GapLarge;
        column.PaddingTop.Value = DashTheme.Gap;
        column.PaddingBottom.Value = DashTheme.Gap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        SettingsUI.Panel(Root, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

        var heading = Root.AddSlot("Heading");
        heading.AttachComponent<RectTransform>();
        BrowserParts.Height(heading, LabelHeight);
        parts.Label(heading, Heading.Resolve(), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Semibold);

        var kinds = Root.AddSlot("Kinds");
        kinds.AttachComponent<RectTransform>();
        var wrap = kinds.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = PillGap;
        wrap.LineSpacing.Value = PillGap;
        wrap.RowAlignment.Value = LayoutAlignment.Start;
        foreach (var (code, label) in Kinds)
        {
            string captured = code;
            string text = label.Resolve();
            var pill = parts.AddButton(kinds, text, WidthOf(text), PillHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
                DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickKind(captured));
            pill.Panel.OutlineThickness.Value = DashTheme.OutlineWidth;
            _pills.Add((code, pill));
        }

        var reasonRow = Root.AddSlot("Reason");
        reasonRow.AttachComponent<RectTransform>();
        BrowserParts.Height(reasonRow, ReasonHeight);
        _reason = DashTextField.Attach(reasonRow, parts.Regular, DashTheme.FontBody, ReasonHint.Resolve(), 2000, BigPaint.CardRim);
        _reason.Multiline.Value = true;
        if (reasonRow.FindChild("Text", recursive: false)?.GetComponent<Text>() is { } reasonText)
        {
            reasonText.WordWrap.Value = true;
            reasonText.VerticalAlignment.Value = TextVerticalAlignment.Top;
            SettingsUI.SetOffsets(SettingsUI.Rect(reasonText.Slot), new float2(DashTextField.TextInset, 6f), new float2(-DashTextField.TextInset, -6f));
        }

        var buttons = Root.AddSlot("Buttons");
        buttons.AttachComponent<RectTransform>();
        BrowserParts.Height(buttons, DashTheme.ControlHeight);
        var row = buttons.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = DashTheme.Gap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        parts.AddButton(buttons, Send.Resolve(), 130f, DashTheme.ControlHeight, BigPaint.Main(DashTheme.Accent), BigPaint.Main(DashTheme.Accent, hovered: true), BigPaint.Main(DashTheme.Accent), DashTheme.Text,
            BrowserParts.Weight.Semibold, SendPressed);
        parts.AddButton(buttons, Cancel.Resolve(), 90f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, () => Close());
        var statusSlot = buttons.AddSlot("Status");
        statusSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(statusSlot, 1f, 0f);
        BrowserParts.Height(statusSlot, DashTheme.ControlHeight);
        _status = parts.Label(statusSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular, padLeft: 6f);

        Root.ActiveSelf.Value = false;
    }

    // korean and chinese letters take twice the room of a latin one
    private static float WidthOf(string word)
    {
        float width = 24f;
        foreach (char c in word)
            width += c >= 0x1100 ? 13.4f : 6.6f;
        return MathF.Max(74f, width);
    }

    public bool IsOpen => Root.ActiveSelf.Value;

    public void Open(string worldId)
    {
        _ticket++;
        _worldId = worldId;
        _kind = null;
        _busy = false;
        _reason.Text.Value = string.Empty;
        BrowserParts.SetText(_status, string.Empty);
        PaintKinds();
        BrowserParts.SetActive(Root, true);
        _dirty();
    }

    public void Close()
    {
        _ticket++;
        _busy = false;
        BrowserParts.SetActive(Root, false);
        _dirty();
    }

    private void PickKind(string code)
    {
        _kind = code;
        BrowserParts.SetText(_status, string.Empty);
        PaintKinds();
        _dirty();
    }

    private void PaintKinds()
    {
        foreach (var (code, pill) in _pills)
        {
            bool on = code == _kind;
            if (on)
                pill.SetPaint(BigPaint.On(DashTheme.Accent), BigPaint.On(DashTheme.Accent, hovered: true), BigPaint.On(DashTheme.Accent), DashTheme.Text);
            else
                pill.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim);
            BrowserParts.SetColor(pill.Panel.OutlineColor, on ? BigPaint.OnRim(DashTheme.Accent) : BigPaint.CardRim);
        }
    }

    private void Say(LocaleText text, in color tint) => Say(text.Resolve(), tint);

    private void Say(string text, in color tint)
    {
        BrowserParts.SetText(_status, text);
        BrowserParts.SetColor(_status.Color, tint);
        _dirty();
    }

    private void SendPressed()
    {
        string reason = _reason.Text.Value?.Trim() ?? string.Empty;
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        if (!client.IsAuthenticated)
        {
            Say(PublishedWorldWords.SignedOut, DashTheme.Warning);
            return;
        }
        if (_kind == null)
        {
            Say(NeedKind, DashTheme.Warning);
            return;
        }
        if (reason.Length == 0)
        {
            Say(NeedReason, DashTheme.Warning);
            return;
        }
        _busy = true;
        Say(Sending, DashTheme.TextDim);
        string world = _worldId;
        string kind = _kind;
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            var sent = await client.ReportPublishedWorld(world, kind, reason);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (sent.Failed)
            {
                Say(PublishedWorldWords.Problem(sent.Error, sent.Message), DashTheme.Warning);
                return;
            }
            Say(Thanks, DashTheme.Positive);
        });
    }
}
