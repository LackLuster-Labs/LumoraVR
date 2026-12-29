// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Lumora.Core.Components.Files;
using Lumora.Core.Feedback;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Feedback;

public sealed partial class FeedbackScreen
{
    private const float AreaTall = 72f;
    private const float AreaOptionalTall = 56f;
    private const float ThumbWide = 128f;
    private const float ThumbTall = 72f;
    private const float AddWide = 168f;
    private const float LogTall = 300f;
    private const int LogLines = 60;

    private Dictionary<string, string>? _facts;

    // STEP ONE: the title and the template's own text fields, in template order. security is one page

    private void ShowWrite()
    {
        KindHead();
        KindStrip();
        Body(Pad + HeadTall + StripTall);
        if (IsSecurity)
            Note(FeedbackLocale.SecurityFor.Resolve(), DashTheme.TextDim);
        Line(string.Empty, FeedbackLocale.TitleLabel.Resolve(), null, FeedbackLocale.TitleHint(_draft.Kind).Resolve(), _draft.Title, FeedbackLimits.TitleMax,
            required: true);
        foreach (var field in Kind?.Fields ?? new List<FeedbackField>())
        {
            if (!Written(field))
                continue;
            string label = FeedbackLocale.FieldLabel(_draft.Kind, field);
            string? aside = field.Required ? null : FeedbackLocale.Optional.Resolve();
            string text = _draft.Text(field.Id);
            switch (field.Type)
            {
                case FeedbackFieldTypes.Markdown:
                    Note(Plain(field.Value), DashTheme.TextDim);
                    break;
                case FeedbackFieldTypes.Input:
                    Line(field.Id, label, aside, FeedbackLocale.FieldHint(_draft.Kind, field), text, FeedbackLimits.FieldMax, required: field.Required);
                    break;
                default:
                    Area(field.Id, label, aside, FeedbackLocale.FieldHint(_draft.Kind, field), text, field.Required ? AreaTall : AreaOptionalTall, field.Required);
                    break;
            }
        }
        if (IsSecurity)
        {
            _y += 2f;
            Extras();
            Closing(Limited ? FeedbackLocale.Limit(PerWindow, WindowMinutes, NextAt()).Resolve() : FeedbackLocale.SecurityNote.Resolve(), DashTheme.Warning);
            EndBody();
            if (_step == Step.Sending)
                SendingFoot();
            else
                Foot(FeedbackLocale.SendAdmins, SendPressed, FeedbackLocale.Cancel, CloseWindow, firstLive: !Limited);
            return;
        }
        Closing(FeedbackLocale.Marked.Resolve(), DashTheme.TextDim);
        EndBody();
        Foot(FeedbackLocale.Next, NextPressed, FeedbackLocale.Cancel, CloseWindow);
    }

    // STEP TWO: the template's picks as chips, what the game fills in, then what goes with it

    private void ShowExtras()
    {
        KindHead();
        KindStrip();
        Body(Pad + HeadTall + StripTall);
        var fields = Kind?.Fields ?? new List<FeedbackField>();
        for (int i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            if (field.Fill == FeedbackFills.Version)
            {
                var platforms = i + 1 < fields.Count && fields[i + 1].Fill == FeedbackFills.Platforms ? fields[++i] : null;
                Version(field, platforms);
                continue;
            }
            if (field.Type is not (FeedbackFieldTypes.Dropdown or FeedbackFieldTypes.Checkboxes))
                continue;
            if (field.Fill == FeedbackFills.Platforms)
            {
                Version(null, field);
                continue;
            }
            string aside = field.Multiple ? FeedbackLocale.PickAny.Resolve() : FeedbackLocale.PickOne.Resolve();
            float top = _y;
            FieldLabel(FeedbackLocale.FieldLabel(_draft.Kind, field), aside, field.Required);
            Chips(field, Options(field), Pad, Inner);
            Seen(field.Id, top, _y);
        }
        _y += 4f;
        Extras();
        string closing = string.Empty;
        var tint = DashTheme.TextDim;
        if (Limited)
        {
            closing = FeedbackLocale.Limit(PerWindow, WindowMinutes, NextAt()).Resolve();
            tint = DashTheme.Warning;
        }
        else
            closing = (_forms?.Held == true ? FeedbackLocale.PublicHeld : FeedbackLocale.Public).Resolve();
        Closing(closing, tint);
        EndBody();
        if (_step == Step.Sending)
            SendingFoot();
        else
            Foot(FeedbackLocale.Send, SendPressed, FeedbackLocale.Back, () => Go(Step.Write), firstLive: !Limited);
    }

    // a label dropdown offers the repo's live labels, each with its colour, anything else its own options
    private IReadOnlyList<(string Value, color? Dot)> Options(FeedbackField field)
    {
        var options = field.Options ?? new List<string>();
        if (field.Fill != FeedbackFills.Labels || _forms == null)
            return options.Select(option => (option, (color?)null)).ToList();
        var labels = new List<(string, color?)>();
        foreach (var name in options)
        {
            var label = _forms.Labels.FirstOrDefault(l => l.Name == name);
            var hue = AccountCard.ParseHex(label?.Color);
            labels.Add((name, hue.a > 0f ? hue : DashTheme.TextMuted));
        }
        return labels;
    }

    private void Version(FeedbackField? version, FeedbackField? platforms)
    {
        const float wide = 220f;
        float top = _y;
        float x = Pad;
        if (version != null)
        {
            Line(version.Id, FeedbackLocale.FieldLabel(_draft.Kind, version), null, string.Empty, _draft.Text(version.Id), 64, readOnly: true, width: wide);
            x = Pad + wide + 14f;
        }
        float under = _y;
        if (platforms != null)
        {
            _y = top;
            string named = FeedbackLocale.FieldLabel(_draft.Kind, platforms);
            FilePanelKit.Label(_rows!, "Platforms", _strong, DashTheme.FontSmall, DashTheme.Text, x, _y, Inner - (x - Pad), 20f).Content.Value = named;
            if (platforms.Required)
                Star(x, named, _y);
            _y += 22f + 5f;
            Chips(platforms, Options(platforms), x, Inner - (x - Pad));
            _y = MathF.Max(_y - 12f, under - 12f);
        }
        else
            _y = under - 12f;
        _y += 6f;
        var facts = _facts ??= FeedbackFacts.Gather();
        string os = facts.TryGetValue(FeedbackFactKeys.Os, out var name) ? name : FeedbackFacts.Platform;
        bool vr = facts.TryGetValue(FeedbackFactKeys.Mode, out var mode) && mode == "vr";
        var filled = FilePanelKit.Label(_rows!, "Filled", _regular, DashTheme.FontLabel, DashTheme.TextMuted, Pad, _y, Inner, 18f);
        filled.Content.Value = (vr ? FeedbackLocale.FilledVr(os) : FeedbackLocale.FilledDesktop(os)).Resolve();
        filled.Ellipsis.Value = true;
        _y += 30f;
    }

    // pictures, logs and the name it goes out under, the same on every kind that offers them
    private void Extras()
    {
        Pictures();
        if (OffersLogs && (_sessionLog != null || _previousLog != null))
            Logs();
        if (Credited)
        {
            var card = Card("Credit", 58f);
            var name = FilePanelKit.Label(card, "Label", _strong, DashTheme.FontBody, DashTheme.Text, 14f, 9f, Inner - 28f, 22f);
            name.Content.Value = FeedbackLocale.Credit(Who()).Resolve();
            name.Ellipsis.Value = true;
            FilePanelKit.Label(card, "Hint", _regular, DashTheme.FontSmall, DashTheme.TextDim, 14f, 32f, Inner - 28f, 20f).Content.Value =
                FeedbackLocale.CreditHint.Resolve();
        }
        _y += 4f;
    }

    private void Pictures()
    {
        var items = _draft.Pictures.Items;
        int pending = _draft.Pictures.Pending, count = items.Count, most = MostPictures;
        FieldLabel(FeedbackLocale.Pictures.Resolve(), count == 0 ? FeedbackLocale.PicturesUpTo(most).Resolve() : FeedbackLocale.PictureCount(count, most).Resolve());
        float x = Pad;
        foreach (var picture in items)
        {
            x = Along(x, ThumbWide);
            Thumb(picture, x);
            x += ThumbWide + 8f;
        }
        for (int i = 0; i < pending && count + i < most; i++)
        {
            x = Along(x, ThumbWide);
            Thumb(null, x);
            x += ThumbWide + 8f;
        }
        count += pending;
        if (count < most)
        {
            x = Along(x, AddWide);
            var add = FilePanelKit.Box(_rows!, "Add", x, _y, AddWide, ThumbTall);
            SettingsUI.Panel(add, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
            bool canTake = Engine.Current?.WorldManager?.FocusedWorld is { IsUserspace: false, IsDestroyed: false };
            SmallButton(add, FeedbackLocale.TakeNow.Resolve(), "camera", 6f, 5f, AddWide - 12f, TakePicture, canTake);
            SmallButton(add, FeedbackLocale.FromPhotos.Resolve(), "image", 6f, 37f, AddWide - 12f, PickPicture);
            if (count == 0)
            {
                float left = x + AddWide + 14f, room = Inner - (left - Pad);
                var none = FilePanelKit.Lines(_rows!, "None", _regular, DashTheme.FontSmall, DashTheme.TextDim, left, _y + 6f, room, ThumbTall - 12f);
                none.Content.Value = (IsSecurity ? FeedbackLocale.PicturesNoneSecurity : FeedbackLocale.PicturesNone).Resolve();
                none.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            }
        }
        _y += ThumbTall + 14f;
    }

    // where the next tile goes, under the row when a narrow window has no room left beside it
    private float Along(float x, float wide)
    {
        if (x <= Pad || x + wide <= Pad + Inner)
            return x;
        _y += ThumbTall + 8f;
        return Pad;
    }

    // null = one still being taken or fetched
    private void Thumb(FeedbackPicture? picture, float x)
    {
        var thumb = FilePanelKit.Box(_rows!, "Picture", x, _y, ThumbWide, ThumbTall);
        SettingsUI.Panel(thumb, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.RadiusControl);
        if (picture != null && Preview(picture) is { } preview)
        {
            var image = SettingsUI.Fill(thumb, "Image", 1f, 1f, 1f, 1f).AttachComponent<RawImage>();
            image.Texture.Target = preview;
            image.Cover.Value = true;
            image.CornerRadius.Value = DashTheme.RadiusControl - 1f;
        }
        else
        {
            SettingsUI.FillLabel(SettingsUI.Fill(thumb, "Words", 8f, 0f, 8f, 0f), "Label", _regular, DashTheme.FontLabel, DashTheme.TextMuted,
                TextHorizontalAlignment.Center, shrinkToFit: true).Content.Value = (picture == null ? FeedbackLocale.PictureBusy : FeedbackLocale.PictureShown).Resolve();
        }
        if (picture == null)
            return;
        var cross = FilePanelKit.Box(thumb, "Remove", ThumbWide - 27f, 5f, 22f, 22f);
        var fill = DashTheme.Backdrop.WithAlpha(0.82f);
        var plate = SettingsUI.Panel(cross, fill, DashTheme.OutlineStrong, 11f);
        var button = cross.AttachComponent<Button>();
        var tint = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
        tint.HoverColor.Value = DashTheme.Negative;
        tint.PushedColor.Value = DashTheme.NegativeHover;
        button.Clicked += (_, _) => RemovePicture(picture);
        FilePanelKit.Icon(cross, "close", 12f, DashTheme.Text);
    }

    private void Logs()
    {
        bool session = _sessionLog != null, previous = _previousLog != null;
        FieldLabel(FeedbackLocale.GoesWith.Resolve(), null);
        float tall = 8f + (session ? 52f : 0f) + (previous ? 52f : 0f) + 40f;
        var card = Card("Logs", tall);
        float top = 4f;
        if (session)
        {
            TickRow(card, top, FeedbackLocale.SessionLog.Resolve(), FeedbackLocale.LogHint(Size(_sessionLog!.Bytes)).Resolve(),
                () => _draft.SendSessionLog, () => _draft.SendSessionLog = !_draft.SendSessionLog);
            top += 52f;
        }
        if (previous)
        {
            TickRow(card, top, FeedbackLocale.PreviousLog.Resolve(), FeedbackLocale.PreviousHint.Resolve(),
                () => _draft.SendPreviousLog, () => _draft.SendPreviousLog = !_draft.SendPreviousLog);
            top += 52f;
        }
        SmallButton(card, FeedbackLocale.SeeLogs.Resolve(), "eye", 50f, top + 2f, 184f, SeeLogs);
    }

    // the step's last line, a problem found on the way replaces it
    private void Closing(string text, in color tint)
    {
        if (_notice.Length > 0)
            Note(_notice, _noticeTint, 4f);
        else
            Note(text, tint, 4f);
    }

    // a markdown note keeps the words, the marks go
    private static string Plain(string? markdown)
        => string.Join(" ", (markdown ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Replace("**", string.Empty).Replace("__", string.Empty).Replace("`", string.Empty);

    // SENT

    private void ShowSent()
    {
        var receipt = _receipt!;
        bool security = !FeedbackKinds.IsPublic(_draft.Kind);
        string state = _ticketState?.State ?? receipt.State;
        string? url = _ticketState?.IssueUrl;
        int? number = _ticketState?.IssueNumber;
        string heading, meta;
        if (security)
        {
            heading = FeedbackLocale.SentAdmins.Resolve();
            meta = FeedbackLocale.AdminsMeta.Resolve();
        }
        else if (url != null && number is { } issue)
        {
            heading = FeedbackLocale.SentThanks.Resolve();
            meta = FeedbackLocale.IssueNow(issue).Resolve();
        }
        else
        {
            heading = FeedbackLocale.SentTeam.Resolve();
            meta = (state == FeedbackStates.Held ? FeedbackLocale.HeldMeta : FeedbackLocale.GoesSoon).Resolve();
        }
        Head("check", DashTheme.Positive, heading, meta);
        Body(Pad + HeadTall + 4f);
        if (!security)
            Link(url);
        var said = new List<string>();
        if (url != null)
            said.Add(FeedbackLocale.FollowIt.Resolve());
        else
            said.Add(FeedbackLocale.Ticket(receipt.Id).Resolve());
        int logs = OffersLogs ? (_draft.SendSessionLog && _sessionLog != null ? 1 : 0) + (_draft.SendPreviousLog && _previousLog != null ? 1 : 0) : 0;
        if (logs > 0)
            said.Add((logs > 1 ? FeedbackLocale.LogsWent : FeedbackLocale.LogWent).Resolve());
        if (security)
            said.Add(FeedbackLocale.AdminWrites.Resolve());
        said.Add(_remaining > 0 ? FeedbackLocale.MoreLeft(_remaining, WindowMinutes).Resolve() : FeedbackLocale.NoneLeft(NextAt()).Resolve());
        Note(string.Join(" ", said), DashTheme.TextDim, 4f);
        EndBody();
        Foot(FeedbackLocale.Done, CloseWindow);
    }

    // waits greyed out till the bot has posted it, the poll after a send fills it in
    private void Link(string? url)
    {
        FieldLabel(FeedbackLocale.WhereItLives.Resolve(), null);
        const float copyWide = 96f, tall = 44f;
        var box = FilePanelKit.Box(_rows!, "Link", Pad, _y, Inner - copyWide - 10f, tall);
        SettingsUI.Panel(box, DashTheme.Field, url != null ? DashTheme.Accent.WithAlpha(0.55f) : DashTheme.Outline, DashTheme.RadiusControl);
        var words = SettingsUI.FillLabel(SettingsUI.Fill(box, "Words", 12f, 0f, 12f, 0f), "Text", url != null ? _mono : _regular,
            url != null ? 14f : DashTheme.FontSmall, url != null ? DashTheme.Text : DashTheme.TextMuted, TextHorizontalAlignment.Left, shrinkToFit: true);
        words.Content.Value = url != null ? Shorter(url) : FeedbackLocale.LinkWaits.Resolve();
        var copy = SettingsChip.Build(FilePanelKit.Box(_rows!, "Copy", Pad + Inner - copyWide, _y, copyWide, tall), _strong, DashTheme.FontBody, DashTheme.RadiusControl);
        if (url != null)
            copy.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
        else
            copy.SetPaint(DashTheme.Surface, DashTheme.Surface, DashTheme.Outline, DashTheme.TextMuted);
        copy.SetInteractable(url != null);
        copy.Text.Content.Value = (_copied ? FeedbackLocale.Copied : FeedbackLocale.Copy).Resolve();
        copy.Button.Clicked += (_, _) => CopyLink();
        _y += tall + 12f;
    }

    private static string Shorter(string url)
        => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url.Substring(8) : url;

    // WHAT THE LOG SENDS, exactly as it leaves this machine

    private void ShowLog()
    {
        bool both = _draft.SendSessionLog && _sessionLog != null && _draft.SendPreviousLog && _previousLog != null;
        var log = (_showPrevious ? _previousLog : _sessionLog) ?? _sessionLog ?? _previousLog;
        if (log == null)
        {
            Go(_before);
            return;
        }
        string heading = (ReferenceEquals(log, _previousLog) ? FeedbackLocale.PreviousLog : FeedbackLocale.SessionLog).Resolve();
        Head("document", DashTheme.IconBlue, heading, $"{log.Name}  ·  {Size(log.Bytes)}  ·  {FeedbackLocale.Blanked(log.Log.Blanked).Resolve()}");
        float top = Pad + HeadTall;
        if (both)
        {
            LogTab(FeedbackLocale.SessionTab.Resolve(), 0, !_showPrevious, top, () => _showPrevious = false);
            LogTab(FeedbackLocale.PreviousTab.Resolve(), 1, _showPrevious, top, () => _showPrevious = true);
            top += StripTall;
        }
        Body(top);
        LogBox(log.Log.Text);
        Note(FeedbackLocale.LogNote.Resolve(), DashTheme.TextDim, 4f);
        EndBody();
        Foot(FeedbackLocale.Back, () => Go(_before));
    }

    // starts at the top, a log longer than the box scrolls and opens on its newest lines
    private void LogBox(string log)
    {
        const float size = 12.5f, inset = 10f;
        var box = FilePanelKit.Box(_rows!, "Log", Pad, _y, Inner, LogTall);
        SettingsUI.Panel(box, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        var viewport = SettingsUI.Fill(box, "Viewport", 1f, 1f, 1f, 1f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var lines = log.Split('\n');
        string shown = string.Join("\n", lines.Skip(System.Math.Max(0, lines.Length - LogLines)).Select(line => line.TrimEnd('\r')));
        float wide = Inner - 24f - 10f, room = LogTall - 2f - inset * 2f;
        float tall = MathF.Max(room, _fit.Block(_mono, shown, size, wide) + 4f);
        var column = SettingsUI.Child(viewport, "Lines", new float2(0f, 1f), float2.One, new float2(0f, -(tall + inset * 2f)), float2.Zero);
        var text = FilePanelKit.Lines(column, "Text", _mono, size, DashTheme.TextDim, 11f, inset, wide, tall);
        text.Content.Value = shown;
        _y += LogTall + 12f;
        if (tall <= room + 0.5f)
            return;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.Content.Target = SettingsUI.Rect(column);
        scroll.Scroll.Value = new float2(0f, 1f);
        _logScrollbar = DashScrollbar.OnRightEdge(box, 3f, 6f, 6f, 0.7f);
        _logScrollbar.Bind(scroll, SettingsUI.Rect(viewport), SettingsUI.Rect(column));
    }

    private void LogTab(string label, int index, bool on, float top, Action pick)
    {
        float each = (Inner - 6f) * 0.5f;
        var segment = FilePanelKit.Box(_view!, "Tab " + index, Pad + index * (each + 6f), top, each, 34f);
        var fill = on ? DashTheme.Accent : DashTheme.Surface;
        var plate = SettingsUI.Panel(segment, fill, on ? DashTheme.Accent : DashTheme.Outline, DashTheme.RadiusControl);
        var button = segment.AttachComponent<Button>();
        var tint = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
        tint.HoverColor.Value = on ? DashTheme.AccentHover : DashTheme.SurfaceHover;
        button.Clicked += (_, _) =>
        {
            pick();
            Show();
        };
        SettingsUI.FillLabel(segment, "Label", _strong, DashTheme.FontSmall, on ? DashTheme.OnAccent : DashTheme.TextDim,
            TextHorizontalAlignment.Center, shrinkToFit: true).Content.Value = label;
    }

    // NOT READY: reading, a form that didn't load, or an account that can't send

    private void ShowGate()
    {
        var (icon, hue) = _step switch
        {
            Step.Reading => Look(_draft.Kind),
            Step.Unread => ("alert", DashTheme.Warning),
            _ => ("lock", DashTheme.Warning),
        };
        string words = _step switch
        {
            Step.Reading => FeedbackLocale.Reading.Resolve(),
            Step.Unread => FeedbackLocale.Unread.Resolve(),
            Step.SignedOut => FeedbackLocale.SignedOut.Resolve(),
            Step.Unverified => FeedbackLocale.Unverified.Resolve(),
            _ => _refusal,
        };
        Head(icon, hue, FeedbackLocale.Heading(_draft.Kind).Resolve(), string.Empty);
        Body(Pad + HeadTall + 4f);
        Note(words, _step == Step.Reading ? DashTheme.TextDim : DashTheme.Text, 4f);
        EndBody();
        if (_step == Step.Unread)
            Foot(FeedbackLocale.TryAgain, Retry, FeedbackLocale.Close, CloseWindow);
        else
            Foot(FeedbackLocale.Close, CloseWindow);
    }
}
