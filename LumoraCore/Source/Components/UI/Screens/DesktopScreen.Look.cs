// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Casting;
using Lumora.Core.Components.Assets;
using Lumora.Core.Desktop;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// three groups of tools, on one line while there is room and under each other when there isnt
public sealed partial class DesktopScreen
{
    private const float Margin = 16f;
    private const float TopMargin = 12f;
    private const float ToolGap = 8f;
    private const float GroupGap = 16f;
    private const float ToolHeight = QuickButton.Height;
    private const float StatusHeight = 24f;
    private const float FootHeight = 52f;
    private const float FootRight = 34f;
    private const float DisplayCell = 34f;
    private const float QualityWidth = 216f;
    private const float SlideWidth = 108f;
    private const float PercentWidth = 48f;
    private const float StatusLeast = 250f;

    private static readonly ScreenCastQuality[] Qualities = { ScreenCastQuality.Hd720p30, ScreenCastQuality.Hd1080p30, ScreenCastQuality.Hd1080p60 };
    private static readonly LocaleText ShareLabel = "Desktop.Share.Label".AsLocale("Share");
    private static readonly LocaleText ShareStart = "Desktop.Share.Start".AsLocale("Share to session");
    private static readonly LocaleText ShareStop = "Desktop.Share.Stop".AsLocale("Stop sharing");
    private static readonly LocaleText ShareSharing = "Desktop.Share.Sharing".AsLocale("You are sharing display {0} into {1}.");
    private static readonly LocaleText ShareIdle = "Desktop.Share.Idle".AsLocale("Everyone in the session sees the display picked above.");
    private static readonly LocaleText DisplayWord = "Desktop.Strip.Display".AsLocale("Display");
    private static readonly LocaleText BrightnessWord = "Desktop.Strip.Brightness".AsLocale("Brightness");
    private const float SharePoll = 0.25f;

    private static readonly color Hue = ActionColour.Of(ActionColour.Desktop);

    private Slot? _watch;
    private Slot? _keys;
    private Slot? _light;
    private Slot? _foot;
    private Slot? _share;
    private RectTransform? _displayRect;
    private RectTransform? _viewportRect;
    private RectTransform? _statusRect;
    private RectTransform? _shareStatusRect;
    private Text? _displayLabel;
    private Text? _lightLabel;
    private SettingsSegments? _qualityStrip;
    private QuickButton? _shareButton;
    private QuickButton? _chooseButton;
    private bool _chooseShown;
    private QuickButton[] _keyButtons = Array.Empty<QuickButton>();
    private Text? _shareStatus;
    private bool? _shareShown;
    private float _sharePoll;
    private float2 _laid;

    protected internal override bool ToEdges => true;

    protected override void BuildContent(UIBuilder builder)
    {
        if (ResolveDashboard() is not { } dash)
            return;
        var root = builder.Current;
        var fonts = new SettingsFonts { Regular = dash.Font.Target, Semibold = dash.FontSemibold.Target, Bold = dash.FontBold.Target };
        BuildTools(dash, root, fonts);
        BuildPicture(root);
        BuildFoot(dash, root, fonts);
        RefreshDisplays();
        RefreshToggles();
        RefreshShare();
    }

    private void BuildTools(Dashboard dash, Slot root, SettingsFonts fonts)
    {
        _watch = Group(root, "Watch");
        _displayLabel = Caption(_watch, "DisplayLabel", DisplayWord, TextHorizontalAlignment.Left);
        var displays = _watch.AddSlot("Displays");
        _displayRect = displays.AttachComponent<RectTransform>();
        _displayStrip = new SettingsSegments(displays, fonts);
        // only shown when the desktop can be asked again what to share (wayland with a portal that does windows)
        _chooseButton = QuickButton.InRow(dash, Cells(_watch, "Choose"), "Choose", "desktop", "Desktop.Strip.Choose".AsLocale("Select window or screen"), QuickButton.Look.Plain, ChooseSource, hue: Hue);
        _chooseButton.Slot.Parent!.ActiveSelf.Value = false;
        _follow = QuickButton.InRow(dash, Cells(_watch, "Follow"), "Follow", "location", "Desktop.Strip.Follow".AsLocale("Follow cursor"), QuickButton.Look.Plain, ToggleFollow, hue: Hue);
        _keyboardButton = QuickButton.InRow(dash, Cells(_watch, "Keyboard"), "Keyboard", "keyboard", "Desktop.Strip.Keyboard".AsLocale("Keyboard"), QuickButton.Look.Plain, ToggleKeyboard, hue: Hue);

        _keys = Group(root, "Keys");
        _keyButtons = new[]
        {
            QuickButton.InRow(dash, Cells(_keys, "Start"), "Start", "panes", "Desktop.Strip.Start".AsLocale("Start"), QuickButton.Look.Plain, () => Press(DesktopKey.Start)),
            QuickButton.InRow(dash, Cells(_keys, "Copy"), "Copy", "copy", "Desktop.Strip.Copy".AsLocale("Copy"), QuickButton.Look.Plain, () => Press(DesktopKey.Copy)),
            QuickButton.InRow(dash, Cells(_keys, "Paste"), "Paste", "paste", "Desktop.Strip.Paste".AsLocale("Paste"), QuickButton.Look.Plain, () => Press(DesktopKey.Paste)),
        };

        _light = Group(root, "Brightness");
        _lightLabel = Caption(_light, "Label", BrightnessWord, TextHorizontalAlignment.Left);
        var slide = SettingsUI.Child(_light, "Slide", new float2(1f, 0f), float2.One, new float2(-(SlideWidth + PercentWidth), 0f), new float2(-PercentWidth, 0f));
        slide.AttachComponent<DrawBatchRoot>();
        var range = SettingsCatalog.DesktopBrightness;
        var b = RowBuilder(slide);
        var slider = b.Slider(EngineSettings.DesktopBrightness, range.Min, range.Max, (_, v) =>
        {
            EngineSettings.DesktopBrightness = v;
            ApplyBrightness();
        });
        Pin(SettingsUI.Rect(slider.Slot), new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(0f, -11f), new float2(0f, 11f));
        _brightnessValue = SettingsUI.Label(_light, "Value", SemiboldFont, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Right,
            new float2(1f, 0f), float2.One, new float2(-44f, 0f), float2.Zero);
        _brightnessValue.Content.Value = Percent(EngineSettings.DesktopBrightness);
    }

    private static Slot Group(Slot root, string name)
        => SettingsUI.Child(root, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);

    private static Slot Cells(Slot group, string name)
    {
        var slot = SettingsUI.Child(group, name, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        var row = slot.AttachComponent<HorizontalLayout>();
        row.StretchWidth.Value = true;
        row.StretchHeight.Value = true;
        return slot;
    }

    private Text Caption(Slot group, string name, in LocaleText words, TextHorizontalAlignment align)
    {
        var text = SettingsUI.Label(group, name, SemiboldFont, DashTheme.FontSmall, DashTheme.TextDim, align, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero).Shrinks();
        text.HitTarget.Value = false;
        return LocaleTextRegistry.Bind(text, in words);
    }

    private void BuildPicture(Slot root)
    {
        var viewport = SettingsUI.Fill(root, "Viewport");
        _viewportRect = SettingsUI.Rect(viewport);
        var picture = SettingsUI.Fill(viewport, "Picture");
        _aspect = picture.AttachComponent<AspectRatioConstraint>();
        _aspect.Mode.Value = AspectRatioConstraint.AspectMode.FitInParent;
        _aspect.AspectRatio.Value = 16f / 9f;
        picture.AttachComponent<DrawBatchRoot>();
        _surface = picture.AttachComponent<DesktopPointerSurface>();
        _strips = SettingsUI.Fill(picture, "Strips");

        // own chunk so pointer movement re-meshes one quad, not the whole screen. one band above the strips
        _pointer = picture.AddSlot("Pointer");
        _pointerRect = _pointer.AttachComponent<RectTransform>();
        _pointer.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        _pointerTexture = _pointer.AttachComponent<DesktopTextureProvider>();
        _pointerTexture.Layer.Value = IDesktopFrameSource.PointerLayer;
        _pointer.AttachComponent<RawImage>().Texture.Target = _pointerTexture;
        _pointer.ActiveSelf.Value = false;

        _waiting = LocaleTextRegistry.Bind(SettingsUI.FillLabel(viewport, "Waiting", BodyFont, DashTheme.FontBody, DashTheme.TextDim),
            "Desktop.Waiting".AsLocale("Waiting for the desktop..."));

        _status = SettingsUI.Label(root, "Status", BodyFont, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), float2.Zero, float2.Zero).Shrinks();
        _statusRect = SettingsUI.Rect(_status.Slot);
    }

    // the monitor picked above goes out into the focused world's session, one share at a time

    private void BuildFoot(Dashboard dash, Slot root, SettingsFonts fonts)
    {
        _foot = SettingsUI.Child(root, "Foot", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FootHeight));
        _foot.AttachComponent<DrawBatchRoot>();
        var rule = SettingsUI.Child(_foot, "Rule", new float2(0f, 1f), float2.One, new float2(1f, -1f), new float2(-1f, 0f)).AttachComponent<Image>();
        rule.Tint.Value = BigPaint.Rule;
        rule.HitTarget.Value = false;
        _share = SettingsUI.Child(_foot, "Share", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var label = Caption(_share, "ShareLabel", ShareLabel, TextHorizontalAlignment.Left);
        float word = Letters(label);
        SettingsUI.SetOffsets(SettingsUI.Rect(label.Slot), float2.Zero, new float2(word, 0f));
        var quality = SettingsUI.Child(_share, "Quality", float2.Zero, new float2(0f, 1f), new float2(word + ToolGap, 0f), new float2(word + ToolGap + QualityWidth, 0f));
        _qualityStrip = new SettingsSegments(quality, fonts);
        _qualityStrip.Grow(Qualities.Length, index => PickQuality(Qualities[index]));
        _qualityStrip.Layout(Qualities.Length);
        var press = Cells(_share, "ShareButton");
        _shareButton = QuickButton.InRow(dash, press, "Press", "broadcast", ShareStart, QuickButton.Look.Accent, ToggleShare);
        SettingsUI.SetOffsets(SettingsUI.Rect(press), new float2(word + QualityWidth + ToolGap * 2f, 0f), new float2(word + QualityWidth + ToolGap * 2f + 160f, 0f));
        _shareStatus = SettingsUI.Label(_foot, "ShareStatus", BodyFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, float2.Zero);
        _shareStatus.WordWrap.Value = true;
        _shareStatus.HitTarget.Value = false;
        _shareStatusRect = SettingsUI.Rect(_shareStatus.Slot);
    }

    private static float Letters(Text text) => BigAction.Letters(text.Content.Value) + 4f;

    private static float WordWidth(QuickButton button) => 48f + BigAction.Letters(button.Word);

    // gives back where the next one goes
    private static float Put(QuickButton button, float left)
    {
        float width = WordWidth(button);
        SettingsUI.SetOffsets(SettingsUI.Rect(button.Slot.Parent!), new float2(left, 0f), new float2(left + width, 0f));
        return left + width + ToolGap;
    }

    private void Lay()
    {
        var room = RectTransform?.ArrangedRect.Size ?? float2.Zero;
        if (room.x <= 1f || room.y <= 1f || room == _laid || _watch == null || _keys == null || _light == null || _foot == null
            || _displayRect == null || _displayLabel == null || _lightLabel == null || _follow == null || _keyboardButton == null || _shareButton == null)
            return;
        _laid = room;
        float width = room.x - Margin * 2f;

        float at = Letters(_displayLabel);
        SettingsUI.SetOffsets(SettingsUI.Rect(_displayLabel.Slot), float2.Zero, new float2(at, 0f));
        at += ToolGap;
        float displays = System.Math.Max(1, _displays.Count) * DisplayCell + 6f;
        SettingsUI.SetAnchors(_displayRect, float2.Zero, new float2(0f, 1f));
        SettingsUI.SetOffsets(_displayRect, new float2(at, 0f), new float2(at + displays, 0f));
        at += displays + ToolGap;
        if (_chooseButton != null && _chooseShown)
            at = Put(_chooseButton, at);
        at = Put(_keyboardButton, Put(_follow, at));
        float watch = at - ToolGap;
        float keys = 0f;
        foreach (var button in _keyButtons)
            keys = Put(button, keys);
        keys -= ToolGap;

        float x = 0f;
        float y = TopMargin;
        Flow(_watch, watch, width, ref x, ref y);
        Flow(_keys, keys, width, ref x, ref y);
        float word = Letters(_lightLabel);
        float light = word + 10f + SlideWidth + PercentWidth;
        SettingsUI.SetOffsets(SettingsUI.Rect(_lightLabel.Slot), float2.Zero, new float2(word, 0f));
        if (x > 0f && x + light > width)
        {
            x = 0f;
            y += ToolHeight + ToolGap;
        }
        SettingsUI.Place(_light, Margin + (x > 0f ? width - light : 0f), y, light, ToolHeight);
        float top = y + ToolHeight + 12f;

        var share = SettingsUI.Rect(_shareButton.Slot.Parent!);
        float press = share.OffsetMin.Value.x + WordWidth(_shareButton);
        SettingsUI.SetOffsets(share, new float2(share.OffsetMin.Value.x, 0f), new float2(press, 0f));
        bool beside = width - press - FootRight >= StatusLeast;
        float foot = beside ? FootHeight : FootHeight + 26f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_foot), float2.Zero, new float2(0f, foot));
        SettingsUI.SetOffsets(SettingsUI.Rect(_share!), new float2(Margin, 10f), new float2(Margin + press, 10f + ToolHeight));
        SettingsUI.SetOffsets(_shareStatusRect!, beside ? new float2(Margin + press + GroupGap, 4f) : new float2(Margin, 10f + ToolHeight),
            new float2(beside ? -FootRight : -Margin, -5f));
        SettingsUI.SetOffsets(_statusRect!, new float2(Margin, foot), new float2(-Margin, foot + StatusHeight));
        SettingsUI.SetOffsets(_viewportRect!, new float2(Margin, foot + StatusHeight), new float2(-Margin, -top));
        MarkDirty();
    }

    private static void Flow(Slot group, float wide, float width, ref float x, ref float y)
    {
        if (x > 0f && x + wide > width)
        {
            x = 0f;
            y += ToolHeight + ToolGap;
        }
        SettingsUI.Place(group, Margin + x, y, wide, ToolHeight);
        x += wide + GroupGap;
    }
}
