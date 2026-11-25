// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;

namespace Lumora.Core.Components.Media;

// Local to the opening peer; these playback choices never write synced fields.
[ComponentCategory("Media")]
public sealed class VideoOptionsPanel : Component
{
    public readonly SyncRef<VideoPlayer> Player;

    // pixels, scaled at placement like the chat column
    public const float PanelWidth = 470f;
    public const float PanelHeight = 900f;
    public const float FrameMargin = 30f;
    private const float FrameDepth = 6f;
    private const float Padding = 14f;
    private const float HeaderHeight = 74f;
    private const float HeadingHeight = 30f;
    private const float RowHeight = 42f;
    private const float NoteHeight = 24f;
    private const float RowSpacing = 6f;
    private const float PollSeconds = 0.2f;

    private FontProvider? _font;
    private FontProvider? _titleFont;
    private Slot? _rows;
    private RectTransform? _rowsRect;
    private RectTransform? _viewportRect;
    private ScrollRect? _scroll;
    private DashScrollbar? _bar;
    private bool _built;
    private float _poll;
    private string? _shown;
    private readonly List<Entry> _entries = new();
    private readonly StringBuilder _signature = new(512);

    private enum EntryKind : byte
    {
        Heading,
        Note,
        Choice,
        Pair,
    }

    private readonly struct Entry
    {
        public readonly EntryKind Kind;
        public readonly string Text;
        public readonly bool Current;
        public readonly Action? Pick;
        public readonly string SecondText;
        public readonly bool SecondCurrent;
        public readonly Action? SecondPick;

        public Entry(EntryKind kind, string text, bool current = false, Action? pick = null,
            string secondText = "", bool secondCurrent = false, Action? secondPick = null)
        {
            Kind = kind;
            Text = text;
            Current = current;
            Pick = pick;
            SecondText = secondText;
            SecondCurrent = secondCurrent;
            SecondPick = secondPick;
        }
    }

    public VideoOptionsPanel()
    {
        Player = new SyncRef<VideoPlayer>(this);
    }

    public override void OnStart()
    {
        base.OnStart();
        Build();
        Refresh(force: true);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Slot == null || !Slot.IsActive)
        {
            _poll = 0f;
            return;
        }
        _poll -= World?.Time?.Delta ?? 0f;
        if (_poll > 0f)
            return;
        _poll = PollSeconds;
        Refresh(force: false);
    }

    // BUILD

    private void Build()
    {
        if (_built || Slot == null || Slot.IsDestroyed)
            return;
        _built = true;

        var frameSlot = Slot.AddSlot("Frame");
        frameSlot.LocalPosition.Value = new float3(0f, 0f, -FrameDepth);
        var frameMesh = frameSlot.AttachComponent<RoundedQuadMesh>();
        frameMesh.Size.Value = new float2(PanelWidth + FrameMargin * 2f, PanelHeight + FrameMargin * 2f);
        frameMesh.CornerRadius.Value = FrameMargin;
        frameMesh.CornerSegments.Value = 4;
        frameMesh.DualSided.Value = false;
        var frameMaterial = DashGlass.Attach(frameSlot);
        var frameRenderer = frameSlot.AttachComponent<MeshRenderer>();
        frameRenderer.Mesh.Target = frameMesh;
        frameRenderer.Material.Target = frameMaterial;
        frameRenderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var root = Slot.AddSlot("OptionsPanel");
        var rect = root.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(PanelWidth * -0.5f, PanelHeight * -0.5f);
        rect.OffsetMax.Value = new float2(PanelWidth * 0.5f, PanelHeight * 0.5f);
        root.AttachComponent<Canvas>();
        SettingsUI.Panel(root, DashTheme.GlassBackdrop, DashTheme.OutlineStrong, DashTheme.RadiusPanel);

        var fontSlot = root.AddSlot("Font");
        _font = fontSlot.AttachComponent<FontProvider>();
        _font.URL.Value = ImportDialog.ResolveFontUrl(World) ?? DashTheme.FontRegular;
        if (_font.FallbackURLs.Count == 0)
            _font.FallbackURLs.Add(DashTheme.FontRegular);
        _titleFont = fontSlot.AttachComponent<FontProvider>();
        _titleFont.URL.Value = DashTheme.FontSemibold;
        if (_titleFont.FallbackURLs.Count == 0)
            _titleFont.FallbackURLs.Add(DashTheme.FontRegular);

        var content = root.AddSlot("Content");
        Fill(content.AttachComponent<RectTransform>());
        // own chunk so the row panels draw over the backdrop, same as the chat column
        content.AttachComponent<GraphicChunkRoot>();
        var column = content.AttachComponent<VerticalLayout>();
        column.Spacing.Value = 10f;
        column.PaddingLeft.Value = Padding;
        column.PaddingRight.Value = Padding;
        column.PaddingTop.Value = Padding;
        column.PaddingBottom.Value = Padding;
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;

        BuildHeader(content);

        var body = content.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        Metrics(body, 0f, 1f);
        var bodyLayout = body.AttachComponent<HorizontalLayout>();
        bodyLayout.Spacing.Value = 6f;
        bodyLayout.ForceExpandWidth.Value = false;
        bodyLayout.ForceExpandHeight.Value = true;

        var viewport = body.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        var viewportElement = viewport.AttachComponent<LayoutElement>();
        viewportElement.MinWidth.Value = 0f;
        viewportElement.PreferredWidth.Value = 0f;
        viewportElement.FlexibleWidth.Value = 1f;
        viewportElement.FlexibleHeight.Value = 1f;
        viewport.AttachComponent<Mask>().ShowMaskGraphic.Value = false;
        _scroll = viewport.AttachComponent<ScrollRect>();

        _rows = viewport.AddSlot("Rows");
        _rowsRect = _rows.AttachComponent<RectTransform>();
        _rowsRect.AnchorMin.Value = new float2(0f, 1f);
        _rowsRect.AnchorMax.Value = new float2(1f, 1f);
        _rowsRect.OffsetMin.Value = new float2(0f, -PanelHeight);
        _rowsRect.OffsetMax.Value = float2.Zero;
        var rowsLayout = _rows.AttachComponent<VerticalLayout>();
        rowsLayout.Spacing.Value = RowSpacing;
        rowsLayout.PaddingRight.Value = 2f;
        rowsLayout.ForceExpandWidth.Value = true;
        rowsLayout.ForceExpandHeight.Value = false;
        _scroll.Content.Target = _rowsRect;

        _bar = DashScrollbar.InColumn(body);
        _bar.Bind(_scroll, _viewportRect, _rowsRect);
    }

    private void BuildHeader(Slot content)
    {
        var header = content.AddSlot("Header");
        header.AttachComponent<RectTransform>();
        Metrics(header, HeaderHeight, 0f);
        SettingsUI.Panel(header, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var layout = header.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = 8f;
        layout.PaddingLeft.Value = 14f;
        layout.PaddingRight.Value = 8f;
        layout.PaddingTop.Value = 8f;
        layout.PaddingBottom.Value = 8f;
        layout.ForceExpandWidth.Value = false;
        layout.ForceExpandHeight.Value = true;

        var words = header.AddSlot("Words");
        words.AttachComponent<RectTransform>();
        var wordsElement = words.AttachComponent<LayoutElement>();
        wordsElement.MinWidth.Value = 0f;
        wordsElement.PreferredWidth.Value = 0f;
        wordsElement.FlexibleWidth.Value = 1f;
        var wordsLayout = words.AttachComponent<VerticalLayout>();
        wordsLayout.Spacing.Value = 2f;
        wordsLayout.ForceExpandWidth.Value = true;
        wordsLayout.ForceExpandHeight.Value = true;

        var ui = new UIBuilder(words);
        ui.Font(_titleFont);
        var title = ui.Text("VideoOptions.Title".AsLocale("Options"), 21f, DashTheme.Text);
        title.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        title.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        title.WordWrap.Value = false;
        ui.Font(_font);
        var note = ui.Text("VideoOptions.OnlyYou".AsLocale("What you pick here changes only what you see and hear."), 13f, DashTheme.TextMuted);
        note.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        note.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        note.WordWrap.Value = true;

        var closeUi = new UIBuilder(header);
        closeUi.Font(_titleFont);
        closeUi.PushStyle().MinWidth(36f).PreferredWidth(36f).FlexibleWidth(0f);
        var close = closeUi.Button("×", OnClosePressed, DashTheme.Field);
        closeUi.PopStyle();
        close.Slot.Name.Value = "Close";
        foreach (var driver in close.ColorDrivers)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            driver.HighlightColor.Value = DashTheme.Negative;
            driver.PressedColor.Value = DashTheme.SurfacePressed;
            driver.Apply();
        }
    }

    public void OnClosePressed(Button button, UIInteractionContext context)
    {
        var player = Player.Target;
        if (player != null && !player.IsDestroyed)
            player.CloseOptions();
        else if (Slot is { IsDestroyed: false } slot && slot.IsLocalElement)
            slot.Destroy();
    }

    // CHOICES

    private void Refresh(bool force)
    {
        var player = Player.Target;
        var video = player?.Provider;
        if (player == null || player.IsDestroyed || video == null || video.IsDestroyed || _rows == null)
            return;

        _entries.Clear();
        AddAudio(video);
        AddSubtitles(video);
        AddSound(player.AudioOutput.Target);

        _signature.Clear();
        _signature.Append(LocaleManager.CurrentLocale).Append('\n');
        foreach (var entry in _entries)
        {
            _signature.Append((int)entry.Kind).Append(entry.Current ? '*' : ' ').Append(entry.Text)
                .Append('|').Append(entry.SecondCurrent ? '*' : ' ').Append(entry.SecondText).Append('\n');
        }
        string signature = _signature.ToString();
        if (!force && signature == _shown)
            return;
        _shown = signature;
        Rebuild();
    }

    private void AddAudio(VideoTextureProvider video)
    {
        _entries.Add(new Entry(EntryKind.Heading, "VideoOptions.Audio".AsLocale("Audio track").Resolve()));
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
            bool current = track >= 0 && track == tracks.CurrentAudio;
            rows.Add((language, language, track, current));
        }
        foreach (var candidate in tracks.AudioTracks)
        {
            if (used.Contains(candidate.Index))
                continue;
            rows.Add((candidate.Language, candidate.Name, candidate.Index, candidate.Index == tracks.CurrentAudio));
        }

        if (rows.Count < 2)
        {
            _entries.Add(new Entry(EntryKind.Note, "VideoOptions.OneAudio".AsLocale("This video has one audio track.").Resolve()));
            return;
        }

        var names = new List<(string? Language, string Name)>(rows.Count);
        foreach (var row in rows)
            names.Add((row.Language, row.Name));
        var labels = MediaLanguages.Labels(names);
        bool anyCurrent = false;
        foreach (var row in rows)
            anyCurrent |= row.Current;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            string label = labels[i];
            if (pending != null && MediaLanguages.Same(row.Language, pending))
                label = "VideoOptions.Loading".AsLocale("{0} (loading)", label).Resolve();
            else if (offered.Count > 1 && MediaLanguages.Same(row.Language, original))
                label = "VideoOptions.Original".AsLocale("{0} (original)", label).Resolve();
            // select the original track until the decoder reports its actual selection - xlinka
            bool current = row.Current || (!anyCurrent && pending == null && offered.Count > 0 && MediaLanguages.Same(row.Language, original));
            int track = row.Track;
            string? language = row.Language;
            Action pick = track >= 0
                ? () => video.ChooseAudioTrack(track)
                : () => video.ChooseAudioLanguage(language ?? string.Empty);
            _entries.Add(new Entry(EntryKind.Choice, label, current, pick));
        }
    }

    private void AddSubtitles(VideoTextureProvider video)
    {
        _entries.Add(new Entry(EntryKind.Heading, "VideoOptions.Subtitles".AsLocale("Subtitles").Resolve()));
        var tracks = video.Tracks;
        var subtitles = tracks.SubtitleTracks;
        if (subtitles.Count == 0)
        {
            _entries.Add(new Entry(EntryKind.Note, "VideoOptions.NoSubtitles".AsLocale("This video has no subtitles.").Resolve()));
            return;
        }

        int? chosen = video.ChosenSubtitle;
        int playing = tracks.CurrentSubtitle;
        _entries.Add(new Entry(EntryKind.Choice, "VideoOptions.Off".AsLocale("Off").Resolve(), playing < 0 && chosen == null,
            () => video.ChooseSubtitleTrack(null)));

        // written and automatic captions are told apart by the automatic mark, so each set only needs its own labels
        // apart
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
            string label = labels[i];
            if (track.Automatic)
                label = "VideoOptions.Automatic".AsLocale("{0} (automatic)", label).Resolve();
            bool current = playing == track.Index;
            if (!current && chosen == track.Index)
                label = "VideoOptions.Loading".AsLocale("{0} (loading)", label).Resolve();
            int index = track.Index;
            _entries.Add(new Entry(EntryKind.Choice, label, current || chosen == track.Index, () => video.ChooseSubtitleTrack(index)));
        }
    }

    private void AddSound(WorldAudioOutput? output)
    {
        _entries.Add(new Entry(EntryKind.Heading, "VideoOptions.Sound".AsLocale("Sound").Resolve()));
        if (output == null || output.IsDestroyed)
            return;
        bool global = output.HeardGlobally;
        string local = "VideoOptions.Local".AsLocale("Local").Resolve();
        string everywhere = "VideoOptions.Global".AsLocale("Global").Resolve();
        // picking what the world already does drops the override, so a later change to the world default reaches you
        _entries.Add(new Entry(EntryKind.Pair, local, !global, () => output.LocalGlobal = output.AuthoredGlobal ? false : (bool?)null,
            everywhere, global, () => output.LocalGlobal = output.AuthoredGlobal ? (bool?)null : true));
        _entries.Add(new Entry(EntryKind.Note, "VideoOptions.WorldDefault".AsLocale("World default: {0}", output.AuthoredGlobal ? everywhere : local).Resolve()));
        _entries.Add(new Entry(EntryKind.Note, "VideoOptions.LocalHint".AsLocale("Local: comes from the screen and gets quieter further away.").Resolve()));
        _entries.Add(new Entry(EntryKind.Note, "VideoOptions.GlobalHint".AsLocale("Global: the same level everywhere in the world.").Resolve()));
    }

    // ROWS

    private void Rebuild()
    {
        if (_rows == null || _rows.IsDestroyed)
            return;
        foreach (var old in new List<Slot>(_rows.Children))
            old.Destroy();

        float total = 0f;
        int index = 0;
        foreach (var entry in _entries)
        {
            float height = entry.Kind switch
            {
                EntryKind.Heading => HeadingHeight,
                EntryKind.Note => NoteHeight,
                _ => RowHeight,
            };
            if (index > 0)
                total += RowSpacing;
            total += height;
            var row = _rows.AddSlot("Row" + index++);
            row.AttachComponent<RectTransform>();
            Metrics(row, height, 0f);
            switch (entry.Kind)
            {
                case EntryKind.Heading:
                    RowText(row, entry.Text, 15f, DashTheme.TextDim, _titleFont, 4f);
                    break;
                case EntryKind.Note:
                    RowText(row, entry.Text, 13f, DashTheme.TextMuted, _font, 4f);
                    break;
                case EntryKind.Choice:
                    ChoiceButton(row, entry.Text, entry.Current, entry.Pick, fill: true);
                    break;
                case EntryKind.Pair:
                    var pair = row.AttachComponent<HorizontalLayout>();
                    pair.Spacing.Value = 6f;
                    pair.ForceExpandWidth.Value = true;
                    pair.ForceExpandHeight.Value = true;
                    ChoiceButton(row, entry.Text, entry.Current, entry.Pick, fill: false);
                    ChoiceButton(row, entry.SecondText, entry.SecondCurrent, entry.SecondPick, fill: false);
                    break;
            }
        }

        total += 4f;
        float viewportHeight = _viewportRect != null && !_viewportRect.IsDestroyed ? _viewportRect.LocalComputeRect.height : 0f;
        if (total < viewportHeight)
            total = viewportHeight;
        if (_rowsRect != null && !_rowsRect.IsDestroyed)
        {
            _rowsRect.OffsetMin.Value = new float2(0f, -total);
            _rowsRect.OffsetMax.Value = float2.Zero;
        }
        _bar?.Refresh();
    }

    private static void RowText(Slot row, string content, float size, in color tint, FontProvider? font, float inset)
    {
        var ui = new UIBuilder(row);
        ui.Font(font);
        var text = ui.Text(content, size, tint);
        var rect = text.Slot.GetComponent<RectTransform>() ?? text.Slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(inset, 0f);
        rect.OffsetMax.Value = float2.Zero;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
    }

    // closures are fine here, the rows are this machines own and never saved or copied
    private void ChoiceButton(Slot row, string label, bool current, Action? pick, bool fill)
    {
        var ui = new UIBuilder(row);
        ui.Font(_font);
        ui.FontSize(16f);
        ui.TextColor(current ? DashTheme.OnAccent : DashTheme.Text);
        var button = ui.Button(label, (_, _) => pick?.Invoke(), current ? DashTheme.Accent : DashTheme.Surface);
        if (fill)
        {
            var rect = button.Slot.GetComponent<RectTransform>()!;
            rect.AnchorMin.Value = float2.Zero;
            rect.AnchorMax.Value = float2.One;
            rect.OffsetMin.Value = float2.Zero;
            rect.OffsetMax.Value = float2.Zero;
            var text = button.Slot.FindChild("Text", recursive: false)?.GetComponent<Text>();
            if (text != null)
            {
                text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
                var textRect = text.Slot.GetComponent<RectTransform>();
                if (textRect != null)
                    textRect.OffsetMin.Value = new float2(14f, 0f);
            }
        }
        foreach (var driver in button.ColorDrivers)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            driver.NormalColor.Value = current ? DashTheme.Accent : DashTheme.Surface;
            driver.HighlightColor.Value = current ? DashTheme.AccentHover : DashTheme.SurfaceHover;
            driver.PressedColor.Value = current ? DashTheme.AccentPressed : DashTheme.SurfacePressed;
            driver.Apply();
        }
    }

    private static void Metrics(Slot slot, float height, float flexibleHeight)
    {
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        element.MinWidth.Value = 0f;
        element.PreferredWidth.Value = 0f;
        element.FlexibleWidth.Value = 1f;
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = flexibleHeight;
    }

    private static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }
}
