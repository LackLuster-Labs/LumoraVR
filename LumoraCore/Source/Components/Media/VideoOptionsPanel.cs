// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;

namespace Lumora.Core.Components.Media;

// shape, 3D, loop, stats and stop change the player for everyone. language, subtitles and where the sound comes from never
// write a synced field
[ComponentCategory("Hidden")]
public sealed class VideoOptionsPanel : Component
{
    public readonly SyncRef<VideoPlayer> Player;

    // on a low screen the rows shrink to LeastScale first, then the card scrolls
    private const float FullScale = 1.18f;
    private const float LeastScale = 0.98f;
    private const float Width = 330f;
    private const float Pad = 16f;
    private const float PadTop = 8f;
    private const float PadFoot = 10f;
    private const float RowTall = 40f;
    private const float HeadTall = 23f;
    private const float ItemTall = 36f;
    private const float RowSize = 14f;
    private const float ItemSize = 12.5f;
    private const float StripTall = 31f;
    private const float FromRight = 92f;
    private const float FromFoot = 76f;
    private const float FromTop = 12f;

    private BoardParts _parts = null!;
    private MediaPaint _paint = null!;
    private Action<MediaPress> _press = null!;
    private Slot _card = null!;
    private RoundedPanel _plate = null!;
    private Slot? _body;
    private ScrollRect? _scroll;
    private string _shown = string.Empty;
    private float _wide;
    private float _high;
    private float _scale = 1f;
    private float _top;
    private Slot _rows = null!;
    private readonly StringBuilder _signature = new(512);

    public VideoOptionsPage Page { get; private set; }

    internal bool Held => _scroll is { IsDestroyed: false, Pushed.Value: true };

    private float Inner => Width * _scale - Pad * 2f * _scale;

    public VideoOptionsPanel()
    {
        Player = new SyncRef<VideoPlayer>(this);
    }

    internal void Build(BoardParts parts, MediaPaint paint, Action<MediaPress> press)
    {
        _parts = parts;
        _paint = paint;
        _press = press;
        _card = SettingsUI.Child(Slot, "Card", new float2(1f, 0f), new float2(1f, 0f), float2.Zero, float2.Zero);
        _plate = SettingsUI.Panel(_card, color.Transparent, color.White, 16f);
        _paint.Ink(_plate.Color, MediaLook.Card);
        _paint.Ink(_plate.OutlineColor, MediaLook.CardRim);
        _card.AttachComponent<PointerBlocker>();
    }

    // width left for the title beside the card, all of it while the card stays below titleFoot
    internal float TitleRoom(float titleFoot)
    {
        var rect = SettingsUI.Rect(_card);
        return rect.OffsetMax.Value.y > titleFoot ? _wide + rect.OffsetMin.Value.x : _wide;
    }

    internal bool Covers(in float2 point) => SettingsUI.Rect(_card).ArrangedRect.Contains(point);

    internal void Lay(float width, float height)
    {
        if (width == _wide && height == _high)
            return;
        _wide = width;
        _high = height;
        _shown = string.Empty;
        Refresh();
    }

    internal void Turn(VideoOptionsPage page)
    {
        Page = page;
        _shown = string.Empty;
        Refresh();
    }

    private readonly record struct Choice(string Words, bool Current, bool Waiting, Action Pick);

    private static List<Choice> Languages(VideoProvider video)
    {
        var tracks = video.Tracks;
        var offered = video.ServiceAudioLanguages;
        string? original = video.OriginalAudioLanguage;
        string? pending = video.PendingAudioLanguage;

        // a services dub list leads, each one a track when the stream carries it and a reload when it doesnt
        var rows = new List<(string? Language, string Name, int Track, bool Current)>();
        var used = new HashSet<int>();
        foreach (var language in offered)
        {
            int track = -1;
            foreach (var candidate in tracks.AudioTracks)
            {
                if (!used.Contains(candidate.Index) && MediaLanguages.Same(candidate.Language, language))
                {
                    track = candidate.Index;
                    break;
                }
            }
            if (track >= 0)
                used.Add(track);
            rows.Add((language, language, track, track >= 0 && track == tracks.CurrentAudio));
        }
        foreach (var candidate in tracks.AudioTracks)
        {
            if (!used.Contains(candidate.Index))
                rows.Add((candidate.Language, candidate.Name, candidate.Index, candidate.Index == tracks.CurrentAudio));
        }

        var names = new List<(string? Language, string Name)>(rows.Count);
        bool anyCurrent = false;
        foreach (var row in rows)
        {
            names.Add((row.Language, row.Name));
            anyCurrent |= row.Current;
        }
        var labels = MediaLanguages.Labels(names);
        var choices = new List<Choice>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            string label = labels[i];
            bool waiting = pending != null && MediaLanguages.Same(row.Language, pending);
            if (waiting)
                label = MediaLocale.Fetching(label).Resolve();
            else if (offered.Count > 1 && MediaLanguages.Same(row.Language, original))
                label = MediaLocale.Original(label).Resolve();
            // the original counts as picked until the decoder reports its own choice - xlinka
            bool current = row.Current || !anyCurrent && pending == null && offered.Count > 0 && MediaLanguages.Same(row.Language, original);
            int track = row.Track;
            string language = row.Language ?? string.Empty;
            choices.Add(new Choice(label, current, waiting, track >= 0 ? () => video.ChooseAudioTrack(track) : () => video.ChooseAudioLanguage(language)));
        }
        return choices;
    }

    private static List<Choice> Subtitles(VideoProvider video)
    {
        var tracks = video.Tracks;
        var subtitles = tracks.SubtitleTracks;
        var choices = new List<Choice>(subtitles.Count + 1);
        if (subtitles.Count == 0)
            return choices;
        int? chosen = video.ChosenSubtitle;
        int playing = tracks.CurrentSubtitle;
        choices.Add(new Choice(MediaLocale.Off.Resolve(), playing < 0 && chosen == null, false, () => video.ChooseSubtitleTrack(null)));

        // written and automatic captions are told apart by the automatic mark, so each set only needs its own labels apart
        var labels = new string[subtitles.Count];
        foreach (bool automatic in new[] { false, true })
        {
            var names = new List<(string? Language, string Name)>();
            var at = new List<int>();
            for (int i = 0; i < subtitles.Count; i++)
            {
                if (subtitles[i].Automatic != automatic)
                    continue;
                names.Add((subtitles[i].Language, subtitles[i].Name));
                at.Add(i);
            }
            var set = MediaLanguages.Labels(names);
            for (int i = 0; i < at.Count; i++)
                labels[at[i]] = set[i];
        }
        for (int i = 0; i < subtitles.Count; i++)
        {
            var track = subtitles[i];
            string label = track.Automatic ? MediaLocale.Automatic(labels[i]).Resolve() : labels[i];
            bool current = playing == track.Index;
            bool waiting = !current && chosen == track.Index;
            if (waiting)
                label = MediaLocale.Fetching(label).Resolve();
            int index = track.Index;
            choices.Add(new Choice(label, current || waiting, waiting, () => video.ChooseSubtitleTrack(index)));
        }
        return choices;
    }

    private static string Picked(List<Choice> choices)
    {
        foreach (var choice in choices)
        {
            if (choice.Waiting)
                return choice.Words;
        }
        foreach (var choice in choices)
        {
            if (choice.Current)
                return choice.Words;
        }
        return choices.Count > 0 ? choices[0].Words : string.Empty;
    }

    internal void Refresh()
    {
        if (Player.Target is not { IsDestroyed: false } player || player.Provider is not { IsDestroyed: false } video || _wide <= 0f)
            return;
        var languages = Languages(video);
        var subtitles = Subtitles(video);
        var output = player.AudioOutput.Target is { IsDestroyed: false } there ? there : null;
        bool may = player.MayDrive;

        _signature.Clear();
        _signature.Append(LocaleManager.CurrentLocale).Append(_parts.Generation).Append((int)Page).Append(may).Append('\n');
        if (Page == VideoOptionsPage.Main)
        {
            _signature.Append((int)player.Projection.Value).Append((int)player.StereoLayout.Value).Append(video.Loop).Append(player.ShowStats.Value)
                .Append(video.URL.Value != null).Append(video.IsStreaming).Append(output?.HeardGlobally).Append(output?.AuthoredGlobal)
                .Append(languages.Count < 2).Append(Picked(languages)).Append('|').Append(subtitles.Count).Append(Picked(subtitles));
        }
        else
        {
            foreach (var choice in Page == VideoOptionsPage.Language ? languages : subtitles)
                _signature.Append(choice.Current ? '*' : ' ').Append(choice.Words).Append('\n');
        }
        string signature = _signature.ToString();
        if (signature == _shown)
            return;
        bool same = _shown.Length > 0;
        _shown = signature;

        float scrolled = same && _scroll is { IsDestroyed: false } old ? old.Scroll.Value.y : 0f;
        float room = _high - FromFoot - FromTop;
        // always counts the left eye row, or the card would resize under the pointer when 3D is switched on
        float full = PadTop + PadFoot + HeadTall * 3f + RowTall * 9f;
        _scale = System.Math.Clamp((room - 6f) / full, LeastScale, FullScale);

        _body?.Destroy();
        _body = SettingsUI.Fill(_card, "Body");
        _scroll = null;
        var viewport = SettingsUI.Fill(_body, "Viewport", 1f, 4f, 1f, 4f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _rows = SettingsUI.Child(viewport, "Rows", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _top = PadTop * _scale - 4f;
        if (Page == VideoOptionsPage.Main)
            Main(player, video, output, languages, subtitles, may);
        else
            List(Page == VideoOptionsPage.Language ? MediaLocale.Language : MediaLocale.Subtitles, Page == VideoOptionsPage.Language ? languages : subtitles);

        float tall = _top + PadFoot * _scale;
        float wide = MathF.Min(Width * _scale, _wide - 24f);
        float high = MathF.Min(tall + 8f, room);
        float right = MathF.Min(FromRight, _wide - wide - 12f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_card), new float2(-right - wide, FromFoot), new float2(-right, FromFoot + high));
        _plate.CornerRadius.Value = 16f * _scale;
        SettingsUI.SetOffsets(SettingsUI.Rect(_rows), new float2(0f, -tall), float2.Zero);
        if (tall + 8f <= high + 0.5f)
            return;
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.Content.Target = SettingsUI.Rect(_rows);
        _scroll.RowsActOnRelease.Value = true;
        _scroll.Scroll.Value = new float2(0f, scrolled);
        DashScrollbar.OnRightEdge(_body, 0f, 10f, 10f, 0.8f).Bind(_scroll, SettingsUI.Rect(viewport), SettingsUI.Rect(_rows));
    }

    private void Main(VideoPlayer player, VideoProvider video, WorldAudioOutput? output, List<Choice> languages, List<Choice> subtitles, bool may)
    {
        string refused = may ? string.Empty : MediaLocale.Refused.Resolve();
        Head(MediaLocale.Picture);
        var shape = player.Projection.Value;
        Strip("Shape", MediaLocale.Shape.Resolve(), may, new Item(MediaLocale.Flat.Resolve(), shape == VideoProjection.Flat, () => _press(MediaPress.Flat), refused),
            new Item("180", shape == VideoProjection.Sphere180, () => _press(MediaPress.Sphere180), refused),
            new Item("360", shape == VideoProjection.Sphere360, () => _press(MediaPress.Sphere360), refused));
        var depth = player.StereoLayout.Value;
        bool side = depth is StereoLayout.SideBySideLR or StereoLayout.SideBySideRL, over = depth is StereoLayout.TopBottomLR or StereoLayout.TopBottomRL;
        Strip("Stereo", MediaLocale.Stereo.Resolve(), may, new Item(MediaLocale.Off.Resolve(), depth == StereoLayout.None, () => _press(MediaPress.StereoOff), refused),
            new Item(MediaLocale.SideBySide.Resolve(), side, () => _press(MediaPress.SideBySideLeft), refused),
            new Item(MediaLocale.TopBottom.Resolve(), over, () => _press(MediaPress.TopBottomTop), refused));
        if (side)
            Strip("LeftEye", MediaLocale.LeftEye.Resolve(), may,
                new Item(MediaLocale.LeftHalf.Resolve(), depth == StereoLayout.SideBySideLR, () => _press(MediaPress.SideBySideLeft), refused),
                new Item(MediaLocale.RightHalf.Resolve(), depth == StereoLayout.SideBySideRL, () => _press(MediaPress.SideBySideRight), refused));
        else if (over)
            Strip("LeftEye", MediaLocale.LeftEye.Resolve(), may,
                new Item(MediaLocale.TopHalf.Resolve(), depth == StereoLayout.TopBottomLR, () => _press(MediaPress.TopBottomTop), refused),
                new Item(MediaLocale.BottomHalf.Resolve(), depth == StereoLayout.TopBottomRL, () => _press(MediaPress.TopBottomBottom), refused));

        Head(MediaLocale.OnlyYou);
        bool many = languages.Count > 1;
        Pick("Language", MediaLocale.Language, many ? Picked(languages) : MediaLocale.OnlyOne.Resolve(), many,
            (many ? MediaLocale.OnlyYouTip : MediaLocale.OneAudio).Resolve(), () => Turn(VideoOptionsPage.Language));
        bool some = subtitles.Count > 0;
        Pick("Subtitles", MediaLocale.Subtitles, some ? Picked(subtitles) : MediaLocale.NoneHere.Resolve(), some,
            (some ? MediaLocale.OnlyYouTip : MediaLocale.NoSubtitles).Resolve(), () => Turn(VideoOptionsPage.Subtitles));
        if (output != null)
        {
            bool global = output.HeardGlobally;
            string screen = MediaLocale.Screen.Resolve(), around = MediaLocale.AllAround.Resolve();
            string usual = "\n" + MediaLocale.WorldDefault(output.AuthoredGlobal ? around : screen).Resolve();
            // picking what the world already does drops the override, so a later change to the world default reaches you
            Strip("SoundFrom", MediaLocale.SoundFrom.Resolve(), true,
                new Item(screen, !global, () => Hear(output, false), MediaLocale.ScreenHint.Resolve() + usual),
                new Item(around, global, () => Hear(output, true), MediaLocale.AroundHint.Resolve() + usual));
        }

        Head(MediaLocale.More);
        Switch("Loop", MediaLocale.Loop, video.Loop, may, refused, () => _press(MediaPress.Loop));
        Switch("Stats", MediaLocale.ShowStats, player.ShowStats.Value, may, refused, () => _press(MediaPress.Stats));
        StopRow(may, may ? MediaLocale.StopTip.Resolve() : refused);
    }

    private void Hear(WorldAudioOutput output, bool around)
    {
        output.LocalGlobal = output.AuthoredGlobal == around ? null : around;
        Refresh();
    }

    private readonly record struct Item(string Words, bool On, Action Press, string Tip);

    private void Head(in LocaleText words)
    {
        float size = 12f * _scale;
        var text = Line("Head", words.Resolve(), size, MediaLook.Dim, Pad * _scale, _top + 6f * _scale, Inner, (HeadTall - 6f) * _scale, strong: true);
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _top += HeadTall * _scale;
    }

    private Text Line(string name, string words, float size, in color ink, float x, float top, float width, float height, bool strong = false)
    {
        var text = _parts.Label(_rows, name, size, ink, x, top, width, height, strong: strong, shrink: true);
        text.AutoSizeFloor.Value = 9f;
        text.Content.Value = words;
        _paint.Ink(text.Color, ink);
        return text;
    }

    // a label too long for the space beside its control goes above it
    private float Row(string name, string words, float control, out float top)
    {
        float tall = RowTall * _scale;
        float need = _parts.Width(words, RowSize * _scale, strong: true) + 2f;
        float left = Inner - control - 10f * _scale;
        if (need > left && control > Inner * 0.55f)
        {
            Line(name, words, RowSize * _scale, MediaLook.Text, Pad * _scale, _top, Inner, 30f * _scale, strong: true);
            top = _top + 28f * _scale;
            _top += 28f * _scale + tall;
            return top + tall * 0.5f - 2f * _scale;
        }
        Line(name, words, RowSize * _scale, MediaLook.Text, Pad * _scale, _top, MathF.Max(20f, left), tall, strong: true);
        top = _top;
        _top += tall;
        return top + tall * 0.5f;
    }

    private void Strip(string name, string words, bool may, params Item[] items)
    {
        float pad = 3f * _scale, gap = 2f * _scale, size = ItemSize * _scale;
        var widths = new float[items.Length];
        float total = pad * 2f + gap * (items.Length - 1);
        for (int i = 0; i < items.Length; i++)
        {
            widths[i] = MathF.Ceiling(_parts.Width(items[i].Words, size, strong: true)) + 20f * _scale;
            total += widths[i];
        }
        if (total > Inner)
        {
            float squeeze = (Inner - pad * 2f - gap * (items.Length - 1)) / (total - pad * 2f - gap * (items.Length - 1));
            for (int i = 0; i < widths.Length; i++)
                widths[i] *= squeeze;
            total = Inner;
        }
        float middle = Row(name + "Label", words, total, out _);
        float tall = StripTall * _scale;
        var well = BoardParts.Box(_rows, name, Pad * _scale + Inner - total, middle - tall * 0.5f, total, tall);
        _paint.Ink(SettingsUI.Panel(well, color.Transparent, color.Transparent, 9f * _scale).Color, MediaLook.Well);
        float x = pad;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var slot = BoardParts.Box(well, "Item" + i, x, pad, widths[i], tall - pad * 2f);
            x += widths[i] + gap;
            var plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 7f * _scale);
            var ink = item.On ? color.White : MediaLook.Dim;
            var text = SettingsUI.FillLabel(slot, "Text", _parts.Strong, size, ink, shrinkToFit: true);
            text.AutoSizeFloor.Value = 8f;
            text.Content.Value = item.Words;
            _paint.Ink(text.Color, ink.WithAlpha(may ? 1f : 0.45f));
            Press(slot, plate, item.On ? DashTheme.Accent.WithAlpha(may ? 1f : 0.4f) : color.Transparent, item.On ? DashTheme.AccentHover : MediaLook.Hover, item.Tip, item.Press);
        }
    }

    private void Press(Slot slot, RoundedPanel plate, color rest, color over, string tip, Action act)
    {
        _paint.Ink(plate.Color, rest);
        var button = slot.AttachComponent<Button>();
        button.UnfocusOnPress.Value = true;
        button.Tip.Value = tip;
        button.HoverEntered += _ => _paint.Ink(plate.Color, over);
        button.HoverExited += _ => _paint.Ink(plate.Color, rest);
        button.Clicked += (_, _) => act();
    }

    private void Pick(string name, in LocaleText words, string value, bool can, string tip, Action open)
    {
        float size = ItemSize * _scale, arrow = can ? 12f * _scale : 0f;
        string label = words.Resolve();
        float most = Inner - MathF.Min(_parts.Width(label, RowSize * _scale, strong: true) + 14f, Inner * 0.5f);
        float wide = MathF.Min(most, MathF.Ceiling(_parts.Width(value, size, strong: true)) + 20f * _scale + (can ? arrow + 8f * _scale : 0f) + 2f);
        float middle = Row(name + "Label", label, wide, out _);
        float tall = (StripTall - 1f) * _scale;
        var slot = BoardParts.Box(_rows, name, Pad * _scale + Inner - wide, middle - tall * 0.5f, wide, tall);
        var plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 9f * _scale);
        var text = SettingsUI.Label(slot, "Value", _parts.Strong, size, MediaLook.Text, TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(10f * _scale, 0f), new float2(-10f * _scale - (can ? arrow + 6f * _scale : 0f), 0f));
        text.HitTarget.Value = false;
        text.Content.Value = value;
        _paint.Ink(text.Color, can ? MediaLook.Text : MediaLook.Faint);
        if (can)
        {
            var icon = _parts.Icon(slot, "chevron-down", MediaLook.Dim, arrow);
            icon.HitTarget.Value = false;
            var at = SettingsUI.Rect(icon.Slot);
            SettingsUI.SetAnchors(at, new float2(1f, 0.5f), new float2(1f, 0.5f));
            SettingsUI.SetOffsets(at, new float2(-10f * _scale - arrow, -arrow * 0.5f), new float2(-10f * _scale, arrow * 0.5f));
            _paint.Ink(icon.Tint, MediaLook.Dim);
        }
        Press(slot, plate, MediaLook.Well, can ? DashTheme.Surface : MediaLook.Well, tip, () =>
        {
            if (can)
                open();
        });
    }

    private void Switch(string name, in LocaleText words, bool on, bool may, string tip, Action flip)
    {
        float wide = 38f * _scale, tall = 22f * _scale, knob = 14f * _scale, inset = 4f * _scale;
        float middle = Row(name + "Label", words.Resolve(), wide, out _);
        var slot = BoardParts.Box(_rows, name, Pad * _scale + Inner - wide, middle - tall * 0.5f, wide, tall);
        var plate = SettingsUI.Panel(slot, color.Transparent, color.White, tall * 0.5f);
        _paint.Ink(plate.OutlineColor, MediaLook.Rim);
        var dot = BoardParts.Box(slot, "Knob", on ? wide - inset - knob : inset, inset, knob, knob);
        _paint.Ink(SettingsUI.Panel(dot, color.Transparent, color.Transparent, knob * 0.5f).Color, color.White.WithAlpha(may ? 1f : 0.4f));
        Press(slot, plate, on ? DashTheme.Accent.WithAlpha(may ? 1f : 0.4f) : MediaLook.Well, on ? DashTheme.AccentHover : DashTheme.Surface, tip, flip);
        slot.GetComponent<Button>()!.HitOutset.Value = 6f;
    }

    private void StopRow(bool may, string tip)
    {
        float wide = 38f * _scale, tall = 28f * _scale;
        float middle = Row("StopLabel", MediaLocale.Stop.Resolve(), wide, out _);
        var slot = BoardParts.Box(_rows, "Stop", Pad * _scale + Inner - wide, middle - tall * 0.5f, wide, tall);
        var plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 9f * _scale);
        var mark = SettingsUI.Child(slot, "Mark", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-5.5f, -5.5f) * _scale, new float2(5.5f, 5.5f) * _scale);
        _paint.Ink(SettingsUI.Panel(mark, color.Transparent, color.Transparent, 2.5f * _scale).Color, MediaLook.Text.WithAlpha(may ? 1f : 0.4f));
        Press(slot, plate, MediaLook.Well, DashTheme.Surface, tip, () => _press(MediaPress.Stop));
    }

    private void List(in LocaleText title, List<Choice> choices)
    {
        float tall = RowTall * _scale;
        var back = BoardParts.Box(_rows, "Back", 8f * _scale, _top, Width * _scale - 16f * _scale, tall);
        var plate = SettingsUI.Panel(back, color.Transparent, color.Transparent, 9f * _scale);
        var icon = _parts.Icon(back, "back", MediaLook.Dim, 16f * _scale);
        icon.HitTarget.Value = false;
        var at = SettingsUI.Rect(icon.Slot);
        SettingsUI.SetAnchors(at, new float2(0f, 0.5f), new float2(0f, 0.5f));
        SettingsUI.SetOffsets(at, new float2(8f, -8f) * _scale, new float2(24f, 8f) * _scale);
        _paint.Ink(icon.Tint, MediaLook.Dim);
        var name = _parts.Label(back, "Title", RowSize * _scale, MediaLook.Text, 32f * _scale, 0f, Inner - 30f * _scale, tall, strong: true);
        name.Content.Value = title.Resolve();
        _paint.Ink(name.Color, MediaLook.Text);
        Press(back, plate, color.Transparent, MediaLook.Hover, MediaLocale.OnlyYouTip.Resolve(), () => Turn(VideoOptionsPage.Main));
        _top += tall + 2f * _scale;

        if (choices.Count == 0)
        {
            Line("None", (Page == VideoOptionsPage.Language ? MediaLocale.OneAudio : MediaLocale.NoSubtitles).Resolve(), ItemSize * _scale, MediaLook.Dim,
                Pad * _scale, _top, Inner, ItemTall * _scale);
            _top += ItemTall * _scale;
            return;
        }
        for (int i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            float high = ItemTall * _scale;
            var slot = BoardParts.Box(_rows, "Choice" + i, 8f * _scale, _top, Width * _scale - 24f * _scale, high - 2f * _scale);
            var ground = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 8f * _scale);
            var words = _parts.Label(slot, "Text", 13.5f * _scale, MediaLook.Text, 32f * _scale, 0f, Inner - 48f * _scale, high - 2f * _scale, strong: choice.Current);
            words.Content.Value = choice.Words;
            _paint.Ink(words.Color, choice.Current ? MediaLook.Text : MediaLook.Dim);
            if (choice.Current)
            {
                var tick = _parts.Icon(slot, "check", DashTheme.Accent, 14f * _scale);
                tick.HitTarget.Value = false;
                var place = SettingsUI.Rect(tick.Slot);
                SettingsUI.SetAnchors(place, new float2(0f, 0.5f), new float2(0f, 0.5f));
                SettingsUI.SetOffsets(place, new float2(9f, -7f) * _scale, new float2(23f, 7f) * _scale);
                _paint.Ink(tick.Tint, DashTheme.Accent);
            }
            Press(slot, ground, choice.Current ? DashTheme.Accent.WithAlpha(0.12f) : color.Transparent, MediaLook.Hover, string.Empty, () =>
            {
                choice.Pick();
                Refresh();
            });
            _top += high;
        }
    }
}
