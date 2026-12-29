// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

internal sealed class PeopleVoiceTemplate : ListingRowTemplate
{
    public const float RowHeight = 58f;
    public const float BubbleWidth = 272f;

    private const float Inset = 6f;
    private const float PlaySize = 34f;
    private const float PlayLeft = 10f;
    private const float TrackLeft = PlayLeft + PlaySize + 12f;
    private const float Glyph = 14f;
    private const float StopGlyph = 11f;
    private const float MoreTop = (RowHeight - PeopleMessageMore.Size) * 0.5f;

    private readonly SettingsFonts _fonts;
    private readonly PeopleRelay _relay;
    private readonly IAssetProvider<TextureAsset>? _moreIcon;
    private readonly IAssetProvider<TextureAsset>? _playIcon;
    private readonly List<VoiceRow> _rows = new();

    private string? _active;
    private bool _busy;
    private bool _playing;
    private float _progress;
    private double _elapsed;

    public PeopleVoiceTemplate(SettingsFonts fonts, PeopleRelay relay, IAssetProvider<TextureAsset>? moreIcon, IAssetProvider<TextureAsset>? playIcon)
    {
        _fonts = fonts;
        _relay = relay;
        _moreIcon = moreIcon;
        _playIcon = playIcon;
    }

    public override float Height => RowHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var bubble = SettingsUI.Child(row, "Bubble", float2.Zero, new float2(0f, 1f), new float2(Inset, 0f), new float2(Inset + BubbleWidth, 0f));
        var panel = SettingsUI.Panel(bubble, PeopleChatPaint.Theirs, DashTheme.Outline, DashTheme.RadiusCard);
        // after the panel, a button takes over an Image on its own slot as its colour and this paint is ours -xlinka
        var body = bubble.AttachComponent<Button>();
        body.ActOnRelease.Value = true;

        var playSlot = SettingsUI.Child(bubble, "Play", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(PlayLeft, -PlaySize * 0.5f), new float2(PlayLeft + PlaySize, PlaySize * 0.5f));
        var plate = SettingsUI.Panel(playSlot, DashTheme.Accent, color.Transparent, PlaySize * 0.5f);
        var play = playSlot.AttachComponent<Button>();
        var glyphSlot = SettingsUI.Child(playSlot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-Glyph * 0.5f + 1f, -Glyph * 0.5f), new float2(Glyph * 0.5f + 1f, Glyph * 0.5f));
        var glyph = glyphSlot.AttachComponent<Image>();
        if (_playIcon != null)
            glyph.Texture.Target = _playIcon;
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = DashTheme.OnAccent;
        var stopSlot = SettingsUI.Child(playSlot, "Stop", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-StopGlyph * 0.5f, -StopGlyph * 0.5f), new float2(StopGlyph * 0.5f, StopGlyph * 0.5f));
        var stop = SettingsUI.Panel(stopSlot, DashTheme.OnAccent, color.Transparent, 2f);
        stopSlot.ActiveSelf.Value = false;

        var trackSlot = SettingsUI.Child(bubble, "Track", new float2(0f, 1f), new float2(1f, 1f),
            new float2(TrackLeft, -24f), new float2(-14f, -20f));
        var track = SettingsUI.Panel(trackSlot, DashTheme.TextMuted.WithAlpha(0.35f), color.Transparent, 2f);
        var fillSlot = SettingsUI.Child(trackSlot, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        var fill = SettingsUI.Panel(fillSlot, DashTheme.Text, color.Transparent, 2f);

        var length = SettingsUI.Label(bubble, "Length", _fonts.Medium, DashTheme.FontLabel, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, new float2(0.45f, 0f), new float2(TrackLeft, 8f), new float2(0f, 24f));
        var meta = SettingsUI.Label(bubble, "Meta", _fonts.Body, DashTheme.FontLabel - 0.5f, DashTheme.TextMuted,
            TextHorizontalAlignment.Right, new float2(0.45f, 0f), new float2(1f, 0f), new float2(0f, 8f), new float2(-14f, 24f));

        var more = PeopleMessageMore.Build(row, _moreIcon, body);
        var voiceRow = new VoiceRow
        {
            Owner = this,
            Bubble = SettingsUI.Rect(bubble),
            Panel = panel,
            Plate = plate,
            Play = play,
            Glyph = glyph,
            Stop = stopSlot,
            StopMark = stop,
            Track = track,
            Fill = SettingsUI.Rect(fillSlot),
            FillPanel = fill,
            Length = length,
            Meta = meta,
            More = more,
        };
        play.HoverEntered += _ => voiceRow.SetHovered(true);
        play.HoverExited += _ => voiceRow.SetHovered(false);
        _relay.Register(body, voiceRow, 0);
        _relay.RegisterHold(body, voiceRow);
        _relay.Register(play, voiceRow, 1);
        _relay.Register(more.Button, voiceRow, 2);
        _rows.Add(voiceRow);
        return voiceRow;
    }

    // active = the message playing or on its way to play, null for none -xlinka
    public void Show(string? active, bool busy, bool playing, float progress, double elapsed)
    {
        bool same = active == _active && busy == _busy && playing == _playing
                    && System.MathF.Abs(progress - _progress) < 0.002f && (int)elapsed == (int)_elapsed;
        _active = active;
        _busy = busy;
        _playing = playing;
        _progress = progress;
        _elapsed = elapsed;
        if (same)
            return;
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].Item is PeopleVoiceItem)
                _rows[i].PaintState();
        }
    }

    private sealed class VoiceRow : ListingRow
    {
        public required PeopleVoiceTemplate Owner;
        public required RectTransform Bubble;
        public required RoundedPanel Panel;
        public required RoundedPanel Plate;
        public required Button Play;
        public required Image Glyph;
        public required Slot Stop;
        public required RoundedPanel StopMark;
        public required RoundedPanel Track;
        public required RectTransform Fill;
        public required RoundedPanel FillPanel;
        public required Text Length;
        public required Text Meta;
        public required PeopleMessageMore More;

        private bool _hovered;

        public override void Bind(ListingItem item)
        {
            if (item is not PeopleVoiceItem voice)
                return;
            bool failed = voice.Mine && voice.Failed;
            if (voice.Mine)
            {
                SettingsUI.SetAnchors(Bubble, new float2(1f, 0f), new float2(1f, 1f));
                SettingsUI.SetOffsets(Bubble, new float2(-(Inset + BubbleWidth), 0f), new float2(-Inset, 0f));
            }
            else
            {
                SettingsUI.SetAnchors(Bubble, float2.Zero, new float2(0f, 1f));
                SettingsUI.SetOffsets(Bubble, new float2(Inset, 0f), new float2(Inset + BubbleWidth, 0f));
            }
            More.Place(voice.Mine, Inset, BubbleWidth, MoreTop, PeopleLocale.ChatMore.Resolve());
            SettingsUI.SetPaint(Panel, voice.Mine ? PeopleChatPaint.Mine : PeopleChatPaint.Theirs,
                failed ? PeopleChatPaint.FailedEdge : voice.Mine ? color.Transparent : DashTheme.Outline);
            ListingStyle.SetText(Meta, voice.Meta);
            ListingStyle.SetTextColor(Meta, PeopleChatPaint.MetaTint(voice.Mine, voice.Sending, failed));
            ListingStyle.SetInteractable(Play, !voice.Gone);
            string tip = (voice.Gone ? PeopleLocale.VoiceGone : PeopleLocale.VoicePlay).Resolve();
            if (!string.Equals(Play.Tip.Value, tip, System.StringComparison.Ordinal))
                Play.Tip.Value = tip;
            PaintState();
        }

        public override void Unbind()
        {
            _hovered = false;
            More.Reset();
        }

        public void SetHovered(bool value)
        {
            if (_hovered == value)
                return;
            _hovered = value;
            PaintState();
        }

        public void PaintState()
        {
            if (Item is not PeopleVoiceItem voice || Panel.IsDestroyed)
                return;
            bool active = Owner._active != null && string.Equals(Owner._active, voice.Message.Id, System.StringComparison.Ordinal);
            bool stopping = active && (Owner._busy || Owner._playing);
            PeopleShow.Set(Stop, stopping);
            PeopleShow.Set(Glyph.Slot, !stopping);

            var plate = voice.Gone ? DashTheme.Field
                : active && Owner._busy ? DashTheme.AccentPressed
                : _hovered ? DashTheme.AccentHover : DashTheme.Accent;
            SettingsUI.SetFill(Plate, plate);
            SettingsUI.SetTint(Glyph, voice.Gone ? DashTheme.TextMuted : DashTheme.OnAccent);

            float progress = active && Owner._playing ? System.Math.Clamp(Owner._progress, 0f, 1f) : 0f;
            SettingsUI.SetAnchors(Fill, float2.Zero, new float2(progress, 1f));
            SettingsUI.SetFill(FillPanel, progress > 0f ? DashTheme.Text : color.Transparent);

            string length = voice.Gone ? PeopleLocale.Expired.Resolve()
                : active && Owner._playing ? VoiceMessages.Elapsed(Owner._elapsed) + " / " + Total(voice)
                : active && Owner._busy ? PeopleLocale.Loading.Resolve()
                : Total(voice);
            ListingStyle.SetText(Length, length);
        }

        private static string Total(PeopleVoiceItem voice)
            => voice.Seconds > 0.0 ? VoiceMessages.Length(voice.Seconds) : PeopleLocale.VoiceLabel.Resolve();
    }
}
