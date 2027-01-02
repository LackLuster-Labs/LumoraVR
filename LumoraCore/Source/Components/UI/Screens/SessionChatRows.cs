// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Chat;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal static class SessionChatMetrics
{
    public const float Inset = 6f;
    public const float PadX = PeopleMetrics.BubblePadX;
    public const float PadY = PeopleMetrics.BubblePadY;
    public const float MetaHeight = PeopleMetrics.BubbleMetaHeight;
    public static float NameHeight => 18f * EngineSettings.TextScale;
    public static float NameFont => DashTheme.FontSmall * EngineSettings.TextScale;
    public static float TextFont => PeopleMetrics.BubbleFont;
    public const float MetaFont = BigWords.Least;
    public const float Share = PeopleMetrics.BubbleShare;
    public const float MinBubble = 84f;
    public const float MetaWidth = 40f;
    public const float ComposeHeight = PeopleMetrics.ComposeHeight;
    public const float SendWidth = 76f;

    // world lines sit in the worlds own tint so no persons line can pass for one - xlinka
    public static readonly color World = Mix(DashTheme.Surface, WorldChat.WorldInk, 0.2f);

    private static color Mix(in color a, in color b, float t)
        => new color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1f);
}

internal sealed class SessionChatLineItem : ListingItem
{
    public WorldChatLine Line = null!;
    public bool ShowName;
    public string Name = string.Empty;
    public float NameWidth;
    public string Text = string.Empty;
    public string Meta = string.Empty;
    public float Height = 40f;
    public float BubbleWidth = 120f;

    public SessionChatLineItem(string key) : base(key)
    {
        Kind = SessionChatPanel.KindLine;
    }
}

internal sealed class SessionChatTypingItem : ListingItem
{
    public SessionChatTypingItem(string key, string who) : base(key)
    {
        Kind = SessionChatPanel.KindTyping;
        Interactable = false;
        LabelText = who;
    }
}

// one line of the session chat. own lines on the right in the accent, everyone elses on the left under a name in
// the senders own colour, a run from one sender names them once - xlinka
internal sealed class SessionChatLineTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public SessionChatLineTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => 40f;
    public override float HeightFor(ListingItem item) => item is SessionChatLineItem line ? line.Height : Height;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var bubble = SettingsUI.Child(row, "Bubble", float2.Zero, new float2(0f, 1f),
            new float2(SessionChatMetrics.Inset, 0f), new float2(SessionChatMetrics.Inset + 100f, 0f));
        var panel = SettingsUI.Panel(bubble, PeopleChatPaint.Theirs, DashTheme.Outline, DashTheme.RadiusCard);
        var text = SettingsUI.Label(bubble, "Text", _fonts.Body, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(SessionChatMetrics.PadX, SessionChatMetrics.PadY + SessionChatMetrics.MetaHeight),
            new float2(-SessionChatMetrics.PadX, -SessionChatMetrics.PadY));
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.RichText.Value = false;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        text.HitTarget.Value = false;
        var meta = SettingsUI.Label(bubble, "Meta", _fonts.Body, SessionChatMetrics.MetaFont, DashTheme.TextMuted,
            TextHorizontalAlignment.Right, float2.Zero, new float2(1f, 0f),
            new float2(SessionChatMetrics.PadX, SessionChatMetrics.PadY - 2f),
            new float2(-SessionChatMetrics.PadX, SessionChatMetrics.PadY - 2f + SessionChatMetrics.MetaHeight));
        meta.HitTarget.Value = false;
        // name sized to its words so only the name opens the profile, not the whole top of the bubble
        var name = SettingsUI.Label(bubble, "Name", _fonts.Medium, DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(0f, 1f),
            new float2(SessionChatMetrics.PadX, -(SessionChatMetrics.PadY + SessionChatMetrics.NameHeight)),
            new float2(SessionChatMetrics.PadX + 40f, -SessionChatMetrics.PadY));
        name.RichText.Value = false;
        return new LineRow
        {
            Bubble = SettingsUI.Rect(bubble),
            Panel = panel,
            Text = text,
            TextRect = SettingsUI.Rect(text.Slot),
            Meta = meta,
            Name = name,
            NameRect = SettingsUI.Rect(name.Slot),
            Link = ProfileLink.On(name),
        };
    }

    private sealed class LineRow : ListingRow
    {
        public required RectTransform Bubble;
        public required RoundedPanel Panel;
        public required Text Text;
        public required RectTransform TextRect;
        public required Text Meta;
        public required Text Name;
        public required RectTransform NameRect;
        public required ProfileLink Link;

        public override void Bind(ListingItem item)
        {
            if (item is not SessionChatLineItem shown)
                return;
            var line = shown.Line;
            float width = shown.BubbleWidth;
            if (line.Own)
            {
                SettingsUI.SetAnchors(Bubble, new float2(1f, 0f), new float2(1f, 1f));
                SettingsUI.SetOffsets(Bubble, new float2(-(SessionChatMetrics.Inset + width), 0f), new float2(-SessionChatMetrics.Inset, 0f));
            }
            else
            {
                SettingsUI.SetAnchors(Bubble, float2.Zero, new float2(0f, 1f));
                SettingsUI.SetOffsets(Bubble, new float2(SessionChatMetrics.Inset, 0f), new float2(SessionChatMetrics.Inset + width, 0f));
            }
            SettingsUI.SetPaint(Panel,
                line.FromWorld ? SessionChatMetrics.World : line.Own ? PeopleChatPaint.Mine : PeopleChatPaint.Theirs,
                line.Own ? color.Transparent : DashTheme.Outline);

            float top = SessionChatMetrics.PadY + (shown.ShowName ? SessionChatMetrics.NameHeight : 0f);
            SettingsUI.SetOffsets(TextRect, new float2(SessionChatMetrics.PadX, SessionChatMetrics.PadY + SessionChatMetrics.MetaHeight),
                new float2(-SessionChatMetrics.PadX, -top));
            ListingStyle.SetText(Text, shown.Text);
            ListingStyle.SetText(Meta, shown.Meta);
            ListingStyle.SetTextColor(Meta, line.Own ? DashTheme.TextDim : DashTheme.TextMuted);

            ListingStyle.SetActive(Name.Slot, shown.ShowName);
            if (!shown.ShowName)
            {
                Link.Bind(string.Empty, DashTheme.Text, enabled: false);
                return;
            }
            // world lines read slanted as well as tinted, a person can be called World
            bool slant = line.FromWorld;
            if (Name.RichText.Value != slant)
                Name.RichText.Value = slant;
            ListingStyle.SetText(Name, slant ? "<i>" + shown.Name + "</i>" : shown.Name);
            float right = SessionChatMetrics.PadX + System.MathF.Min(shown.NameWidth + 4f, width - SessionChatMetrics.PadX * 2f);
            SettingsUI.SetOffsets(NameRect, new float2(SessionChatMetrics.PadX, -(SessionChatMetrics.PadY + SessionChatMetrics.NameHeight)),
                new float2(right, -SessionChatMetrics.PadY));
            Link.Bind(line.FromWorld ? string.Empty : line.AccountId, line.FromWorld ? WorldChat.WorldInk : line.Ink);
        }

        public override void Unbind() => Link.Bind(string.Empty, DashTheme.Text, enabled: false);
    }
}

// dots and who, for whoever has the chat box or this tab going on another machine - xlinka
internal sealed class SessionChatTypingTemplate : ListingRowTemplate
{
    private const float Dot = 7f;
    private const float DotGap = 5f;
    private const float DotPad = 14f;
    private const float BubbleWidth = DotPad * 2f + Dot * 3f + DotGap * 2f;

    private readonly SettingsFonts _fonts;
    private readonly List<TypingRow> _rows = new();
    private long _step = -1;

    public SessionChatTypingTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => PeopleMetrics.TypingHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var bubble = SettingsUI.Child(row, "Bubble", float2.Zero, new float2(0f, 1f),
            new float2(SessionChatMetrics.Inset, 0f), new float2(SessionChatMetrics.Inset + BubbleWidth, 0f));
        SettingsUI.Panel(bubble, PeopleChatPaint.Theirs, DashTheme.Outline, DashTheme.RadiusCard);
        var dots = new RoundedPanel[3];
        for (int i = 0; i < dots.Length; i++)
        {
            float x = DotPad + i * (Dot + DotGap);
            var dot = SettingsUI.Child(bubble, "Dot" + i, new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(x, -Dot * 0.5f), new float2(x + Dot, Dot * 0.5f));
            dots[i] = SettingsUI.Panel(dot, PeopleChatPaint.DotRest, color.Transparent, Dot * 0.5f);
        }
        var who = SettingsUI.Label(row, "Who", _fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(SessionChatMetrics.Inset + BubbleWidth + 10f, 0f), float2.Zero);
        var typing = new TypingRow { Dots = dots, Who = who };
        _rows.Add(typing);
        return typing;
    }

    // same beat as the friends chat, one dot a step and a rest
    public void Animate(long step)
    {
        if (step == _step)
            return;
        _step = step;
        int beat = (int)(step % 4);
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].Item != null)
                _rows[i].Light(beat);
        }
    }

    private sealed class TypingRow : ListingRow
    {
        public required RoundedPanel[] Dots;
        public required Text Who;

        public override void Bind(ListingItem item) => ListingStyle.SetText(Who, item.Label);

        public void Light(int beat)
        {
            for (int i = 0; i < Dots.Length; i++)
                SettingsUI.SetFill(Dots[i], i == beat ? PeopleChatPaint.DotLit : i == beat - 1 ? PeopleChatPaint.DotFading : PeopleChatPaint.DotRest);
        }
    }
}
