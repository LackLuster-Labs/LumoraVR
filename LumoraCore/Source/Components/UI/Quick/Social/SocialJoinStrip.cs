// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// shows a join that is running, waiting for a place or failed. a join pressed here closes the menu once it lands
internal sealed class SocialJoinStrip
{
    public const float Height = 52f;
    private const float Track = 3f;

    private static readonly LocaleText CancelLabel = "Worlds.JoinBar.Cancel".AsLocale("Cancel");
    private static readonly LocaleText StopLabel = "Worlds.JoinBar.StopWaiting".AsLocale("Stop waiting");
    private static readonly LocaleText RetryLabel = "Worlds.JoinBar.Retry".AsLocale("Try again");
    private static readonly LocaleText WaitLabel = "Worlds.JoinBar.Wait".AsLocale("Wait for a place");
    private static readonly LocaleText OwnLabel = "Worlds.JoinBar.Own".AsLocale("Start my own");
    private static readonly LocaleText DismissLabel = "Worlds.JoinBar.Dismiss".AsLocale("Dismiss");
    private static LocaleText Joining(string name) => "Worlds.JoinBar.Joining".AsLocale("Joining '{0}'", name);
    private static LocaleText Stage(string stage, int percent) => "Worlds.JoinBar.Stage".AsLocale("{0} · {1}%", stage, percent);
    private static LocaleText Waiting(string name) => "Worlds.JoinBar.WaitingTitle".AsLocale("Waiting for a place in '{0}'", name);
    private static LocaleText WaitingLine(int people, int capacity) => "Worlds.JoinBar.WaitingLine".AsLocale(
        "{0}/{1} now. You join as soon as the list shows a free place, nobody holds one for you.", people, capacity);

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly Text _title;
    private readonly Text _line;
    private readonly Slot _track;
    private readonly RectTransform _fill;
    private readonly SocialChip _first;
    private readonly SocialChip _second;
    // starts your own session when the joined one is full or closed, null where a world cant be started
    private readonly SocialChip? _own;
    private string? _going;

    public bool Shown => Slot.ActiveSelf.Value;
    public string TitleShown => _title.Content.Value;
    public string LineShown => _line.Content.Value;
    public SocialChip First => _first;
    public SocialChip Second => _second;
    public SocialChip? Own => _own;

    public SocialJoinStrip(Dashboard dash, Slot host, Action? own = null)
    {
        Slot = host;
        host.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(host, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusCard);
        var row = QuickCentre.Row(host, "Row", 10f, MainAxisAlignment.Start, 14f, 10f);
        var lines = QuickCentre.Lines(row, "Lines", 3f);
        SocialLay.Wide(lines, 60f);
        _title = QuickCentre.Word(lines, "Title", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall + 1f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
        _line = QuickCentre.Word(lines, "Line", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();
        if (own != null)
        {
            _own = new SocialChip(dash, row, "Own", _ => own());
            _own.Show(false);
        }
        _first = new SocialChip(dash, row, "First", _ => PressFirst());
        _second = new SocialChip(dash, row, "Second", _ => JoinFlow.Dismiss());
        _track = SettingsUI.Child(host, "Track", float2.Zero, new float2(1f, 0f), new float2(14f, 4f), new float2(-14f, 4f + Track));
        SettingsUI.Panel(_track, DashTheme.Field, color.Transparent, Track * 0.5f);
        var fill = SettingsUI.Child(_track, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(fill, ActionColour.Of(ActionColour.Join), color.Transparent, Track * 0.5f);
        _fill = SettingsUI.Rect(fill);
        host.ActiveSelf.Value = false;
    }

    public void Pressed(string? session) => _going = session;

    // the page went away or the menu closed, so arriving must not close anything
    public void Drop() => _going = null;

    private void PressFirst()
    {
        if (JoinFlow.Stage != JoinStage.Failed)
        {
            _going = null;
            JoinFlow.Cancel();
            return;
        }
        if (JoinFlow.FailedTarget is not { } target)
            return;
        Pressed(target.SessionId);
        if (JoinFlow.Failure?.Problem == JoinProblem.Full)
            JoinFlow.WaitForSpace(target);
        else
            JoinFlow.Join(target);
    }

    // true when the strip showed or hid, the page has to make room
    // hide = something above it already says the same
    public bool Step(bool hide = false)
    {
        var stage = JoinFlow.Stage;
        if (stage == JoinStage.Idle && FriendJoinAccess.OpenHere(_going) is { } arrived && ReferenceEquals(arrived, Engine.Current?.WorldManager?.FocusedWorld))
        {
            _going = null;
            QuickActions.CloseDash();
        }
        bool show = stage != JoinStage.Idle && !hide;
        bool moved = show != Shown;
        ListingStyle.SetActive(Slot, show);
        if (show)
            Paint(stage);
        return moved;
    }

    private void Paint(JoinStage stage)
    {
        var join = ActionColour.Of(ActionColour.Join);
        bool failed = stage == JoinStage.Failed;
        _own?.Set(new SocialDeed(SocialAct.None, OwnLabel.Resolve(), ActionColour.Of(ActionColour.Host)));
        _own?.Show(failed && JoinFlow.Failure?.Problem is JoinProblem.Full or JoinProblem.Closed or JoinProblem.NoAccess
            && JoinFlow.FailedTarget?.ListedWorldId is { } id && id.StartsWith("W-", StringComparison.Ordinal));
        ListingStyle.SetActive(_track, stage == JoinStage.Joining);
        ListingStyle.SetTextColor(_title, failed ? DashTheme.Warning : DashTheme.Text);
        SettingsUI.SetPaint(_plate, DashTheme.Surface, failed ? BigPaint.SoftRim(DashTheme.Warning) : BigPaint.SoftRim(join));
        if (stage == JoinStage.Joining)
        {
            ListingStyle.SetText(_title, Joining(JoinFlow.WorldName).Resolve());
            ListingStyle.SetText(_line, Stage(JoinFlow.StageText, (int)(JoinFlow.Progress * 100f)).Resolve());
            SettingsUI.SetAnchors(_fill, float2.Zero, new float2(System.Math.Clamp(JoinFlow.Progress, 0.02f, 1f), 1f));
            _first.Show(true);
            _first.Set(new SocialDeed(SocialAct.None, CancelLabel.Resolve(), null));
            _second.Show(false);
            return;
        }
        if (stage == JoinStage.Waiting)
        {
            var target = JoinFlow.WaitingFor;
            ListingStyle.SetText(_title, Waiting(target?.Name ?? string.Empty).Resolve());
            ListingStyle.SetText(_line, WaitingLine(target?.ActiveUsers ?? 0, target?.MaxUsers ?? 0).Resolve());
            _first.Show(true);
            _first.Set(new SocialDeed(SocialAct.None, StopLabel.Resolve(), null));
            _second.Show(false);
            return;
        }
        if (JoinFlow.Failure is not { } failure)
            return;
        ListingStyle.SetText(_title, failure.WorldName.Length > 0 ? failure.Title + ": " + failure.WorldName : failure.Title);
        // what the host's own machine said comes first where there is room for both
        string said = _own == null ? string.Empty : failure.Detail.Trim();
        ListingStyle.SetText(_line, said.Length == 0 || said == failure.Title ? failure.Hint
            : said + (said.EndsWith('.') || said.EndsWith('!') || said.EndsWith('?') ? " " : ". ") + failure.Hint);
        bool full = failure.Problem == JoinProblem.Full;
        bool again = JoinFlow.FailedTarget != null
            && (full || failure.Problem is JoinProblem.CantReach or JoinProblem.Other or JoinProblem.Closed or JoinProblem.NoAccess);
        _first.Show(again);
        if (again)
            _first.Set(new SocialDeed(SocialAct.None, (full ? WaitLabel : RetryLabel).Resolve(), join));
        _second.Show(true);
        _second.Set(new SocialDeed(SocialAct.None, DismissLabel.Resolve(), null));
    }
}
