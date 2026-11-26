// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;
using Lumora.Core.Casting;
using Lumora.Script;

namespace Lumora.Core.Components.Casting;

// panels are local so controls cannot operate another peers share
// only the sharer owns lifecycle changes and replicates removal - xlinka
[ComponentCategory("Network")]
public sealed class ScreenCast : Component
{
    public readonly SyncRef<ScreenCastStream> Stream;
    public readonly SyncRef<ScreenCastTexture> Texture;

    // metres across, the panel is laid out in canvas units and scaled to this
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PanelWidth;

    private const float CanvasWidth = 1000f;
    private const float CanvasHeight = 664f;
    private const float Pad = 16f;
    private const float HeaderTop = 12f;
    private const float HeaderHeight = 40f;
    private const float PictureTop = 60f;
    private const float PictureHeight = 540f;
    private const float FooterTop = 610f;
    private const float FooterHeight = 40f;
    private const float BackingMargin = 0.012f;
    private const float BackingDepth = 0.004f;
    private const float ColliderThickness = 0.012f;
    private const float PollSeconds = 0.25f;

    private static class Words
    {
        public static readonly LocaleText Title = "ScreenCast.Title".AsLocale("{0}'s screen");
        public static readonly LocaleText Untitled = "ScreenCast.Untitled".AsLocale("Shared screen");
        public static readonly LocaleText Live = "ScreenCast.Live".AsLocale("LIVE");
        public static readonly LocaleText Paused = "ScreenCast.Paused".AsLocale("PAUSED");
        public static readonly LocaleText Waiting = "ScreenCast.Waiting".AsLocale("WAITING");
        public static readonly LocaleText Starting = "ScreenCast.Starting".AsLocale("Starting the picture...");
        public static readonly LocaleText Catching = "ScreenCast.Catching".AsLocale("Catching up with the picture...");
        public static readonly LocaleText Pause = "ScreenCast.Pause".AsLocale("Pause");
        public static readonly LocaleText Resume = "ScreenCast.Resume".AsLocale("Resume");
        public static readonly LocaleText Stop = "ScreenCast.Stop".AsLocale("Stop sharing");
        public static readonly LocaleText Watching = "ScreenCast.Watching".AsLocale("{0} · {1} · {2} Mbit/s · {3} watching · {4}% lost");
        public static readonly LocaleText Viewing = "ScreenCast.Viewing".AsLocale("{0} · {1}% lost");
    }

    private bool _built;
    private Slot? _panel;
    private Slot? _backing;
    private RoundedQuadMesh? _backingMesh;
    private BoxCollider? _backingCollider;
    private FontProvider? _font;
    private FontProvider? _strong;
    private Text? _title;
    private Text? _state;
    private RoundedPanel? _statePlate;
    private Text? _notice;
    private Text? _stats;
    private RawImage? _picture;
    private Slot? _controls;
    private Text? _pauseLabel;
    private Text? _stopLabel;
    private float _lastPanelWidth = -1f;
    private float _poll;
    private bool _stopping;

    public ScreenCast()
    {
        Stream = new SyncRef<ScreenCastStream>(this);
        Texture = new SyncRef<ScreenCastTexture>(this);
        PanelWidth = new Sync<float>(this, 1f);
    }

    public User? Sharer => Stream.Target?.Owner;

    public bool IsMine => Sharer != null && ReferenceEquals(Sharer, World?.LocalUser);

    public bool IsPaused => Stream.Target?.Paused.Value == true;

    // SHARER ACTIONS, the sharer's machine only

    public bool SetPaused(bool paused)
    {
        if (!IsMine || Stream.Target is not { IsDestroyed: false } stream)
            return false;
        stream.SetPaused(paused);
        Repaint();
        return true;
    }

    // ends the share for everyone. the stream goes with the slot
    public bool Stop()
    {
        if (!IsMine || _stopping)
            return false;
        _stopping = true;
        var stream = Stream.Target;
        var owner = stream?.Owner;
        stream?.StopSending();
        ScreenCastShare.Forget(this);
        try
        {
            if (Slot is { IsDestroyed: false } slot && !slot.IsRootSlot)
                slot.Destroy();
        }
        catch (UnauthorizedAccessException)
        {
        }
        if (stream != null && owner != null && !stream.IsDestroyed)
            owner.RemoveStream(stream);
        return true;
    }

    // LIFECYCLE

    public override void OnStart()
    {
        base.OnStart();
        BuildPanel();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_built)
            BuildPanel();
        UpdateSurfaces();

        _poll -= World?.Time?.Delta ?? 0f;
        if (_poll > 0f)
            return;
        _poll = PollSeconds;
        if (IsMine)
            KeepAlive();
        Repaint();
    }

    private void KeepAlive()
    {
        var stream = Stream.Target;
        var world = World;
        if (stream == null || stream.IsDestroyed || world == null)
        {
            Stop();
            return;
        }
        var sender = stream.Sender;
        if (sender == null)
        {
            ScreenCastShare.NoteEnded(this, "ScreenCast.Ended.Session".AsLocale("The share ended with the session."));
            Stop();
            return;
        }
        if (sender.Failed)
        {
            ScreenCastShare.NoteEnded(this, sender.Problem);
            Stop();
            return;
        }
        if (!ScreenCastStream.MaySend(world, world.LocalUser))
        {
            ScreenCastShare.NoteEnded(this, ScreenCastShare.RoleRefused);
            Stop();
        }
    }

    public override void OnDestroy()
    {
        if (IsMine && !_stopping)
        {
            var stream = Stream.Target;
            stream?.StopSending();
            ScreenCastShare.Forget(this);
            if (stream != null && stream.Owner is { } owner && !stream.IsDestroyed)
                owner.RemoveStream(stream);
        }
        DestroyLocal(_panel);
        DestroyLocal(_backing);
        DestroyLocal(_font?.Slot);
        _panel = null;
        _backing = null;
        base.OnDestroy();
    }

    private static void DestroyLocal(Slot? slot)
    {
        if (slot != null && !slot.IsDestroyed)
            slot.Destroy();
    }

    // SURFACES

    private void UpdateSurfaces()
    {
        float width = PanelWidth.Value;
        if (!float.IsFinite(width) || width < 0.05f)
            width = 0.05f;
        if (width == _lastPanelWidth || _panel == null)
            return;
        _lastPanelWidth = width;
        float scale = width / CanvasWidth;
        float height = CanvasHeight * scale;
        var size = new float2(width + BackingMargin * 2f, height + BackingMargin * 2f);
        if (!_panel.IsDestroyed)
            _panel.LocalScale.Value = new float3(scale, scale, scale);
        if (_backingMesh is { IsDestroyed: false })
            _backingMesh.Size.Value = size;
        if (_backingCollider is { IsDestroyed: false })
        {
            _backingCollider.Size.Value = new float3(size.x, size.y, ColliderThickness);
            _backingCollider.Offset.Value = new float3(0f, 0f, -ColliderThickness * 0.5f);
        }
    }

    // BUILD
    // local slots on every machine, sharer included, never saved or sent, a late joiner builds its own

    private void BuildPanel()
    {
        if (_built || Slot == null || Slot.IsDestroyed || World == null)
            return;
        _built = true;

        var fonts = Slot.AddLocalSlot("Cast Fonts");
        _font = Font(fonts, ImportDialog.ResolveFontUrl(World) ?? DashTheme.FontRegular);
        _strong = Font(fonts, DashTheme.FontSemibold);

        _backing = Slot.AddLocalSlot("Cast Backing");
        _backing.LocalPosition.Value = new float3(0f, 0f, -BackingDepth);
        _backingMesh = _backing.AttachComponent<RoundedQuadMesh>();
        _backingMesh.CornerRadius.Value = 0.02f;
        _backingMesh.CornerSegments.Value = 4;
        _backingMesh.DualSided.Value = false;
        var glass = DashGlass.Attach(_backing);
        var renderer = _backing.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _backingMesh;
        renderer.Material.Target = glass;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _backingCollider = _backing.AttachComponent<BoxCollider>();

        _panel = Slot.AddLocalSlot("Cast Panel");
        var rect = _panel.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(CanvasWidth * -0.5f, CanvasHeight * -0.5f);
        rect.OffsetMax.Value = new float2(CanvasWidth * 0.5f, CanvasHeight * 0.5f);
        var canvas = _panel.AttachComponent<Canvas>();
        canvas.MaxViewDistance.Value = 40f;
        SettingsUI.Panel(_panel, DashTheme.GlassBackdrop, DashTheme.OutlineStrong, DashTheme.RadiusPanel);

        var content = SettingsUI.Fill(_panel, "Content");
        content.AttachComponent<GraphicChunkRoot>();

        _title = Label(content, "Title", _strong, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            Pad + 4f, HeaderTop, 700f, HeaderHeight);
        var pill = Box(content, "State", CanvasWidth - Pad - 120f, HeaderTop + 6f, 120f, 28f);
        _statePlate = SettingsUI.Panel(pill, DashTheme.Surface, color.Transparent, 14f);
        _state = SettingsUI.FillLabel(pill, "Text", _strong, DashTheme.FontLabel, DashTheme.TextDim, shrinkToFit: true);

        // the picture gets its own chunk, its texture changes in place every frame and that must never re-mesh the rest
        var frame = Box(content, "Frame", Pad + 4f, PictureTop, CanvasWidth - (Pad + 4f) * 2f, PictureHeight);
        SettingsUI.Panel(frame, new color(0f, 0f, 0f, 1f), DashTheme.Outline, DashTheme.RadiusCard);
        _notice = SettingsUI.FillLabel(frame, "Notice", _font, DashTheme.FontBody, DashTheme.TextDim);
        var picture = SettingsUI.Fill(frame, "Picture", 4f, 4f, 4f, 4f);
        picture.AttachComponent<GraphicChunkRoot>();
        _picture = picture.AttachComponent<RawImage>();
        _picture.PreserveAspect.Value = true;
        _picture.Texture.Target = Texture.Target!;

        _stats = Label(content, "Stats", _font, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            Pad + 4f, FooterTop, 560f, FooterHeight);

        _controls = Box(content, "Controls", CanvasWidth - Pad - 320f, FooterTop, 320f, FooterHeight);
        var pause = Box(_controls, "Pause", 0f, 0f, 140f, FooterHeight);
        NewControl(pause, () => SetPaused(!IsPaused));
        _pauseLabel = SettingsUI.FillLabel(pause, "Text", _strong, DashTheme.FontSmall, DashTheme.Text);
        var stop = Box(_controls, "Stop", 152f, 0f, 168f, FooterHeight);
        var stopButton = NewControl(stop, () => Stop());
        // stopping takes the share down for everyone, so it acts on release, a press that slides off doesnt count
        stopButton.ActOnRelease.Value = true;
        _stopLabel = SettingsUI.FillLabel(stop, "Text", _strong, DashTheme.FontSmall, DashTheme.Negative);

        _lastPanelWidth = -1f;
        UpdateSurfaces();
        Repaint();
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    private Button NewControl(Slot slot, Action onClick)
    {
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, context) =>
        {
            if (context.Actor == null || ReferenceEquals(context.Actor, World?.LocalUser))
                onClick();
        };
        button.AddColorDriver(plate.Color, DashTheme.Surface, InteractionColorMode.Direct);
        return button;
    }

    private static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    private static Text Label(Slot parent, string name, FontProvider? font, float size, in color tint,
        TextHorizontalAlignment align, float x, float top, float width, float height)
        => SettingsUI.Label(parent, name, font, size, tint, align, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top), shrinkToFit: true);

    // PAINT

    private void Repaint()
    {
        if (_panel == null || _panel.IsDestroyed)
            return;
        var stream = Stream.Target;
        bool mine = IsMine;
        bool paused = IsPaused;
        bool picture = stream?.HasPicture == true;
        // a dropped frame mended within a second keeps the last good picture up and stays live
        bool synced = mine || stream?.Receiver?.Live == true;
        string name = Sharer?.UserName.Value ?? string.Empty;

        SetText(_title, name.Length > 0 ? Words.Title.WithArgs(name).Resolve() : Words.Untitled.Resolve());

        var state = paused ? Words.Paused : picture && synced ? Words.Live : Words.Waiting;
        var tint = paused ? DashTheme.Warning : picture && synced ? DashTheme.Negative : DashTheme.TextDim;
        SetText(_state, state.Resolve());
        SetColor(_state, tint);
        if (_statePlate is { IsDestroyed: false })
            SettingsUI.SetFill(_statePlate, tint.WithAlpha(0.16f));

        if (_picture is { IsDestroyed: false } image && !ReferenceEquals(image.Texture.Target, Texture.Target))
            image.Texture.Target = Texture.Target!;
        SetActive(_picture?.Slot, picture);
        var problem = mine ? stream?.Sender?.Problem ?? LocaleText.Empty : stream?.Receiver?.Problem ?? LocaleText.Empty;
        SetText(_notice, !problem.IsEmpty ? problem.Resolve() : picture ? Words.Catching.Resolve() : Words.Starting.Resolve());
        SetActive(_notice?.Slot, !picture || !problem.IsEmpty || !synced);

        SetText(_stats, StatsLine(stream, mine));
        SetActive(_controls, mine);
        SetText(_pauseLabel, (paused ? Words.Resume : Words.Pause).Resolve());
        SetText(_stopLabel, Words.Stop.Resolve());
    }

    private static string StatsLine(ScreenCastStream? stream, bool mine)
    {
        if (stream == null)
            return string.Empty;
        string size = stream.Width.Value > 0 ? $"{stream.Width.Value}x{stream.Height.Value}" : "-";
        if (mine && stream.Sender is { } sender)
            return Words.Watching.WithArgs(size, sender.EncoderName, (sender.Bitrate / 1e6f).ToString("0.0"), sender.Viewers,
                (sender.WorstLoss * 100f).ToString("0.0")).Resolve();
        if (stream.Receiver is { } receiver)
        {
            long seen = receiver.PiecesReceived + receiver.PiecesLost;
            float lost = seen > 0 ? 100f * receiver.PiecesLost / seen : 0f;
            return Words.Viewing.WithArgs(size, lost.ToString("0.0")).Resolve();
        }
        return size;
    }

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    private static void SetText(Text? text, string content)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (!string.Equals(text.Content.Value, content, StringComparison.Ordinal))
            text.Content.Value = content;
    }

    private static void SetColor(Text? text, in color tint)
    {
        if (text != null && !text.IsDestroyed && !text.Color.Value.Equals(tint))
            text.Color.Value = tint;
    }
}
