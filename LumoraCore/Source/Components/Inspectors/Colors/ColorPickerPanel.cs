// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ColorPickerPanel : Component, IInspectorActionHandler
{
    public readonly SyncRef<IWorldElement> TargetMember;
    public readonly Sync<string> MemberPath;
    // swatch grid mode, apply on click or delete on click
    public readonly Sync<bool> RemoveMode;

    private readonly SyncRef<Image> _beforeSwatch;
    private readonly SyncRef<Image> _afterSwatch;
    private readonly SyncRef<Text> _beforeHexLabel;
    private readonly SyncRef<Text> _afterHexLabel;
    private readonly SyncRef<Pad2D> _svSquare;
    private readonly SyncRef<Pad2D> _hueStrip;
    private readonly SyncRef<Pad2D> _alphaStrip;
    private readonly SyncRef<ColorGradientMaterial> _svMaterial;
    private readonly SyncRef<ColorGradientMaterial> _alphaMaterial;
    private readonly SyncRef<TextInput> _hexInput;
    private readonly SyncRef<Slider> _sliderR;
    private readonly SyncRef<Slider> _sliderG;
    private readonly SyncRef<Slider> _sliderB;
    private readonly SyncRef<Slider> _sliderA;
    private readonly SyncRef<TextInput> _inputR;
    private readonly SyncRef<TextInput> _inputG;
    private readonly SyncRef<TextInput> _inputB;
    private readonly SyncRef<TextInput> _inputA;
    private readonly SyncRef<Slider> _sliderH;
    private readonly SyncRef<Slider> _sliderS;
    private readonly SyncRef<Slider> _sliderV;
    private readonly SyncRef<TextInput> _inputH;
    private readonly SyncRef<TextInput> _inputS;
    private readonly SyncRef<TextInput> _inputV;
    private readonly SyncRef<Slot> _swatchHost;
    private readonly SyncRef<Text> _modeLabel;
    private readonly SyncRef<Text> _modeHint;
    private readonly SyncRef<Button> _modeButton;
    private readonly SyncRef<CheckerTextureProvider> _checker;
    private readonly SyncRef<Text> _pickLabel;
    private readonly SyncRef<Button> _pickButton;
    private readonly SyncRef<Slider> _sliderGain;
    private readonly SyncRef<TextInput> _inputGain;
    private readonly ColorPickerGain _gain = new();
    private IField? _gainField;
    private string? _gainPath;
    private readonly Sync<color> _gainColor;
    private readonly Sync<float> _gainAmount;
    private readonly Sync<color> _gainRaw;
    private readonly SyncRef<IWorldElement> _gainSource;
    private readonly Sync<string> _gainSourcePath;

    private const float FrameInset = 2f;
    private const float ChipSize = 40f;
    private const float ChipGap = 8f;
    private const int ChipsPerRow = 6;
    private const float SwatchAreaHeight = 150f;
    private const float StripWidth = 40f;
    private const float PickerHeight = 300f;
    private const float PreviewHeight = 64f;
    private const float CaptionHeight = 20f;
    private const float PickButtonWidth = 110f;
    // a hue of 360 is red again and the refresh would throw the slider back to 0 under the hand -xlinka
    private const float MostHue = 359.9f;
    // three more channel rows, each a row plus the panel gap -xlinka
    private const float HsvRowsHeight = 3f * (InspectorUI.RowHeight + 8f);

    private static readonly color FrameColor = new color(0.52f, 0.46f, 0.82f, 0.55f);
    private static readonly color TrackColor = new color(0.16f, 0.15f, 0.24f, 0.96f);
    private static readonly color ButtonFill = new color(0.22f, 0.20f, 0.34f, 1f);
    private static readonly color CheckerLight = new color(0.20f, 0.20f, 0.24f, 1f);
    private static readonly color CheckerDark = new color(0.12f, 0.12f, 0.15f, 1f);

    // hue/sat persist through degenerate RGB since black/grey has no hue, so dragging V to 0 and back doesnt snap hue to red
    private float _hue;
    private float _sat = 1f;
    private float _val = 1f;

    private color _original = color.White;
    private object? _undoBefore;
    private bool _undoCaptured;
    private bool _undoRecorded;
    private bool _cancelled;
    private bool _swatchesDirty;
    // eyedropper arm state. NOT synced, its one users pointer mode and mustnt eat another viewers primary press -xlinka
    private bool _sampling;

    // this client only. arming a second picker steals the presses from the first -xlinka
    public static ColorPickerPanel? ActiveSampler { get; private set; }

    public ColorPickerPanel()
    {
        TargetMember = new SyncRef<IWorldElement>(this);
        MemberPath = new Sync<string>(this, "");
        RemoveMode = new Sync<bool>(this, false);
        _beforeSwatch = new SyncRef<Image>(this);
        _afterSwatch = new SyncRef<Image>(this);
        _beforeHexLabel = new SyncRef<Text>(this);
        _afterHexLabel = new SyncRef<Text>(this);
        _svSquare = new SyncRef<Pad2D>(this);
        _hueStrip = new SyncRef<Pad2D>(this);
        _alphaStrip = new SyncRef<Pad2D>(this);
        _svMaterial = new SyncRef<ColorGradientMaterial>(this);
        _alphaMaterial = new SyncRef<ColorGradientMaterial>(this);
        _hexInput = new SyncRef<TextInput>(this);
        _sliderR = new SyncRef<Slider>(this);
        _sliderG = new SyncRef<Slider>(this);
        _sliderB = new SyncRef<Slider>(this);
        _sliderA = new SyncRef<Slider>(this);
        _inputR = new SyncRef<TextInput>(this);
        _inputG = new SyncRef<TextInput>(this);
        _inputB = new SyncRef<TextInput>(this);
        _inputA = new SyncRef<TextInput>(this);
        _sliderH = new SyncRef<Slider>(this);
        _sliderS = new SyncRef<Slider>(this);
        _sliderV = new SyncRef<Slider>(this);
        _inputH = new SyncRef<TextInput>(this);
        _inputS = new SyncRef<TextInput>(this);
        _inputV = new SyncRef<TextInput>(this);
        _swatchHost = new SyncRef<Slot>(this);
        _modeLabel = new SyncRef<Text>(this);
        _modeHint = new SyncRef<Text>(this);
        _modeButton = new SyncRef<Button>(this);
        _checker = new SyncRef<CheckerTextureProvider>(this);
        _pickLabel = new SyncRef<Text>(this);
        _pickButton = new SyncRef<Button>(this);
        _sliderGain = new SyncRef<Slider>(this);
        _inputGain = new SyncRef<TextInput>(this);
        _gainColor = new Sync<color>(this, color.White);
        _gainAmount = new Sync<float>(this, -1f);
        _gainRaw = new Sync<color>(this, color.White);
        _gainSource = new SyncRef<IWorldElement>(this);
        _gainSourcePath = new Sync<string>(this, "");
        _gainColor.MarkUiState();
        _gainAmount.MarkUiState();
        _gainRaw.MarkUiState();
        _gainSource.MarkUiState();
        _gainSourcePath.MarkUiState();
    }

    private IField? Field => TargetMember.Target as IField;
    private bool HasGain => Accessor?.LeafType == typeof(colorHDR);

    private StructFieldPath? Accessor
    {
        get
        {
            var field = Field;
            return field == null ? null : StructFieldPath.Get(field.ValueType, MemberPath.Value ?? "");
        }
    }

    // control-opened pickers are local and inherit the controls write authority
    // inspector and tool pickers use shared panels with the pressing users authority - xlinka
    public static ColorPickerPanel Spawn(World world, IField field, string path, float3? position = null, Component? openedBy = null,
        User? presser = null)
    {
        var panelSlot = openedBy != null ? world.RootSlot.AddLocalSlot("Color Picker") : world.RootSlot.AddSlot("Color Picker");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        if (position is { } at)
            InspectorSpawnPose.PlaceAt(panelSlot, world, at, panelSlot.GlobalRotation, InspectorUI.PanelScale);
        else
            InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);

        // the field has to go in before the build or the panel opens on no color, blank hex and sliders at zero
        return panelSlot.AttachComponent<ColorPickerPanel>(true, panel =>
        {
            panel.TargetMember.Target = field;
            panel.MemberPath.Value = path ?? "";
            panel._openedBy = openedBy;
            panel._presser = presser;
        });
    }

    private Component? _openedBy;
    private User? _presser;

    private Lumora.Warden.PermissionEngine.ControlUseScope UseOpener()
        => _openedBy is { IsDestroyed: false } control && World?.DataModelPermissions is { } permissions
            ? permissions.EnterControlUse(control, _presser is { IsDestroyed: false } presser ? presser : World.LocalUser)
            : default;

    public override void OnAttach()
    {
        base.OnAttach();

        var theme = Slot.GetOrAttachComponent<UITheme>();

        // one checkerboard for every alpha surface on the panel, both preview halves and every chip
        var checker = Slot.GetOrAttachComponent<CheckerTextureProvider>();
        checker.ColorA.Value = CheckerLight;
        checker.ColorB.Value = CheckerDark;
        checker.CellSize.Value = 6;
        _checker.Target = checker;

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(ColorPickerLocale.Title);
        // every row plus the 52 header and 8 padding top and bottom. it was 60 short, 86 with intensity, so Cancel and
        // Save hung off the bottom of the panel -xlinka
        shell.Size.Value = new float2(440f, (HasGain ? 1256f : 1160f) + HsvRowsHeight);
        theme.ApplyTo(shell);

        _original = ReadPickerColor() ?? color.White;
        if (HasGain && ReadColor() is { } original)
            PublishGain(original);

        shell.RebuildContent(BuildLayout);
        RefreshFromField();
        RebuildSwatches();
        HookBlur();
    }

    // focus is local so every machine hooks its own copy of the boxes
    public override void OnStart()
    {
        base.OnStart();
        HookBlur();
    }

    private bool _blurHooked;

    private void HookBlur()
    {
        if (_blurHooked)
            return;
        foreach (var input in new[] { _hexInput.Target, _inputR.Target, _inputG.Target, _inputB.Target, _inputA.Target, _inputGain.Target,
                     _inputH.Target, _inputS.Target, _inputV.Target })
        {
            if (input == null)
                continue;
            input.FocusLost += OnInputBlurred;
            _blurHooked = true;
        }
    }

    // Escape or a click away with nothing typed puts the color back in the boxes, a kept edit gets submitted right
    // after and writes over it
    private void OnInputBlurred(TextInput input, string text)
    {
        if (!IsDestroyed)
            RefreshFromField();
    }

    public override void OnUpdate(float delta)
    {
        // close the husk when the edited member dies with its component, a local one is this machines to close
        if ((World?.IsAuthority == true || Slot.IsLocalElement) && TargetMember.RawTarget is { IsDestroyed: true })
        {
            using var keep = World?.DataModelPermissions?.EnterUiUpkeep(this);
            Slot.Destroy();
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (!_swatchesDirty)
            return;
        _swatchesDirty = false;
        RebuildSwatches();
    }

    // action strings: save/cancel close the panel, pick arms the eyedropper, swatchadd pins the current colour,
    // swatchmode flips the grid between apply and delete, swatch:N and recent:N act on one chip by index
    public void HandleInspectorAction(string argument)
    {
        if (string.IsNullOrEmpty(argument))
            return;

        if (argument == "pick")
        {
            SetSampling(!_sampling);
            return;
        }
        if (argument == "save")
        {
            RecordUndoNow();
            Slot.Destroy();
            return;
        }
        if (argument == "cancel")
        {
            if (_undoCaptured && Field is { IsDestroyed: false } field)
            {
                using (UseOpener())
                {
                    if (CanWrite(field))
                        FieldEdits.Put(field, _undoBefore);
                }
            }
            _cancelled = true;
            Slot.Destroy();
            return;
        }
        if (argument == "swatchadd")
        {
            var current = ReadPickerColor();
            if (current == null)
                return;
            // pinning counts as using the colour, so it heads the recent trail too
            ColorSwatchStore.AddSaved(current.Value);
            ColorSwatchStore.PushRecent(current.Value);
            MarkSwatchesDirty();
            return;
        }
        if (argument == "swatchmode")
        {
            RemoveMode.Value = !RemoveMode.Value;
            MarkSwatchesDirty();
            return;
        }

        // chip rows rebuild whenever the lists change, so an index is read against the list the chip was drawn from,
        // a stale one falls off the end and does nothing
        if (TryParseIndex(argument, "swatch:", out int savedIndex))
        {
            if (RemoveMode.Value)
            {
                ColorSwatchStore.RemoveSaved(savedIndex);
                MarkSwatchesDirty();
                return;
            }
            var saved = ColorSwatchStore.Saved;
            if (savedIndex < saved.Count)
                ApplySwatch(saved[savedIndex]);
            return;
        }
        if (TryParseIndex(argument, "recent:", out int recentIndex))
        {
            var recent = ColorSwatchStore.Recent;
            if (recentIndex < recent.Count)
                ApplySwatch(recent[recentIndex]);
        }
    }

    private static bool TryParseIndex(string argument, string prefix, out int index)
    {
        index = -1;
        if (!argument.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        return int.TryParse(argument.AsSpan(prefix.Length), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out index) && index >= 0;
    }

    // rebuilding the grid destroys the button being pressed so it waits for the change pass instead of ripping the
    // chip out from under the press -xlinka
    private void MarkSwatchesDirty()
    {
        _swatchesDirty = true;
        MarkChangeDirty();
    }

    private void ApplySwatch(color value)
    {
        RgbToHsv(value, ref _hue, ref _sat, out _val);
        if (!WriteColor(value))
            return;
        ColorSwatchStore.PushRecent(value);
        MarkSwatchesDirty();
    }

    // EYEDROPPER

    public bool IsSampling => _sampling;

    // arming steals the mode off whatever panel had it, one pointer one eyedropper
    // state is a plain field and a static, never a sync member. the hand tool eating the press is the LOCAL users so
    // the arm is local too -xlinka
    public void SetSampling(bool sampling)
    {
        if (sampling && (IsDestroyed || Slot == null || Slot.IsDestroyed))
            return;
        if (_sampling == sampling)
            return;

        if (sampling)
        {
            var previous = ActiveSampler;
            if (previous != null && !ReferenceEquals(previous, this))
                previous.SetSampling(false);
            ActiveSampler = this;
        }
        else if (ReferenceEquals(ActiveSampler, this))
        {
            ActiveSampler = null;
        }

        _sampling = sampling;
        RefreshPickButton();
    }

    public void DisarmSampling() => SetSampling(false);

    // the sampled colour goes through the same live-write path as every slider drag so it lands in the SAME undo
    // session
    // one Save one record, whatever mix of drags, hex commits, swatches and picks got there -xlinka
    public void ApplySampledColor(colorHDR sampled)
    {
        if (IsDestroyed)
            return;

        if (HasGain)
        {
            ColorPickerGain.Split(new color(sampled.r, sampled.g, sampled.b, sampled.a), true, out var basis, out var gain);
            WriteColor(basis, gain);
        }
        else
            ApplySwatch(ToPickerColor(sampled));
        SetSampling(false);
    }

    private static color ToPickerColor(colorHDR sampled)
    {
        return new color(
            System.Math.Clamp(sampled.r, 0f, 1f),
            System.Math.Clamp(sampled.g, 0f, 1f),
            System.Math.Clamp(sampled.b, 0f, 1f),
            System.Math.Clamp(sampled.a, 0f, 1f));
    }

    private void RefreshPickButton()
    {
        var label = _pickLabel.Target;
        if (label != null && !label.IsDestroyed)
            LocaleTextRegistry.Bind(label, _sampling ? ColorPickerLocale.PickArmed : ColorPickerLocale.Pick);

        var button = _pickButton.Target;
        if (button != null && !button.IsDestroyed)
        {
            InspectorUI.ApplyStateTint(button.Slot.GetComponent<Image>()?.Tint,
                _sampling ? InspectorUI.AccentColor : ButtonFill);
        }
    }

    // LAYOUT

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);

        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = 8f;
        vLayout.PaddingLeft.Value = 10f;
        vLayout.PaddingRight.Value = 10f;
        vLayout.PaddingTop.Value = 10f;
        vLayout.PaddingBottom.Value = 10f;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        BuildPreviewSection(page);
        BuildPickerSection(page);
        BuildChannelsSection(page);
        if (HasGain)
            BuildGainSection(page);
        BuildSwatchSection(page);
        BuildFooter(page);
    }

    private void BuildPreviewSection(Slot page)
    {
        // eyedropper toggle rides the section header instead of costing another row, the label eats the flexible
        // width so the button lands hard right
        var header = InspectorUI.SectionHeader(page, ColorPickerLocale.SectionPreview, Slot);
        var headerUi = new UIBuilder(header);
        InspectorUI.ApplyTheme(headerUi, Slot);
        var pickButton = InspectorUI.RelayButton(headerUi, this, "pick", string.Empty, PickButtonWidth);
        _pickButton.Target = pickButton;
        _pickLabel.Target = pickButton.Slot.GetComponentInChildren<Text>();
        RefreshPickButton();

        Row(page, "Preview", PreviewHeight, out var previewUi);
        var frame = Framed(previewUi, "PreviewFrame", 0f);
        var halves = frame.AttachComponent<HorizontalLayout>();
        halves.Spacing.Value = FrameInset;
        halves.StretchWidth.Value = true;
        halves.StretchHeight.Value = true;

        var halvesUi = new UIBuilder(frame);
        InspectorUI.ApplyTheme(halvesUi, Slot);
        _beforeSwatch.Target = BuildPreviewHalf(halvesUi, "Before", _original);
        _afterSwatch.Target = BuildPreviewHalf(halvesUi, "After", _original);

        Row(page, "PreviewHex", CaptionHeight, out var hexUi);
        _beforeHexLabel.Target = BuildCenteredLabel(hexUi, ColorSwatchStore.FormatHexShort(_original));
        _afterHexLabel.Target = BuildCenteredLabel(hexUi, ColorSwatchStore.FormatHexShort(_original));
    }

    private Image BuildPreviewHalf(UIBuilder ui, string name, color value)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var half = ui.Next(name);
        var checker = half.AttachComponent<RawImage>();
        checker.Texture.Target = _checker.Target;
        checker.Tint.Value = color.White;
        ui.PopStyle();

        var tint = half.AddSlot("Tint");
        InspectorUI.FillParent(tint.AttachComponent<RectTransform>());
        var image = tint.AttachComponent<Image>();
        image.Tint.Value = value;
        return image;
    }

    private void BuildPickerSection(Slot page)
    {
        InspectorUI.SectionHeader(page, ColorPickerLocale.SectionPicker, Slot);

        Row(page, "Picker", PickerHeight, out var pickerUi);

        var square = BuildPad(Framed(pickerUi, "SquareFrame", 0f), new float2(_sat, _val), OnSquareChanged);
        _svMaterial.Target = AttachGradient(square, ColorGradientMode.SaturationValue);
        _svSquare.Target = square;

        var hue = BuildPad(Framed(pickerUi, "HueFrame", StripWidth), new float2(0.5f, _hue / 360f), OnHueStripChanged);
        AttachGradient(hue, ColorGradientMode.HueStrip).Vertical.Value = true;
        _hueStrip.Target = hue;

        var alpha = BuildPad(Framed(pickerUi, "AlphaFrame", StripWidth), new float2(0.5f, 1f), OnAlphaStripChanged);
        var alphaMaterial = AttachGradient(alpha, ColorGradientMode.AlphaRamp);
        alphaMaterial.Vertical.Value = true;
        alphaMaterial.CheckerPx.Value = 8f;
        _alphaMaterial.Target = alphaMaterial;
        _alphaStrip.Target = alpha;
    }

    private void BuildChannelsSection(Slot page)
    {
        InspectorUI.SectionHeader(page, ColorPickerLocale.SectionChannels, Slot);

        _sliderR.Target = BuildChannelRow(page, "R", InspectorUI.AxisXColor, OnRedChanged, OnRedSubmitted, out var inputR);
        _inputR.Target = inputR;
        _sliderG.Target = BuildChannelRow(page, "G", InspectorUI.AxisYColor, OnGreenChanged, OnGreenSubmitted, out var inputG);
        _inputG.Target = inputG;
        _sliderB.Target = BuildChannelRow(page, "B", InspectorUI.AxisZColor, OnBlueChanged, OnBlueSubmitted, out var inputB);
        _inputB.Target = inputB;
        // hue in degrees, saturation and value in percent. the sliders run the same numbers as the square and strip -xlinka
        _sliderH.Target = BuildChannelRow(page, "H", InspectorUI.MutedColor, OnHueChanged, OnHueSubmitted, out var inputH, MostHue);
        _inputH.Target = inputH;
        _sliderS.Target = BuildChannelRow(page, "S", InspectorUI.MutedColor, OnSaturationChanged, OnSaturationSubmitted, out var inputS);
        _inputS.Target = inputS;
        _sliderV.Target = BuildChannelRow(page, "V", InspectorUI.MutedColor, OnValueChanged, OnValueSubmitted, out var inputV);
        _inputV.Target = inputV;
        _sliderA.Target = BuildChannelRow(page, "A", InspectorUI.MutedColor, OnAlphaChanged, OnAlphaSubmitted, out var inputA);
        _inputA.Target = inputA;

        Row(page, "Hex", InspectorUI.RowHeight, out var hexUi);
        BuildLabelChip(hexUi, "#", InspectorUI.MutedColor);
        hexUi.PushStyle();
        hexUi.FlexibleWidth(1f);
        var hexInput = InspectorUI.CreateTextInput(hexUi, "HexInput");
        hexInput.SetSubmitAction(OnHexSubmitted);
        hexInput.SubmitOnBlur.Value = true;
        _hexInput.Target = hexInput;
        hexUi.PopStyle();
    }

    private void BuildGainSection(Slot page)
    {
        InspectorUI.SectionHeader(page, ColorPickerLocale.SectionGain, Slot);
        _sliderGain.Target = BuildChannelRow(page, "×", InspectorUI.MutedColor,
            OnGainChanged, OnGainSubmitted, out var input, 16f);
        _inputGain.Target = input;
        input.Tip.Value = ColorPickerLocale.GainHint.Resolve() + "\n" + FieldMath.Tip;
    }

    private void BuildSwatchSection(Slot page)
    {
        InspectorUI.SectionHeader(page, ColorPickerLocale.SectionSwatches, Slot);

        Row(page, "SwatchMode", InspectorUI.RowHeight, out var modeUi);
        modeUi.PushStyle();
        modeUi.FlexibleWidth(1f);
        var hint = modeUi.Text("", InspectorUI.FontSize - 2f, InspectorUI.MutedColor);
        InspectorUI.FillParent(hint.RectTransform!);
        hint.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        hint.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _modeHint.Target = hint;
        modeUi.PopStyle();

        var modeButton = InspectorUI.RelayButton(modeUi, this, "swatchmode", string.Empty, 96f);
        _modeButton.Target = modeButton;
        _modeLabel.Target = modeButton.Slot.GetComponentInChildren<Text>();

        // the grid scrolls by itself so a big palette never pushes Save off the bottom
        var host = page.AddSlot("Swatches");
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.MinHeight.Value = SwatchAreaHeight;
        hostLE.PreferredHeight.Value = SwatchAreaHeight;
        hostLE.FlexibleHeight.Value = 0f;

        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 6f;
        contentLayout.PaddingLeft.Value = 6f;
        contentLayout.PaddingRight.Value = 6f;
        contentLayout.PaddingTop.Value = 6f;
        contentLayout.PaddingBottom.Value = 6f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _swatchHost.Target = content.Slot;
    }

    private void BuildFooter(Slot page)
    {
        Row(page, "Actions", 38f, out var actionsUi);

        actionsUi.PushStyle();
        actionsUi.BackgroundColor(ButtonFill);
        actionsUi.TextColor(InspectorUI.MutedColor);
        InspectorUI.RelayButton(actionsUi, this, "cancel", ColorPickerLocale.Cancel, 0f);
        actionsUi.PopStyle();

        actionsUi.PushStyle();
        actionsUi.BackgroundColor(InspectorUI.AccentColor);
        actionsUi.TextColor(color.White);
        InspectorUI.RelayButton(actionsUi, this, "save", ColorPickerLocale.Save, 0f);
        actionsUi.PopStyle();
    }

    // SWATCH GRID

    private void RebuildSwatches()
    {
        bool remove = RemoveMode.Value;

        var label = _modeLabel.Target;
        if (label != null && !label.IsDestroyed)
            LocaleTextRegistry.Bind(label, remove ? ColorPickerLocale.Done : ColorPickerLocale.Remove);

        var hint = _modeHint.Target;
        if (hint != null && !hint.IsDestroyed)
            LocaleTextRegistry.Bind(hint, remove ? ColorPickerLocale.RemoveHint : ColorPickerLocale.ApplyHint);

        var modeButton = _modeButton.Target;
        if (modeButton != null && !modeButton.IsDestroyed)
        {
            InspectorUI.ApplyStateTint(modeButton.Slot.GetComponent<Image>()?.Tint,
                remove ? InspectorUI.DangerColor : ButtonFill);
        }

        var host = _swatchHost.Target;
        if (host == null || host.IsDestroyed)
            return;
        host.DestroyChildren();

        BuildCaption(host, ColorPickerLocale.Saved);
        BuildChipGrid(host, ColorSwatchStore.Saved, "swatch", remove, addChip: true);
        BuildCaption(host, ColorPickerLocale.Recent);
        BuildChipGrid(host, ColorSwatchStore.Recent, "recent", false, addChip: false);

        // row count changed under the sizer's latch, without this the scroll keeps the old pin
        host.GetComponent<ScrollContentSizer>()?.Invalidate();
    }

    private void BuildChipGrid(Slot host, IReadOnlyList<color> colors, string prefix, bool removeMode, bool addChip)
    {
        int total = colors.Count + (addChip ? 1 : 0);
        if (total == 0)
            return;

        int rows = (total + ChipsPerRow - 1) / ChipsPerRow;
        for (int row = 0; row < rows; row++)
        {
            var rowSlot = host.AddSlot("ChipRow");
            rowSlot.AttachComponent<RectTransform>();
            var le = rowSlot.AttachComponent<LayoutElement>();
            le.MinHeight.Value = ChipSize;
            le.PreferredHeight.Value = ChipSize;
            le.FlexibleHeight.Value = 0f;
            var layout = rowSlot.AttachComponent<HorizontalLayout>();
            layout.Spacing.Value = ChipGap;
            layout.StretchWidth.Value = false;
            layout.StretchHeight.Value = true;
            layout.MainAlignment.Value = MainAxisAlignment.Start;
            rowSlot.AttachComponent<DrawBatchRoot>();

            var ui = new UIBuilder(rowSlot);
            InspectorUI.ApplyTheme(ui, Slot);
            for (int column = 0; column < ChipsPerRow; column++)
            {
                int index = row * ChipsPerRow + column;
                if (index >= total)
                    break;
                if (addChip && index == colors.Count)
                    BuildAddChip(ui);
                else
                    BuildColorChip(ui, colors[index], prefix + ":" + index.ToString(CultureInfo.InvariantCulture), removeMode);
            }
        }
    }

    private void BuildColorChip(UIBuilder ui, color value, string argument, bool removeMode)
    {
        var chip = BeginChip(ui, removeMode ? InspectorUI.DangerColor : FrameColor, argument);

        var inner = InsetChild(chip, "Inner");
        var checker = inner.AttachComponent<RawImage>();
        checker.Texture.Target = _checker.Target;
        checker.Tint.Value = color.White;

        var tint = inner.AddSlot("Tint");
        InspectorUI.FillParent(tint.AttachComponent<RectTransform>());
        tint.AttachComponent<Image>().Tint.Value = value;

        if (!removeMode)
            return;

        var markUi = new UIBuilder(inner);
        InspectorUI.ApplyTheme(markUi, Slot);
        var mark = markUi.Text("X", InspectorUI.FontSize + 2f, color.White);
        InspectorUI.FillParent(mark.RectTransform!);
        mark.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        mark.VerticalAlignment.Value = TextVerticalAlignment.Middle;
    }

    private void BuildAddChip(UIBuilder ui)
    {
        var chip = BeginChip(ui, ButtonFill, "swatchadd");
        var inner = InsetChild(chip, "Inner");
        var fill = inner.AttachComponent<Image>();
        fill.Tint.Value = InspectorUI.RowColor;

        var markUi = new UIBuilder(inner);
        InspectorUI.ApplyTheme(markUi, Slot);
        var mark = markUi.Text("+", InspectorUI.FontSize + 4f, InspectorUI.TextColor);
        InspectorUI.FillParent(mark.RectTransform!);
        mark.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        mark.VerticalAlignment.Value = TextVerticalAlignment.Middle;
    }

    // the chip's own graphic is its border, so the hover tint goes on the frame and the colour inside stays exactly
    // what it claims -xlinka
    private Slot BeginChip(UIBuilder ui, color border, string argument)
    {
        ui.PushStyle();
        ui.MinWidth(ChipSize);
        ui.PreferredWidth(ChipSize);
        ui.FlexibleWidth(0f);
        ui.MinHeight(ChipSize);
        ui.PreferredHeight(ChipSize);
        ui.FlexibleHeight(0f);
        var chip = ui.Next("Chip");
        ui.PopStyle();

        var frame = chip.AttachComponent<Image>();
        frame.Tint.Value = border;
        var button = chip.AttachComponent<Button>();
        var relay = chip.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = argument;
        relay.Handler.Target = this;
        button.SetAction(relay.OnPressed);
        return chip;
    }

    private void BuildCaption(Slot host, in LocaleText label)
    {
        var row = host.AddSlot("Caption");
        row.AttachComponent<RectTransform>();
        var le = row.AttachComponent<LayoutElement>();
        le.MinHeight.Value = CaptionHeight;
        le.PreferredHeight.Value = CaptionHeight;
        le.FlexibleHeight.Value = 0f;

        var ui = new UIBuilder(row);
        InspectorUI.ApplyTheme(ui, Slot);
        var text = ui.Text(in label, InspectorUI.FontSize - 2f, InspectorUI.CyanColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
    }

    // SHARED WIDGET BUILDERS

    // house row with the panel gutter instead of the tighter member-row spacing
    private Slot Row(Slot parent, string name, float height, out UIBuilder rowUi)
    {
        var row = InspectorUI.FixedRow(parent, name, height, out rowUi, Slot);
        var layout = row.GetComponent<HorizontalLayout>();
        if (layout != null)
            layout.Spacing.Value = ChipGap;
        return row;
    }

    // framed surface, outer slot is the rule, the returned child is the inset area to fill. bare gradient strips on
    // the pane background look unfinished as shit -xlinka
    private static Slot Framed(UIBuilder ui, string name, float width)
    {
        ui.PushStyle();
        if (width > 0f)
        {
            ui.MinWidth(width);
            ui.PreferredWidth(width);
            ui.FlexibleWidth(0f);
        }
        else
        {
            ui.FlexibleWidth(1f);
        }
        var frame = ui.Next(name);
        ui.PopStyle();

        var border = frame.AttachComponent<Image>();
        border.Tint.Value = FrameColor;
        return InsetChild(frame, "Inner");
    }

    private static Slot InsetChild(Slot parent, string name)
    {
        var inner = parent.AddSlot(name);
        var rect = inner.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(FrameInset, FrameInset);
        rect.OffsetMax.Value = new float2(-FrameInset, -FrameInset);
        return inner;
    }

    private Pad2D BuildPad(Slot host, float2 initial, Action<Pad2D, float2> action)
    {
        var ui = new UIBuilder(host);
        InspectorUI.ApplyTheme(ui, Slot);
        var pad = ui.Pad2D(initial, action);
        InspectorUI.FillParent(pad.Slot.GetComponent<RectTransform>()!);
        StyleHandleRing(pad);
        return pad;
    }

    // flat builder dot vanishes on a full saturation/value square, light ring plus dark outline reads on all colors -xlinka
    private static void StyleHandleRing(Pad2D pad)
    {
        var handle = pad.Slot.FindChild("Handle", recursive: false);
        if (handle == null)
            return;

        var rect = handle.GetComponent<RectTransform>();
        if (rect != null)
        {
            rect.OffsetMin.Value = new float2(-10f, -10f);
            rect.OffsetMax.Value = new float2(10f, 10f);
        }

        var dot = handle.GetComponent<Image>();
        if (dot != null)
        {
            // drop the interaction driver first or it keeps writing the dead dots tint. snapshot before destroying
            // cos GetComponents walks the live list
            var stale = new List<StateTint>();
            foreach (var driver in pad.Slot.GetComponents<StateTint>())
            {
                if (ReferenceEquals(driver.Target.Target, dot.Tint))
                    stale.Add(driver);
            }
            foreach (var driver in stale)
                driver.Destroy();
            dot.Destroy();
        }

        var ring = handle.AttachComponent<ArcSegment>();
        ring.AngleStart.Value = 0f;
        ring.ArcLength.Value = 360f;
        ring.InnerRadius.Value = 6f;
        ring.OuterRadius.Value = 9.5f;
        ring.Tint.Value = new color(0.97f, 0.97f, 1f, 1f);
        ring.OutlineColor.Value = new color(0.04f, 0.04f, 0.06f, 1f);
        ring.OutlineThickness.Value = 2f;
    }

    private static ColorGradientMaterial AttachGradient(Pad2D pad, ColorGradientMode mode)
    {
        var material = pad.Slot.AttachComponent<ColorGradientMaterial>();
        material.Mode.Value = mode;
        var background = pad.Slot.GetComponent<Image>();
        if (background != null)
        {
            // white tint so the material's own colour shows
            background.Tint.Value = color.White;
            background.Material.Target = material;
        }
        return material;
    }

    private Slider BuildChannelRow(Slot page, string label, color tint,
        Action<Slider, float> changed, Action<TextInput, string> submitted, out TextInput input, float maximum = 1f)
    {
        Row(page, label, InspectorUI.RowHeight, out var ui);
        BuildLabelChip(ui, label, tint);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var slider = ui.Slider(0f, 0f, maximum, changed, TrackColor);
        // the slider builder stamps a fixed 96x24 element over the pushed style, ffs, leaving these rows as stubby
        // bars in dead space
        var sliderLE = slider.Slot.GetComponent<LayoutElement>();
        if (sliderLE != null)
        {
            sliderLE.MinWidth.Value = 80f;
            sliderLE.PreferredWidth.Value = 80f;
            sliderLE.FlexibleWidth.Value = 1f;
            sliderLE.MinHeight.Value = 0f;
            sliderLE.PreferredHeight.Value = InspectorUI.RowHeight;
            sliderLE.FlexibleHeight.Value = 1f;
        }
        ui.PopStyle();

        ui.PushStyle();
        ui.MinWidth(56f);
        ui.PreferredWidth(56f);
        ui.FlexibleWidth(0f);
        input = InspectorUI.CreateTextInput(ui, label + "Byte", TextHorizontalAlignment.Center);
        input.SetSubmitAction(submitted);
        input.SubmitOnBlur.Value = true;
        input.Tip.Value = FieldMath.Tip;
        ui.PopStyle();
        return slider;
    }

    private static void BuildLabelChip(UIBuilder ui, string label, color tint)
    {
        ui.PushStyle();
        ui.MinWidth(26f);
        ui.PreferredWidth(26f);
        ui.FlexibleWidth(0f);
        var chip = ui.Next("Chip");
        var backing = chip.AttachComponent<Image>();
        backing.Tint.Value = new color(tint.r, tint.g, tint.b, 0.28f);
        ui.DescendInto(chip);
        var text = ui.Text(label, InspectorUI.FontSize, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.Ascend();
        ui.PopStyle();
    }

    private static Text BuildCenteredLabel(UIBuilder ui, string content)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(content, InspectorUI.FontSize - 2f, InspectorUI.MutedColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        return text;
    }

    // INPUT HANDLERS: user gestures only, programmatic Value writes never re-invoke actions

    [SyncMethod]
    public void OnSquareChanged(Pad2D pad, float2 value)
    {
        ReadPickerColor();
        _sat = value.x;
        _val = value.y;
        WriteHsv();
    }

    [SyncMethod]
    public void OnHueStripChanged(Pad2D pad, float2 value)
    {
        ReadPickerColor();
        _hue = value.y * 360f;
        WriteHsv();
    }

    [SyncMethod]
    public void OnAlphaStripChanged(Pad2D pad, float2 value) => WriteChannel(3, value.y);

    [SyncMethod]
    public void OnRedChanged(Slider slider, float value) => WriteChannel(0, value);
    [SyncMethod]
    public void OnGreenChanged(Slider slider, float value) => WriteChannel(1, value);
    [SyncMethod]
    public void OnBlueChanged(Slider slider, float value) => WriteChannel(2, value);
    [SyncMethod]
    public void OnAlphaChanged(Slider slider, float value) => WriteChannel(3, value);

    [SyncMethod]
    public void OnHueChanged(Slider slider, float value) => WriteHsvChannel(0, value);
    [SyncMethod]
    public void OnSaturationChanged(Slider slider, float value) => WriteHsvChannel(1, value);
    [SyncMethod]
    public void OnValueChanged(Slider slider, float value) => WriteHsvChannel(2, value);

    [SyncMethod]
    public void OnHueSubmitted(TextInput input, string text) => SubmitHsv(input, 0, text);
    [SyncMethod]
    public void OnSaturationSubmitted(TextInput input, string text) => SubmitHsv(input, 1, text);
    [SyncMethod]
    public void OnValueSubmitted(TextInput input, string text) => SubmitHsv(input, 2, text);

    [SyncMethod]
    public void OnGainChanged(Slider slider, float value)
    {
        if (HasGain && ReadPickerColor() is { } current)
            WriteColor(current, value);
    }

    [SyncMethod]
    public void OnGainSubmitted(TextInput input, string text)
    {
        if (IsDestroyed || !HasGain || ReadPickerColor() is not { } current)
            return;
        var result = FieldMath.Evaluate(text, _gain.Gain);
        float gain = (float)result.Value;
        if (!result.Ok || !_gain.TryCompose(current, gain, out _))
        {
            RefreshFromField();
            if (result.Error != FieldMathError.Empty && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text ?? "", result.Ok ? ColorPickerLocale.GainInvalid.Resolve() : result.Hint, RefreshFromField);
            return;
        }
        WriteColor(current, gain);
    }

    [SyncMethod]
    public void OnRedSubmitted(TextInput input, string text) => SubmitByte(input, 0, text);
    [SyncMethod]
    public void OnGreenSubmitted(TextInput input, string text) => SubmitByte(input, 1, text);
    [SyncMethod]
    public void OnBlueSubmitted(TextInput input, string text) => SubmitByte(input, 2, text);
    [SyncMethod]
    public void OnAlphaSubmitted(TextInput input, string text) => SubmitByte(input, 3, text);

    // #RRGGBB or #RRGGBBAA, applied when editing finishes
    [SyncMethod]
    public void OnHexSubmitted(TextInput input, string text)
    {
        if (IsDestroyed || !ColorSwatchStore.TryParseHex(text, out var parsed))
        {
            // snap the box back to the real value, don't leave junk in it
            var current = ReadPickerColor();
            if (current != null)
                SyncControls(current.Value);
            return;
        }
        RgbToHsv(parsed, ref _hue, ref _sat, out _val);
        WriteColor(parsed);
    }

    private void SubmitByte(TextInput? input, int channel, string text)
    {
        if (IsDestroyed)
            return;
        var current = ReadPickerColor();
        if (current == null)
            return;
        var c = current.Value;
        float now = channel switch { 0 => c.r, 1 => c.g, 2 => c.b, _ => c.a };
        var result = FieldMath.Evaluate(text, ColorSwatchStore.ToByte(now));
        if (!result.Ok)
        {
            SyncControls(c);
            if (result.Error != FieldMathError.Empty && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text ?? "", result.Hint, RefreshFromField);
            return;
        }
        float raw = (float)System.Math.Clamp(result.Value, 0d, 255d);
        WriteChannel(channel, raw / 255f);
    }

    private void WriteChannel(int channel, float value)
    {
        var current = ReadPickerColor();
        if (current == null)
            return;
        var c = current.Value;
        switch (channel)
        {
            case 0: c.r = value; break;
            case 1: c.g = value; break;
            case 2: c.b = value; break;
            case 3: c.a = value; break;
        }
        if (channel != 3)
            RgbToHsv(c, ref _hue, ref _sat, out _val); // keep HSV state tracking manual RGB edits
        WriteColor(c);
    }

    // the boxes show hue in degrees and the other two in percent, typed numbers come in the same way -xlinka
    private void SubmitHsv(TextInput? input, int channel, string text)
    {
        if (IsDestroyed || ReadPickerColor() == null)
            return;
        float shown = channel == 0 ? _hue : (channel == 1 ? _sat : _val) * 100f;
        var result = FieldMath.Evaluate(text, MathF.Round(shown));
        if (!result.Ok)
        {
            RefreshFromField();
            if (result.Error != FieldMathError.Empty && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text ?? "", result.Hint, RefreshFromField);
            return;
        }
        float typed = (float)result.Value;
        WriteHsvChannel(channel, channel == 0 ? typed : typed / 100f);
    }

    private void WriteHsvChannel(int channel, float value)
    {
        if (!float.IsFinite(value) || ReadPickerColor() == null)
            return;
        switch (channel)
        {
            case 0: _hue = System.Math.Clamp(value, 0f, MostHue); break;
            case 1: _sat = System.Math.Clamp(value, 0f, 1f); break;
            default: _val = System.Math.Clamp(value, 0f, 1f); break;
        }
        WriteHsv();
    }

    private void WriteHsv()
    {
        var current = ReadPickerColor();
        if (current == null)
            return;
        var rgb = HsvToRgb(_hue, _sat, _val);
        rgb.a = current.Value.a;
        WriteColor(rgb);
    }

    // the picker edits a base colour, HDR intensity lives in the existing RGB channels - xlinka

    private color? ReadColor()
    {
        var field = Field;
        var accessor = Accessor;
        if (field == null || field.IsDestroyed || accessor == null)
            return null;
        try
        {
            return accessor.GetValue(field.BoxedValue) switch
            {
                color c => c,
                colorHDR hdr => new color(hdr.r, hdr.g, hdr.b, hdr.a),
                float4 v => new color(v.x, v.y, v.z, v.w),
                _ => null,
            };
        }
        catch { return null; }
    }

    private color? ReadPickerColor()
    {
        var current = ReadColor();
        if (current == null)
            return null;
        string path = MemberPath.Value ?? "";
        bool targetChanged = !ReferenceEquals(Field, _gainField) || !string.Equals(path, _gainPath, StringComparison.Ordinal);
        if (targetChanged)
        {
            _gain.Reset();
            _gainField = Field;
            _gainPath = path;
        }
        bool changed = _gain.Read(current.Value, HasGain);
        if (HasGain && ReferenceEquals(Field, _gainSource.Target)
            && string.Equals(path, _gainSourcePath.Value, StringComparison.Ordinal)
            && _gainRaw.Value.Equals(current.Value)
            && (_gain.Gain != _gainAmount.Value || !_gain.Color.Equals(_gainColor.Value))
            && _gain.TryAdopt(current.Value, _gainColor.Value, _gainAmount.Value))
            changed = true;
        if (changed)
            RgbToHsv(_gain.Color, ref _hue, ref _sat, out _val);
        return _gain.Color;
    }

    private void PublishGain(color raw)
    {
        _gainColor.Value = _gain.Color;
        _gainAmount.Value = _gain.Gain;
        _gainRaw.Value = raw;
        _gainSource.Target = Field;
        _gainSourcePath.Value = MemberPath.Value ?? "";
    }

    private bool CanWrite(IField field)
    {
        if (field.IsDestroyed || ImmutableComponent.IsProtected(field)
            || field is SyncElement { IsHeldAgainstEdits: true } or SyncElement { IsConfigLocked: true })
            return false;
        var actor = InspectorAccessView.Actor(World);
        if (_openedBy == null && (InspectorAccessView.Refuses(field, actor)
            || UserPartProtectionRule.PartOf(field) is { } part && UserPartProtectionRule.Refusal(part, actor) != null))
            return false;
        return field is not SyncElement element || element.IsWriteAllowedQuietly();
    }

    private bool WriteColor(color c, float? requestedGain = null)
    {
        var field = Field;
        var accessor = Accessor;
        if (field == null || field.IsDestroyed || accessor == null)
            return false;

        ReadPickerColor();
        float gain = requestedGain ?? _gain.Gain;
        if (!_gain.TryCompose(c, gain, out var value))
        {
            RefreshFromField();
            return false;
        }

        // boxed in two statements on purpose. the fucking ternary picks colorHDR as the common type cos color
        // converts to it implicitly
        // so every write boxes a colorHDR and a plain color member throws InvalidCastException on the first drag -xlinka
        object leaf = value;
        if (accessor.LeafType == typeof(colorHDR))
            leaf = new colorHDR(value.r, value.g, value.b, value.a);
        else if (accessor.LeafType == typeof(float4))
            leaf = new float4(value.r, value.g, value.b, value.a);

        using (UseOpener())
        {
            // gate before FieldEdits: an editable drive can consume the write before the field setter sees it - xlinka
            if (!CanWrite(field))
            {
                RefreshFromField();
                return false;
            }
            object? before = field.BoxedValue;
            object? after = accessor.SetValue(field.BoxedValue, leaf);
            if (!Equals(before, after))
            {
                if (!_undoCaptured)
                {
                    _undoCaptured = true;
                    _undoBefore = before;
                }
                FieldEdits.Put(field, after);
            }
        }
        bool accepted = ReadColor() is { } actual && actual.Equals(value);
        if (accepted)
        {
            _gain.Accept(value, c, gain);
            if (HasGain)
                PublishGain(value);
        }
        RefreshFromField();
        return accepted;
    }

    private void RefreshFromField()
    {
        var current = ReadPickerColor();
        if (current == null)
            return;
        RgbToHsv(current.Value, ref _hue, ref _sat, out _val);
        SyncControls(current.Value);
    }

    // pushes the color into every control + the preview, programmatic so no action re-fire
    private void SyncControls(color c)
    {
        SetSlider(_sliderGain.Target, System.Math.Clamp(_gain.Gain, 0f, 16f));
        if (_inputGain.Target is { IsDestroyed: false, IsFocused: false } inputGain)
        {
            FieldHint.Clear(inputGain);
            inputGain.Text.Value = _gain.Gain.ToString("R", CultureInfo.InvariantCulture);
        }
        SetSlider(_sliderR.Target, c.r);
        SetSlider(_sliderG.Target, c.g);
        SetSlider(_sliderB.Target, c.b);
        SetSlider(_sliderA.Target, c.a);

        SetByteField(_inputR.Target, c.r);
        SetByteField(_inputG.Target, c.g);
        SetByteField(_inputB.Target, c.b);
        SetByteField(_inputA.Target, c.a);

        SetSlider(_sliderH.Target, MathF.Min(_hue, MostHue));
        SetSlider(_sliderS.Target, _sat);
        SetSlider(_sliderV.Target, _val);
        SetWholeField(_inputH.Target, _hue);
        SetWholeField(_inputS.Target, _sat * 100f);
        SetWholeField(_inputV.Target, _val * 100f);

        var square = _svSquare.Target;
        if (square != null && !square.IsDestroyed)
        {
            square.Value.Value = new float2(_sat, _val);
            square.UpdateHandleDrives();
        }
        var hue = _hueStrip.Target;
        if (hue != null && !hue.IsDestroyed)
        {
            hue.Value.Value = new float2(0.5f, _hue / 360f);
            hue.UpdateHandleDrives();
        }
        var alpha = _alphaStrip.Target;
        if (alpha != null && !alpha.IsDestroyed)
        {
            alpha.Value.Value = new float2(0.5f, c.a);
            alpha.UpdateHandleDrives();
        }

        // the SV square renders the current hue, the alpha ramp fades the current colour
        var svMaterial = _svMaterial.Target;
        if (svMaterial != null && !svMaterial.IsDestroyed)
            svMaterial.Hue.Value = _hue;
        var alphaMaterial = _alphaMaterial.Target;
        if (alphaMaterial != null && !alphaMaterial.IsDestroyed)
            alphaMaterial.ColorA.Value = new colorHDR(c.r, c.g, c.b, 1f);

        var after = _afterSwatch.Target;
        if (after != null && !after.IsDestroyed)
            after.Tint.Value = c;
        var afterLabel = _afterHexLabel.Target;
        if (afterLabel != null && !afterLabel.IsDestroyed)
            afterLabel.Content.Value = ColorSwatchStore.FormatHexShort(c);

        var hex = _hexInput.Target;
        if (hex != null && !hex.IsDestroyed && !hex.IsFocused)
            hex.Text.Value = ColorSwatchStore.FormatHexShort(c);
    }

    private static void SetSlider(Slider? slider, float value)
    {
        if (slider != null && !slider.IsDestroyed)
            slider.Value.Value = value;
    }

    private static void SetByteField(TextInput? input, float value)
    {
        if (input == null || input.IsDestroyed || input.IsFocused)
            return;
        FieldHint.Clear(input);
        input.Text.Value = ColorSwatchStore.ToByte(value).ToString(CultureInfo.InvariantCulture);
    }

    private static void SetWholeField(TextInput? input, float value)
    {
        if (input == null || input.IsDestroyed || input.IsFocused)
            return;
        FieldHint.Clear(input);
        input.Text.Value = ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture);
    }

    private void RecordUndoNow()
    {
        if (!_undoCaptured || _undoRecorded || _cancelled)
            return;
        if (Field is not { IsDestroyed: false } field)
            return;
        _undoRecorded = true;
        if (Equals(_undoBefore, field.BoxedValue))
            return;
        InspectorUndo.RecordEdit(this, field, _undoBefore, field.BoxedValue);
        var committed = ReadPickerColor();
        if (committed != null)
            ColorSwatchStore.PushRecent(committed.Value);
    }

    public override void OnDestroy()
    {
        // closing via the X commits like Save since live edits are already applied, Cancel already restored
        RecordUndoNow();
        // a dead panel must never keep eating world presses
        if (ReferenceEquals(ActiveSampler, this))
        {
            ActiveSampler = null;
            _sampling = false;
        }
        base.OnDestroy();
    }

    // hue in degrees [0,360), s/v in [0,1]. degenerate RGB like grey keeps the callers hue/sat instead of snapping to 0

    private static void RgbToHsv(color c, ref float hue, ref float sat, out float value)
    {
        float max = MathF.Max(c.r, MathF.Max(c.g, c.b));
        float min = MathF.Min(c.r, MathF.Min(c.g, c.b));
        float delta = max - min;
        value = max;

        if (delta > 1e-6f)
        {
            float h;
            if (max == c.r)
                h = 60f * (((c.g - c.b) / delta) % 6f);
            else if (max == c.g)
                h = 60f * ((c.b - c.r) / delta + 2f);
            else
                h = 60f * ((c.r - c.g) / delta + 4f);
            if (h < 0f) h += 360f;
            hue = h;
        }
        if (max > 1e-6f)
            sat = delta / max;
    }

    private static color HsvToRgb(float h, float s, float v)
    {
        h = ((h % 360f) + 360f) % 360f;
        float c = v * s;
        float x = c * (1f - MathF.Abs((h / 60f) % 2f - 1f));
        float m = v - c;
        (float r, float g, float b) = (int)(h / 60f) switch
        {
            0 => (c, x, 0f),
            1 => (x, c, 0f),
            2 => (0f, c, x),
            3 => (0f, x, c),
            4 => (x, 0f, c),
            _ => (c, 0f, x),
        };
        return new color(r + m, g + m, b + m, 1f);
    }
}
