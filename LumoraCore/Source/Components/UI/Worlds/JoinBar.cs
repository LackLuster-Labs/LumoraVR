// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// the foot of the worlds screen while a join is under way, waiting or failed. it always says where you are going and
// always has a way out. a failure keeps the host's own words under a plain headline and offers what can be tried
internal sealed class JoinBar
{
    public const float Height = 56f;
    private const float BarHeight = 4f;

    private static readonly LocaleText CancelLabel = "Worlds.JoinBar.Cancel".AsLocale("Cancel");
    private static readonly LocaleText StopLabel = "Worlds.JoinBar.StopWaiting".AsLocale("Stop waiting");
    private static readonly LocaleText RetryLabel = "Worlds.JoinBar.Retry".AsLocale("Try again");
    private static readonly LocaleText WaitLabel = "Worlds.JoinBar.Wait".AsLocale("Wait for a place");
    private static readonly LocaleText OwnLabel = "Worlds.JoinBar.Own".AsLocale("Start my own");
    private static readonly LocaleText DismissLabel = "Worlds.JoinBar.Dismiss".AsLocale("Dismiss");

    private static LocaleText JoiningTitle(string name) => "Worlds.JoinBar.Joining".AsLocale("Joining '{0}'", name);
    private static LocaleText JoiningLine(string stage, int percent) => "Worlds.JoinBar.Stage".AsLocale("{0} · {1}%", stage, percent);
    private static LocaleText WaitingTitle(string name) => "Worlds.JoinBar.WaitingTitle".AsLocale("Waiting for a place in '{0}'", name);
    private static LocaleText WaitingLine(int people, int capacity) => "Worlds.JoinBar.WaitingLine".AsLocale(
        "{0}/{1} now. You join as soon as the list shows a free place, nobody holds one for you.", people, capacity);
    private static LocaleText FailedTitle(string title, string name) => "Worlds.JoinBar.FailedTitle".AsLocale("{0}: '{1}'", title, name);

    public readonly Slot Root;
    public Action? Cancel;
    public Action? Retry;
    public Action? Wait;
    public Action? StartOwn;
    public Action? Dismiss;

    private readonly RoundedPanel _panel;
    private readonly Text _title;
    private readonly Text _line;
    private readonly Slot _track;
    private readonly RectTransform _fillRect;
    private readonly PillButton _cancel;
    private readonly PillButton _retry;
    private readonly PillButton _wait;
    private readonly PillButton _own;
    private readonly PillButton _dismiss;
    private string _signature = string.Empty;

    public JoinBar(BrowserParts parts, Slot parent)
    {
        Root = parent.AddSlot("JoinBar");
        Root.AttachComponent<RectTransform>();
        Root.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(Root, Height);
        _panel = BrowserParts.Panel(Root, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, 1.5f);

        var text = Root.AddSlot("Text");
        var textRect = text.AttachComponent<RectTransform>();
        BrowserParts.Fill(textRect);
        textRect.OffsetMin.Value = new float2(16f, 8f);
        textRect.OffsetMax.Value = new float2(-440f, -8f);
        var titleSlot = text.AddSlot("Title");
        BrowserParts.PinTop(titleSlot.AttachComponent<RectTransform>(), 0f, 20f);
        _title = parts.Label(titleSlot, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold);
        var lineSlot = text.AddSlot("Line");
        BrowserParts.PinBottom(lineSlot.AttachComponent<RectTransform>(), 0f, 18f);
        _line = parts.Label(lineSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);

        _track = Root.AddSlot("Progress");
        BrowserParts.PinBottom(_track.AttachComponent<RectTransform>(), 2f, BarHeight, 14f);
        BrowserParts.Panel(_track, new color(1f, 1f, 1f, 0.06f), 2f);
        var fill = _track.AddSlot("Fill");
        _fillRect = fill.AttachComponent<RectTransform>();
        _fillRect.AnchorMin.Value = float2.Zero;
        _fillRect.AnchorMax.Value = new float2(0f, 1f);
        _fillRect.OffsetMin.Value = float2.Zero;
        _fillRect.OffsetMax.Value = float2.Zero;
        BrowserParts.Panel(fill, ActionColour.Of(ActionColour.Join), 2f);

        var buttons = Root.AddSlot("Buttons");
        var buttonsRect = buttons.AttachComponent<RectTransform>();
        buttonsRect.AnchorMin.Value = new float2(1f, 0.5f);
        buttonsRect.AnchorMax.Value = new float2(1f, 0.5f);
        buttonsRect.OffsetMin.Value = new float2(-430f, -DashTheme.ControlHeight * 0.5f);
        buttonsRect.OffsetMax.Value = new float2(-12f, DashTheme.ControlHeight * 0.5f);
        var row = buttons.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = DashTheme.Gap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = true;
        row.MainAlignment.Value = MainAxisAlignment.End;

        PillButton Add(LocaleText label, float width, Func<Action?> press)
        {
            var pill = parts.AddButton(buttons, label.Resolve(), width, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, () => press()?.Invoke());
            LocaleTextRegistry.Bind(pill.Text, label);
            pill.SetActive(false);
            return pill;
        }
        _retry = Add(RetryLabel, 96f, () => Retry);
        _wait = Add(WaitLabel, 128f, () => Wait);
        _own = Add(OwnLabel, 112f, () => StartOwn);
        _cancel = Add(CancelLabel, 96f, () => Cancel);
        _dismiss = Add(DismissLabel, 88f, () => Dismiss);
        ActionPaint.Solid(_retry, ActionColour.Join);
        ActionPaint.Soft(_wait, ActionColour.Join);
        ActionPaint.Soft(_own, ActionColour.Host);
        ActionPaint.Plain(_cancel);
        ActionPaint.Plain(_dismiss);

        Root.ActiveSelf.Value = false;
    }

    public bool Shown => Root.ActiveSelf.Value;

    public string TitleText => _title.Content.Value ?? string.Empty;

    public string LineText => _line.Content.Value ?? string.Empty;

    public bool Offers(string what) => what switch
    {
        "cancel" => _cancel.Root.ActiveSelf.Value,
        "retry" => _retry.Root.ActiveSelf.Value,
        "wait" => _wait.Root.ActiveSelf.Value,
        "own" => _own.Root.ActiveSelf.Value,
        "dismiss" => _dismiss.Root.ActiveSelf.Value,
        _ => false,
    };

    public Slot? ButtonSlot(string what) => what switch
    {
        "cancel" => _cancel.Root,
        "retry" => _retry.Root,
        "wait" => _wait.Root,
        "own" => _own.Root,
        "dismiss" => _dismiss.Root,
        _ => null,
    };

    // true when it appeared or went, the screen re-lays then. canOwn says the failed world can be started here
    public bool Sync(bool canOwn)
    {
        var stage = JoinFlow.Stage;
        bool show = stage != JoinStage.Idle;
        bool changed = Root.ActiveSelf.Value != show;
        BrowserParts.SetActive(Root, show);
        if (!show)
        {
            _signature = string.Empty;
            return changed;
        }

        switch (stage)
        {
            case JoinStage.Joining:
            {
                int percent = (int)(JoinFlow.Progress * 100f);
                BrowserParts.SetText(_title, JoiningTitle(JoinFlow.WorldName).Resolve());
                BrowserParts.SetText(_line, JoiningLine(JoinFlow.StageText, percent).Resolve());
                BrowserParts.SetColor(_title.Color, DashTheme.Text);
                BrowserParts.SetActive(_track, true);
                var anchor = new float2(System.Math.Clamp(JoinFlow.Progress, 0.02f, 1f), 1f);
                if (_fillRect.AnchorMax.Value != anchor)
                    _fillRect.AnchorMax.Value = anchor;
                Buttons(cancel: true);
                BrowserParts.SetOutline(_panel, ActionColour.Of(ActionColour.Join).WithAlpha(0.6f), 1.5f);
                break;
            }
            case JoinStage.Waiting:
            {
                var target = JoinFlow.WaitingFor;
                BrowserParts.SetText(_title, WaitingTitle(target?.Name ?? string.Empty).Resolve());
                BrowserParts.SetText(_line, WaitingLine(target?.ActiveUsers ?? 0, target?.MaxUsers ?? 0).Resolve());
                BrowserParts.SetColor(_title.Color, DashTheme.Text);
                BrowserParts.SetActive(_track, false);
                Buttons(cancel: true);
                _cancel.SetLabel(StopLabel.Resolve());
                BrowserParts.SetOutline(_panel, DashTheme.Warning.WithAlpha(0.6f), 1.5f);
                break;
            }
            case JoinStage.Failed:
            {
                var failure = JoinFlow.Failure;
                if (failure == null)
                    break;
                BrowserParts.SetText(_title, FailedTitle(failure.Title, failure.WorldName).Resolve());
                string said = failure.Detail.Trim();
                string detail = said.Length == 0 || said == failure.Title ? failure.Hint
                    : said + (said.EndsWith('.') || said.EndsWith('!') || said.EndsWith('?') ? " " : ". ") + failure.Hint;
                BrowserParts.SetText(_line, detail);
                BrowserParts.SetColor(_title.Color, DashTheme.Warning);
                BrowserParts.SetActive(_track, false);
                bool again = JoinFlow.FailedTarget != null;
                bool full = failure.Problem == JoinProblem.Full;
                bool retry = again && failure.Problem is JoinProblem.CantReach or JoinProblem.Other or JoinProblem.Closed or JoinProblem.NoAccess;
                Buttons(cancel: false, retry: retry && !full, wait: again && full,
                    own: canOwn && failure.Problem is JoinProblem.Full or JoinProblem.Closed or JoinProblem.NoAccess, dismiss: true);
                BrowserParts.SetOutline(_panel, DashTheme.Warning.WithAlpha(0.7f), 1.5f);
                break;
            }
        }
        return changed;
    }

    private void Buttons(bool cancel, bool retry = false, bool wait = false, bool own = false, bool dismiss = false)
    {
        _cancel.SetActive(cancel);
        if (cancel)
            _cancel.SetLabel(CancelLabel.Resolve());
        _retry.SetActive(retry);
        _wait.SetActive(wait);
        _own.SetActive(own);
        _dismiss.SetActive(dismiss);
    }
}
