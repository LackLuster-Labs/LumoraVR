// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the choice survives rebuilds and no height gets written until Save
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class HeightPanel : Component
{
    public const int SaveIndex = 1;
    private const int LeaveIndex = 0;

    public const float Height = 168f;
    private const float LanguageGap = 16f;
    private const float GaugeWidth = 76f;
    private const float GaugeGap = 18f;
    private const float RowGap = 6f;
    private const float ReadoutHeight = 44f;
    private const float BarHeight = 26f;
    private const float EntryHeight = 34f;
    private const float MeasureWidth = 196f;
    private const float EntryGap = 8f;
    private const float HintHeight = 36f;
    private const float HeadSize = 18f;
    private const float BodyWidth = 22f;
    private const float RulerWidth = 2f;
    private const float TickEvery = 0.5f;
    private const float ShortTick = 8f;
    private const float LongTick = 14f;
    private const float ReadoutSize = 34f;
    private const int FieldLength = 24;

    private static readonly LocaleText DefaultHint = "Height.Hint.Type".AsLocale("Type it as 175 cm, 1.75 m or 5 ft 9 in, or drag the bar.");
    private static readonly LocaleText SeatedHint = "Height.Hint.Seated".AsLocale("Seated mode is on, so type your height here. Measuring needs you on your feet.");
    private static readonly LocaleText UnreadableHint = "Height.Hint.Unreadable".AsLocale("That does not read as a height. Try 175 cm or 5 ft 9 in.");
    private static readonly LocaleText SettlingHint = "Height.Hint.Settling".AsLocale("Stand straight and look ahead.");
    private static readonly LocaleText ReadingHint = "Height.Hint.Reading".AsLocale("Hold still.");
    private static readonly LocaleText NoTrackingHint = "Height.Hint.NoTracking".AsLocale("The headset has lost tracking. Put it on and try again, or type your height.");
    private static readonly LocaleText NoFloorHint = "Height.Hint.NoFloor".AsLocale("Your headset is not reporting where the floor is, so nothing was taken. Set the floor in its own settings, or type your height.");
    private static readonly LocaleText LooksSeatedHint = "Height.Hint.LooksSeated".AsLocale("That reading looks like sitting down. Stand up and try again, or type your height.");
    private static readonly LocaleText MovedHint = "Height.Hint.Moved".AsLocale("You moved during the reading. Stand still and try again.");
    private static readonly LocaleText MeasureLabel = "Height.Measure.Button".AsLocale("Stand straight and measure");
    private static readonly LocaleText MeasuringLabel = "Height.Measure.Running".AsLocale("Measuring");
    private static readonly LocaleText MeasureAgainLabel = "Height.Measure.Again".AsLocale("Measure again");

    public sealed class Choice
    {
        public float Metres;
        // Measure on the Settings row already was the press, reading starts when the dialog opens
        public bool MeasureAtOnce;
    }

    private Choice _choice = new();
    private ModalHost? _host;
    private readonly HeightMeasure _measure = new();
    private SettingsFonts _fonts = new();
    private Text? _readout;
    private Text? _other;
    private Text? _hint;
    private Slider? _bar;
    private TextInput? _field;
    private SettingsChip? _measureChip;
    private RectTransform? _fieldRect;
    private RectTransform? _figureRect;
    private RectTransform? _markRect;
    private HeightTextResult _typed = HeightTextResult.Good;
    private bool _offered;
    private bool _built;
    private HeightMeasurePhase _shownPhase;
    private HeightRefusal _shownRefusal;

    public Choice Current => _choice;
    public HeightMeasure Measure => _measure;
    public TextInput? Field => _field;
    public Slider? Bar => _bar;
    public Button? MeasureButton => _measureChip?.Button;
    public Slot? MeasureSlot => _measureChip?.Slot;
    public string HintShown => _hint?.Content.Value ?? string.Empty;
    public string ReadoutShown => _readout?.Content.Value ?? string.Empty;
    public string OtherShown => _other?.Content.Value ?? string.Empty;
    public bool CanSave => _typed is HeightTextResult.Good or HeightTextResult.Empty && !_measure.Running;

    // firstRun = Skip counts as an answer and only the buttons end it, otherwise a plain dialog with Cancel
    // done runs after any save is written, index < 0 = closed unanswered
    public static ModalRequest? Open(Slot? context, bool firstRun, bool measureAtOnce, Action<ModalResult>? done = null)
    {
        var host = ModalHost.For(context);
        if (host == null)
            return null;
        var choice = new Choice { Metres = EngineSettings.UserHeight, MeasureAtOnce = measureAtOnce };
        var languages = firstRun
            ? LocaleManager.Available.Where(locale => locale.Code != PseudoLocale.Code).ToArray()
            : Array.Empty<LocaleInfo>();
        float languageHeight = languages.Length > 1 ? SetupChoices.Height(languages.Length) + LanguageGap : 0f;
        var request = new ModalRequest
        {
            Title = firstRun
                ? "Height.Step.Title".AsLocale("How tall are you?")
                : "Height.Measure.Title".AsLocale("Measure your height"),
            Message = firstRun
                ? "Height.Step.Message".AsLocale("Your avatar is sized from this, so its feet meet the floor and its hands reach yours. You can change it later in Settings.")
                : "Height.Measure.Message".AsLocale("Stand straight and look ahead. Nothing changes until you press Save."),
            Invoker = context,
            DismissOnScrim = !firstRun,
            CancelIndex = firstRun ? -1 : LeaveIndex,
            BodyHeight = Height + languageHeight,
            BuildBody = (body, modal) => body.AttachComponent<HeightPanel>().Setup(choice, modal, languages, languageHeight),
        };
        request.AddOption(firstRun ? "Height.Step.Skip".AsLocale("Skip") : "Modal.Cancel".AsLocale("Cancel"));
        request.AddOption("Height.Step.Save".AsLocale("Save"), ModalOptionStyle.Accent);
        request.Completed = result =>
        {
            if (result.Index == SaveIndex)
                EngineSettings.UserHeight = choice.Metres;
            if (result.Index == SaveIndex || (firstRun && result.Index == LeaveIndex))
                EngineSettings.HeightAsked = true;
            done?.Invoke(result);
        };
        return host.Open(request) ? request : null;
    }

    private void Setup(Choice choice, ModalHost host, LocaleInfo[] languages, float languageHeight)
    {
        _choice = choice;
        _host = host;
        var dash = Dashboard.Of(Slot);
        _fonts = new SettingsFonts { Regular = dash?.Font.Target, Semibold = dash?.FontSemibold.Target, Bold = dash?.FontBold.Target };
        if (languageHeight > 0f)
        {
            var row = SettingsUI.Child(Slot, "Language", new float2(0f, 1f), float2.One,
                new float2(0f, LanguageGap - languageHeight), float2.Zero);
            int selected = Array.FindIndex(languages, locale =>
                string.Equals(locale.Code, LocaleManager.CurrentLocale, StringComparison.OrdinalIgnoreCase));
            SetupChoices.Build(row, _fonts, "Settings.Interface.Language".AsLocale("Language"),
                Array.ConvertAll(languages, locale => locale.NativeName), selected,
                index => LocaleManager.SetLocale(languages[index].Code));
        }
        Build(languageHeight);
        _built = true;
        ApplyOffer(HeightMeasure.CanOffer(Engine.Current?.InputInterface));
        ShowValue(writeField: true);
        PaintMeasure();
        if (choice.MeasureAtOnce)
        {
            choice.MeasureAtOnce = false;
            if (_offered)
                BeginMeasure();
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_built)
            return;
        var input = Engine.Current?.InputInterface;
        bool offer = HeightMeasure.CanOffer(input);
        if (offer != _offered)
            ApplyOffer(offer);

        if (_measure.Running)
            _measure.Step(delta, input);
        if (_measure.Phase != _shownPhase || _measure.Refusal != _shownRefusal)
        {
            if (_measure.Phase == HeightMeasurePhase.Done)
            {
                _choice.Metres = _measure.Metres;
                _typed = HeightTextResult.Good;
                ShowValue(writeField: true);
            }
            PaintMeasure();
        }

        var buttons = _host?.OptionButtons;
        if (buttons != null && buttons.Count > SaveIndex)
            ListingStyle.SetInteractable(buttons[SaveIndex], CanSave);
    }

    // BUILD

    private void Build(float languageHeight)
    {
        BuildGauge(SettingsUI.Child(Slot, "Gauge", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(GaugeWidth, -languageHeight)));

        var controls = SettingsUI.Child(Slot, "Controls", float2.Zero, float2.One,
            new float2(GaugeWidth + GaugeGap, 0f), new float2(0f, -languageHeight));

        float top = 0f;
        var readout = Row(controls, "Readout", ref top, ReadoutHeight);
        _readout = SettingsUI.Label(readout, "Value", _fonts.Strong, ReadoutSize, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0.6f, 1f), float2.Zero, float2.Zero);
        _other = SettingsUI.Label(readout, "Other", _fonts.Body, DashTheme.FontHeading, DashTheme.TextDim, TextHorizontalAlignment.Right,
            new float2(0.6f, 0f), float2.One, float2.Zero, float2.Zero);

        BuildBar(Row(controls, "Bar", ref top, BarHeight));

        var entry = Row(controls, "Entry", ref top, EntryHeight);
        var fieldSlot = SettingsUI.Child(entry, "Field", float2.Zero, float2.One, float2.Zero, float2.Zero);
        _fieldRect = SettingsUI.Rect(fieldSlot);
        _field = DashTextField.Attach(fieldSlot, _fonts.Body, DashTheme.FontBody, string.Empty, FieldLength);
        LocaleTextRegistry.Bind(_field.Placeholder, "Height.Field.Placeholder".AsLocale("175 cm or 5 ft 9 in"));
        _field.EditingChanged += OnTyped;
        _field.FocusLost += OnFieldLeft;
        _field.EditingFinished += OnFieldSubmitted;

        var measureHost = SettingsUI.Child(entry, "Measure", new float2(1f, 0f), float2.One,
            new float2(-MeasureWidth, 0f), float2.Zero);
        _measureChip = SettingsChip.Build(measureHost, _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        _measureChip.Button.Clicked += (_, _) => BeginMeasure();
        measureHost.ActiveSelf.Value = false;

        var hint = Row(controls, "Hint", ref top, HintHeight);
        _hint = SettingsUI.Label(hint, "Text", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, float2.Zero);
        _hint.WordWrap.Value = true;
        _hint.Ellipsis.Value = false;
    }

    private static Slot Row(Slot parent, string name, ref float top, float height)
    {
        var row = SettingsUI.Child(parent, name, new float2(0f, 1f), float2.One,
            new float2(0f, -(top + height)), new float2(0f, -top));
        top += height + RowGap;
        return row;
    }

    private void BuildGauge(Slot gauge)
    {
        var range = SettingsCatalog.UserHeight;
        var ruler = SettingsUI.Child(gauge, "Ruler", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(RulerWidth, 0f));
        ruler.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;
        for (float at = TickEvery; at <= range.Max; at += TickEvery)
        {
            bool whole = MathF.Abs(at - MathF.Round(at)) < 0.01f;
            float share = at / range.Max;
            var tick = SettingsUI.Child(gauge, "Tick", new float2(0f, share), new float2(0f, share),
                new float2(RulerWidth, -0.5f), new float2(RulerWidth + (whole ? LongTick : ShortTick), 0.5f));
            tick.AttachComponent<Image>().Tint.Value = whole ? DashTheme.OutlineStrong : DashTheme.Divider;
        }

        var figure = SettingsUI.Child(gauge, "Figure", new float2(0.5f, 0f), new float2(0.5f, 0.7f),
            new float2(-HeadSize, 0f), new float2(HeadSize, 0f));
        _figureRect = SettingsUI.Rect(figure);
        var head = SettingsUI.Child(figure, "Head", new float2(0.5f, 1f), new float2(0.5f, 1f),
            new float2(-HeadSize * 0.5f, -HeadSize), new float2(HeadSize * 0.5f, 0f));
        SettingsUI.Panel(head, DashTheme.Accent, DashTheme.Accent, HeadSize * 0.5f);
        var body = SettingsUI.Child(figure, "Body", new float2(0.5f, 0f), new float2(0.5f, 1f),
            new float2(-BodyWidth * 0.5f, 0f), new float2(BodyWidth * 0.5f, -(HeadSize + 2f)));
        SettingsUI.Panel(body, DashTheme.AccentSoft, DashTheme.Accent, BodyWidth * 0.5f);

        var mark = SettingsUI.Child(gauge, "Mark", new float2(0f, 0.7f), new float2(1f, 0.7f),
            new float2(0f, -0.5f), new float2(0f, 0.5f));
        _markRect = SettingsUI.Rect(mark);
        mark.AttachComponent<Image>().Tint.Value = DashTheme.Accent;
    }

    private void BuildBar(Slot host)
    {
        var range = SettingsCatalog.UserHeight;
        var builder = new UIBuilder(host);
        builder.ForegroundColor(DashTheme.Accent);
        _bar = builder.Slider(_choice.Metres, range.Min, range.Max, null, DashTheme.Field);
        var rect = SettingsUI.Rect(_bar.Slot);
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        var handle = _bar.Slot.FindChild("HandleArea", recursive: false)
            ?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>();
        if (handle != null)
            _bar.AddStateTint(handle.Tint, DashTheme.OnAccent);
        _bar.ValueChanged += OnBarMoved;
    }

    // headset connect/disconnect or seated mode flipping changes the offer while this is up
    private void ApplyOffer(bool offer)
    {
        _offered = offer;
        // no measuring on offer, drop any running reading
        if (!offer)
            _measure.Cancel();
        if (_measureChip != null)
            ListingStyle.SetActive(_measureChip.Slot, offer);
        if (_fieldRect != null)
            SettingsUI.SetOffsets(_fieldRect, float2.Zero, new float2(offer ? -(MeasureWidth + EntryGap) : 0f, 0f));
        PaintHint();
    }


    private void BeginMeasure()
    {
        if (_measure.Running)
            return;
        // reset to the last good number, drops any half-typed text
        if (_field != null && _field.IsFocused)
            _field.Cancel();
        _typed = HeightTextResult.Good;
        ShowValue(writeField: true);
        _measure.Begin(Engine.Current?.InputInterface);
        PaintMeasure();
    }

    private void OnBarMoved(Slider bar, float raw)
    {
        if (_measure.Running)
            _measure.Cancel();
        _choice.Metres = BodyHeight.Snap(raw);
        _typed = HeightTextResult.Good;
        ShowValue(writeField: true);
        PaintMeasure();
    }

    private void OnTyped(TextInput field, string text)
    {
        if (_measure.Running)
            _measure.Cancel();
        _typed = BodyHeight.Read(text, out float metres);
        if (_typed == HeightTextResult.Good)
        {
            _choice.Metres = metres;
            ShowValue(writeField: false);
        }
        PaintMeasure();
    }

    // shows the parsed value once typing stops
    private void OnFieldLeft(TextInput field, string text)
    {
        // a dialog closed while the field is focused lands here on the way out
        if (IsDestroyed || Slot == null || Slot.IsDestroyed || _readout is not { IsDestroyed: false })
            return;
        if (_typed is not (HeightTextResult.Good or HeightTextResult.Empty))
            return;
        _typed = HeightTextResult.Good;
        ShowValue(writeField: true);
        PaintHint();
    }

    private void OnFieldSubmitted(TextInput field, string text)
    {
        if (CanSave && _host != null && !_host.IsDestroyed)
            _host.Complete(SaveIndex);
    }

    // PAINT

    private void ShowValue(bool writeField)
    {
        float metres = _choice.Metres;
        if (_readout != null)
            ListingStyle.SetText(_readout, BodyHeight.Describe(metres));
        if (_other != null)
            ListingStyle.SetText(_other, BodyHeight.DescribeOther(metres));
        if (_bar != null)
        {
            var range = SettingsCatalog.UserHeight;
            ListingStyle.SetSlider(_bar, range.Min, range.Max, metres);
        }
        if (writeField && _field != null && !_field.IsDestroyed)
        {
            string text = BodyHeight.Describe(metres);
            if (_field.Text.Value != text)
                _field.Text.Value = text;
        }
        float share = metres / SettingsCatalog.UserHeight.Max;
        if (_figureRect != null)
            SettingsUI.SetAnchors(_figureRect, new float2(0.5f, 0f), new float2(0.5f, share));
        if (_markRect != null)
            SettingsUI.SetAnchors(_markRect, new float2(0f, share), new float2(1f, share));
    }

    private void PaintMeasure()
    {
        _shownPhase = _measure.Phase;
        _shownRefusal = _measure.Refusal;
        if (_measureChip != null)
        {
            var label = _measure.Phase switch
            {
                HeightMeasurePhase.Settling or HeightMeasurePhase.Reading => MeasuringLabel,
                HeightMeasurePhase.Done or HeightMeasurePhase.Refused => MeasureAgainLabel,
                _ => MeasureLabel,
            };
            LocaleTextRegistry.Bind(_measureChip.Text, label);
            bool running = _measure.Running;
            _measureChip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, running ? DashTheme.TextMuted : DashTheme.Text);
            _measureChip.SetInteractable(!running);
        }
        PaintHint();
    }

    private void PaintHint()
    {
        if (_hint == null)
            return;
        var (text, tint) = HintNow();
        LocaleTextRegistry.Bind(_hint, text);
        ListingStyle.SetTextColor(_hint, tint);
    }

    private (LocaleText Text, color Tint) HintNow()
    {
        var range = SettingsCatalog.UserHeight;
        switch (_typed)
        {
            case HeightTextResult.Unreadable:
                return (UnreadableHint, DashTheme.Negative);
            case HeightTextResult.OutOfRange:
                return ("Height.Hint.Range".AsLocale("Heights from {0} to {1} work here.", BodyHeight.Describe(range.Min), BodyHeight.Describe(range.Max)), DashTheme.Negative);
        }
        switch (_measure.Phase)
        {
            case HeightMeasurePhase.Settling:
                return (SettlingHint, DashTheme.Text);
            case HeightMeasurePhase.Reading:
                return (ReadingHint, DashTheme.Text);
            case HeightMeasurePhase.Done:
                return ("Height.Hint.Measured".AsLocale("Measured {0}. Save keeps it.", BodyHeight.Describe(_measure.Metres)), DashTheme.Positive);
            case HeightMeasurePhase.Refused:
                switch (_measure.Refusal)
                {
                    case HeightRefusal.NoTracking: return (NoTrackingHint, DashTheme.Warning);
                    case HeightRefusal.NoFloor: return (NoFloorHint, DashTheme.Warning);
                    case HeightRefusal.LooksSeated: return (LooksSeatedHint, DashTheme.Warning);
                    case HeightRefusal.Moved: return (MovedHint, DashTheme.Warning);
                }
                break;
        }
        return (SeatedMode.InHeadset && EngineSettings.SeatedMode ? SeatedHint : DefaultHint, DashTheme.TextDim);
    }
}
