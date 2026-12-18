// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// canvas hit scan, last match wins, so the scrims PointerBlocker must be added before the panel slot
// scrim and panel each get a DrawBatchRoot + OverlayLevel or the dialog loses draw order to the nav bar, ffs
[SingleInstancePerSlot]
[ComponentCategory("UI")]
public sealed partial class ModalHost : UIComponent
{
    private const float PanelWidth = 560f;
    private const float SidePadding = 24f;
    private const float RowSpacing = 16f;
    private const float TitleHeight = 30f;
    private const float TitleSize = 22f;
    private const float MessageSize = 15f;
    // fixed message height when the dialog has widgets in it, the language can change while its open
    private const float MessageHeight = 72f;
    private const float PromptHeight = 40f;
    private const float ChoiceHeight = 46f;
    private const float ChoiceSpacing = 6f;
    // past this the list scrolls, the dialog doesn't grow taller than the screen
    private const int MaxVisibleChoices = 7;
    private const float ButtonsHeight = 46f;
    private const float AnswerRadius = DashTheme.RadiusControl + 2f;

    private static readonly color ScrimFill = DashTheme.ModalScrim;
    private static readonly color PanelFill = DashTheme.Panel;
    private static readonly color PanelBorder = DashTheme.OutlineStrong;
    private static readonly color TextPrimary = DashTheme.Text;
    private static readonly color TextDim = DashTheme.TextDim;

    private static readonly LocaleText CancelLabel = "Modal.Cancel".AsLocale("Cancel");
    private static readonly LocaleText ConfirmLabel = "Modal.Confirm".AsLocale("Confirm");
    private static readonly LocaleText OkLabel = "Modal.OK".AsLocale("OK");

    private readonly List<ModalRequest> _stack = new();
    private Slot? _scrim;
    private Slot? _panel;
    private ModalDialogRelay? _relay;
    private TextInput? _promptInput;
    private TextInput? _returnFocus;
    private float _messageRoom;

    public bool IsOpen => _stack.Count > 0;
    public int Depth => _stack.Count;
    public ModalRequest? Current => _stack.Count > 0 ? _stack[_stack.Count - 1] : null;
    public Slot? ScrimSlot => _scrim;
    public Slot? PanelSlot => _panel;
    public TextInput? PromptInput => _promptInput;
    public IReadOnlyList<Button> OptionButtons => _relay?.Options ?? (IReadOnlyList<Button>)Array.Empty<Button>();

    public event Action<ModalHost, Slot?>? Closed;

    // the one host a slots dialogs go to, null while it has none
    public static ModalHost? Over(Slot? context)
    {
        if (context == null || context.IsDestroyed)
            return null;
        var host = context.GetComponentInParents<ModalHost>() ?? QuickStand.Of(context)?.Dash?.Slot.GetComponent<ModalHost>();
        return host is { IsDestroyed: false } ? host : null;
    }

    // nearest host above this slot, else makes one on the dashboard or canvas root. non-null in a world
    // since a missing modal branch at call sites would quietly skip confirmations
    public static ModalHost? For(Slot? context)
    {
        if (context == null || context.IsDestroyed)
            return null;
        if (Over(context) is { } existing)
            return existing;

        var owner = (context.GetComponentInParents<Dashboard>() ?? QuickStand.Of(context)?.Dash)?.Slot
            ?? context.GetComponentInParents<Canvas>()?.Slot
            ?? context;
        return owner.GetComponent<ModalHost>() ?? owner.AttachComponent<ModalHost>();
    }

    public static bool Confirm(Slot? context, LocaleText title, LocaleText message, LocaleText confirmLabel,
        Action confirmed, bool destructive = true)
    {
        var host = For(context);
        if (host == null)
            return false;
        var request = new ModalRequest
        {
            Title = title,
            Message = message,
            Invoker = context,
            CancelIndex = 0,
            Completed = result =>
            {
                if (result.Index == 1)
                    confirmed();
            },
        };
        request.AddOption(CancelLabel);
        request.AddOption(confirmLabel, destructive ? ModalOptionStyle.Destructive : ModalOptionStyle.Accent);
        return host.Open(request);
    }

    public static bool Ask(Slot? context, LocaleText title, LocaleText message, string initial,
        Action<string> submitted, LocaleText placeholder = default)
    {
        var host = For(context);
        if (host == null)
            return false;
        var request = new ModalRequest
        {
            Title = title,
            Message = message,
            Invoker = context,
            Prompt = true,
            PromptInitial = initial ?? string.Empty,
            PromptPlaceholder = placeholder,
            CancelIndex = 0,
            DefaultIndex = 1,
            Completed = result =>
            {
                if (result.Index == 1)
                    submitted(result.Text);
            },
        };
        request.AddOption(CancelLabel);
        request.AddOption(OkLabel, ModalOptionStyle.Accent);
        return host.Open(request);
    }

    public bool Open(ModalRequest? request)
    {
        if (request == null || IsDestroyed || Slot == null || Slot.IsDestroyed)
            return false;
        if (request.Options.Count == 0)
            request.AddOption(OkLabel, ModalOptionStyle.Accent);

        // focused field loses the keyboard till close, a field focused under a modal swallows the dialogs keys
        if (_stack.Count == 0)
        {
            _returnFocus = TextInput.Focused;
            _returnFocus?.Unfocus();
        }

        _stack.Add(request);
        Build(request);
        Refit();
        return true;
    }

    // index = position in the request's option list
    public void Complete(int index)
    {
        if (_stack.Count == 0)
            return;
        var request = _stack[_stack.Count - 1];
        _stack.RemoveAt(_stack.Count - 1);
        string text = _relay?.PromptText ?? string.Empty;
        var invoker = request.Invoker;

        Teardown();
        if (_stack.Count > 0)
            Build(_stack[_stack.Count - 1]);
        else
            RestoreFocus();

        // callback runs LAST so it can open another dialog on an idle host
        request.Completed?.Invoke(new ModalResult(index, text, request.SelectedChoice));
        Closed?.Invoke(this, invoker);
        Refit();
    }

    public void CompleteDefault()
    {
        var request = Current;
        Complete(request?.DefaultIndex ?? -1);
    }

    public void Dismiss()
    {
        var request = Current;
        if (request == null)
            return;
        if (!request.DismissOnScrim)
            return;
        Complete(request.CancelIndex);
    }

    // each parked request still gets its callback, so nothing waits forever. one that stays until chosen stays put
    public void CloseAll()
    {
        if (_stack.Count == 0)
            return;
        var pending = new List<ModalRequest>(_stack);
        var kept = pending.FindAll(r => r.StaysUntilChosen);
        if (kept.Count == pending.Count)
            return;
        pending.RemoveAll(r => r.StaysUntilChosen);
        bool topStays = kept.Count > 0 && ReferenceEquals(kept[kept.Count - 1], _stack[_stack.Count - 1]);
        _stack.Clear();
        _stack.AddRange(kept);
        if (!topStays)
        {
            Teardown();
            if (_stack.Count > 0)
                Build(_stack[_stack.Count - 1]);
            else
                RestoreFocus();
        }
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            pending[i].Completed?.Invoke(new ModalResult(pending[i].CancelIndex, string.Empty, -1));
            Closed?.Invoke(this, pending[i].Invoker);
        }
        Refit();
    }

    // the dashs own host draws wherever the dash has its face
    private Dashboard? OwnDash => Slot?.GetComponent<Dashboard>() is { IsDestroyed: false } dash ? dash : null;

    private Slot Face => OwnDash?.FaceSlot ?? Slot;

    private void Refit() => OwnDash?.RefitFace();

    public override void OnDestroy()
    {
        _stack.Clear();
        Teardown();
        base.OnDestroy();
    }

    private void RestoreFocus()
    {
        var target = _returnFocus;
        _returnFocus = null;
        if (target != null && !target.IsDestroyed && target.Slot != null && target.Slot.IsActive)
            target.Focus();
    }

    private void Teardown()
    {
        if (_promptInput != null && !_promptInput.IsDestroyed && _promptInput.IsFocused)
            _promptInput.Unfocus();
        _promptInput = null;
        if (_choiceSearch != null && !_choiceSearch.IsDestroyed && _choiceSearch.IsFocused)
            _choiceSearch.Unfocus();
        _choiceSearch = null;
        _relay = null;
        if (_panel != null && !_panel.IsDestroyed)
            _panel.Destroy();
        _panel = null;
        if (_scrim != null && !_scrim.IsDestroyed)
            _scrim.Destroy();
        _scrim = null;
        MarkDirty();
    }

    // BUILD

    private void Build(ModalRequest request)
    {
        Teardown();

        var font = ResolveFont();
        var dash = Dashboard.Of(Slot);
        var strong = dash?.FontSemibold.Target ?? font;

        _scrim = Face.AddSlot("ModalScrim");
        _scrim.Persistent.Value = false;
        var scrimRect = _scrim.AttachComponent<RectTransform>();
        Fill(scrimRect);
        _scrim.OrderOffset.Value = 20000L;
        // one band up from the dash cards' backdrops, at the same top priority as any card at level 2 but later in
        // order, so it draws over and dims every card under the dialog. the dialog itself sits a band above that - xlinka
        _scrim.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        // before the Button, hit scan takes the last match on a slot so block first and the dismiss button wins
        // on the scrim itself
        _scrim.AttachComponent<PointerBlocker>();

        _panel = Face.AddSlot("ModalPanel");
        _panel.Persistent.Value = false;
        float width = request.FitOptions ? FittedWidth(request)
            : request.BuildBody != null ? PanelWidth
            : System.Math.Min(PanelWidth, AvailableSize.x - 32f);
        _messageRoom = MessageRoom(request, font, width - SidePadding * 2f);
        float height = MeasureHeight(request);
        var panelRect = _panel.AttachComponent<RectTransform>();
        panelRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        panelRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        panelRect.OffsetMin.Value = new float2(-width * 0.5f, -height * 0.5f);
        panelRect.OffsetMax.Value = new float2(width * 0.5f, height * 0.5f);
        _panel.OrderOffset.Value = 20001L;
        _panel.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        SettingsUI.Panel(_panel, PanelFill, PanelBorder, DashTheme.RadiusPanel);
        // eats panel background presses so they never fall through to the scrim dismiss
        _panel.AttachComponent<Button>();

        _relay = _panel.AttachComponent<ModalDialogRelay>();
        _relay.Host = this;

        if (request.DismissOnScrim)
            _scrim.AttachComponent<Button>().SetAction(_relay.OnScrimPressed);
        // image after the button so Button.OnAttach doesn't put a hover/press tint driver on the whole backdrop
        // a canvas out in a world has no dash and just goes dark
        if (dash is { Simple: true })
            DashScrim.Attach(_scrim);
        else
            _scrim.AttachComponent<Image>().Tint.Value = ScrimFill;

        var column = _panel.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.PaddingLeft.Value = SidePadding;
        column.PaddingRight.Value = SidePadding;
        column.PaddingTop.Value = SidePadding;
        column.PaddingBottom.Value = SidePadding;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        AddLabel(_panel, "Title", request.Title, TitleSize, TextPrimary, TitleHeight, dash?.FontBold.Target ?? font).Shrinks();
        if (_messageRoom > 0f)
            AddLabel(_panel, "Message", request.Message, MessageSize, TextDim, _messageRoom, font, wrap: true);

        if (request.SearchChoices)
            BuildSearchableChoices(_panel, request, font);
        else if (request.Choices.Count > 0)
            BuildChoices(_panel, request, font);

        if (request.BuildBody != null)
            BuildCustomBody(_panel, request);

        if (request.Prompt)
            BuildPrompt(_panel, request, font);

        BuildButtons(_panel, request, strong);

        // a DrawBatchRoot left at level 0 draws under this panel and a long list shows up empty - xlinka
        foreach (var chunk in _panel.GetComponentsInChildren<DrawBatchRoot>(false))
            chunk.OverlayLevel = 3;

        MarkDirty();
    }

    private void BuildCustomBody(Slot panel, ModalRequest request)
    {
        var body = panel.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        SetFixedHeight(body, request.BodyHeight);
        request.BuildBody!(body, this);
    }

    private void BuildChoices(Slot panel, ModalRequest request, IAssetProvider<FontSet>? font)
    {
        int visible = System.Math.Min(request.Choices.Count, MaxVisibleChoices);
        float height = visible * ChoiceHeight + (visible - 1) * ChoiceSpacing;

        var host = panel.AddSlot("Choices");
        host.AttachComponent<RectTransform>();
        SetFixedHeight(host, height);

        Slot listRoot = host;
        if (request.Choices.Count > visible)
        {
            // the builder's scroller, it carries the content sizing the working scrollers use
            var builder = new UIBuilder(host);
            builder.ScrollRect(out var content, background: new color(0f, 0f, 0f, 0f));
            Fill(builder.Current.GetComponent<RectTransform>()!);
            listRoot = content.Slot;
        }

        var column = listRoot.AttachComponent<VerticalLayout>();
        column.Spacing.Value = ChoiceSpacing;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        for (int i = 0; i < request.Choices.Count; i++)
        {
            var choice = request.Choices[i];
            var row = listRoot.AddSlot("Choice");
            row.AttachComponent<RectTransform>();
            SetFixedHeight(row, ChoiceHeight);

            var plate = SettingsUI.Panel(row, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.ControlRadius);
            var button = row.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = SettingsMetrics.ControlRadius;
            button.SetAction(_relay!.OnChoicePressed);
            int index = i;
            button.HoverEntered += _ => PaintChoice(plate, request.SelectedChoice == index, hovered: true);
            button.HoverExited += _ => PaintChoice(plate, request.SelectedChoice == index, hovered: false);
            _relay.Choices.Add(button);
            _relay.ChoicePanels.Add(plate);
            PaintChoice(plate, i == request.SelectedChoice, hovered: false);

            bool detailed = !string.IsNullOrEmpty(choice.Detail.Resolve());
            AddChoiceLabel(row, choice.Label, MessageSize, TextPrimary, font, TextHorizontalAlignment.Left,
                float2.Zero, new float2(detailed ? 0.68f : 1f, 1f), new float2(14f, 0f), new float2(detailed ? 0f : -14f, 0f)).Shrinks();
            if (detailed)
                AddChoiceLabel(row, choice.Detail, DashTheme.FontSmall, TextDim, font, TextHorizontalAlignment.Right,
                    new float2(0.68f, 0f), float2.One, float2.Zero, new float2(-14f, 0f)).Shrinks();
        }
    }

    private static void PaintChoice(RoundedPanel plate, bool picked, bool hovered)
    {
        if (!plate.IsDestroyed)
            SettingsUI.SetPaint(plate, picked ? BigPaint.On(DashTheme.Accent, hovered) : hovered ? BigPaint.CardHover : BigPaint.Card,
                picked ? BigPaint.OnRim(DashTheme.Accent) : BigPaint.CardRim);
    }

    private static Text AddChoiceLabel(Slot parent, LocaleText text, float size, color tint,
        IAssetProvider<FontSet>? font, TextHorizontalAlignment align,
        float2 anchorMin, float2 anchorMax, float2 offsetMin, float2 offsetMax)
    {
        var slot = parent.AddSlot("Label");
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = anchorMin;
        rect.AnchorMax.Value = anchorMax;
        rect.OffsetMin.Value = offsetMin;
        rect.OffsetMax.Value = offsetMax;

        var label = slot.AttachComponent<Text>();
        label.Content.Value = text.Resolve();
        label.Size.Value = size;
        label.Color.Value = tint;
        label.HorizontalAlignment.Value = align;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        if (font != null)
            label.Font.Target = font;
        return label;
    }

    internal void SelectChoice(int index)
    {
        var request = Current;
        if (request == null || index < 0 || index >= request.Choices.Count)
            return;
        request.SelectedChoice = index;

        var panels = _relay?.ChoicePanels;
        if (panels != null)
        {
            for (int i = 0; i < panels.Count; i++)
                PaintChoice(panels[i], i == index, hovered: i == index);
        }

        try
        {
            // close before the picker callback, a language or resolution change can rebuild UI and the callback can
            // open another dialog
            if (request.CloseOnChoice)
                Complete(request.CancelIndex);
            request.ChoiceChanged?.Invoke(index);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"ModalHost: a choice handler threw: {ex.Message}");
        }
    }

    private void BuildPrompt(Slot panel, ModalRequest request, IAssetProvider<FontSet>? font)
    {
        var host = panel.AddSlot("PromptRow");
        host.AttachComponent<RectTransform>();
        SetFixedHeight(host, PromptHeight);

        var input = DashTextField.Attach(SettingsUI.Fill(host, "Field"), font, MessageSize, request.PromptPlaceholder.Resolve(), 0, BigPaint.CardRim);
        input.Text.Value = request.PromptInitial;
        input.SetSubmitAction(_relay!.OnPromptSubmitted);
        _relay.PromptInput = input;
        _promptInput = input;

        input.Focus();
    }

    private void BuildButtons(Slot panel, ModalRequest request, IAssetProvider<FontSet>? font)
    {
        var row = panel.AddSlot("Buttons");
        row.AttachComponent<RectTransform>();
        SetFixedHeight(row, ButtonsHeight);
        var layout = row.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = ButtonSpacing;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = true;

        for (int i = 0; i < request.Options.Count; i++)
        {
            var option = request.Options[i];
            var cell = row.AddSlot("Option");
            cell.AttachComponent<RectTransform>();
            var element = cell.AttachComponent<LayoutElement>();
            element.FlexibleWidth.Value = 1f;
            element.FlexibleHeight.Value = 1f;
            if (request.FitOptions)
            {
                element.MinWidth.Value = 0f;
                element.PreferredWidth.Value = OptionWidth(option.Label.Resolve());
            }
            var rest = PaintFor(option.Style, lit: false);
            var lit = PaintFor(option.Style, lit: true);
            var plate = SettingsUI.Panel(cell, rest.Fill, rest.Rim, AnswerRadius);
            var button = cell.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = AnswerRadius;
            // an answer that can't be pressed yet has to look it, a live looking dead button gets clicked again and
            // again and the click that finally lands is followed by more on whatever card comes next - xlinka
            Tint(button, plate.Color, rest.Fill, lit.Fill, BigPaint.Card);
            Tint(button, plate.OutlineColor, rest.Rim, lit.Rim, BigPaint.CardRim);
            button.SetAction(_relay!.OnOptionPressed);
            _relay.Options.Add(button);

            var label = AddFillLabel(cell, option.Label, OptionTextSize, rest.Ink, font).Shrinks();
            SettingsUI.SetOffsets(SettingsUI.Rect(label.Slot), new float2(10f, 0f), new float2(-10f, 0f));
            Tint(button, label.Color, rest.Ink, lit.Ink, DashTheme.TextMuted);
        }
    }

    private static void Tint(Button button, IField<color> target, in color rest, in color lit, in color dead)
    {
        var driver = button.AddStateTint(target, rest, TintBlend.Replace);
        driver.HoverColor.Value = lit;
        driver.PushedColor.Value = lit;
        driver.DisabledColor.Value = dead;
        driver.Apply();
    }

    private static (color Fill, color Rim, color Ink) PaintFor(ModalOptionStyle style, bool lit) => style switch
    {
        ModalOptionStyle.Accent => (BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, lit ? 0.5f : 0.36f), DashTheme.Accent, TextPrimary),
        ModalOptionStyle.Destructive => (BigPaint.Soft(DashTheme.Negative, lit), BigPaint.SoftRim(DashTheme.Negative, lit), DashTheme.NegativeHover),
        _ => (lit ? DashTheme.SurfaceHover : DashTheme.Surface, BigPaint.CardRim, TextPrimary),
    };

    private const float OptionTextSize = DashTheme.FontBody;
    private const float OptionPad = 18f;
    private const float OptionMinWidth = 96f;
    private const float ButtonSpacing = 12f;

    // a guess at the label's width, no font metrics until the text lays out. wide scripts take a full em - xlinka
    private static float OptionWidth(string label)
    {
        float ems = 0f;
        foreach (char c in label ?? string.Empty)
            ems += c >= 0x1100 && (c <= 0x11FF || c >= 0x2E80 && c <= 0xA4CF || c >= 0xAC00 && c <= 0xD7AF || c >= 0xF900 && c <= 0xFAFF
                || c >= 0xFF00 && c <= 0xFFEF) ? 1f : 0.56f;
        return System.Math.Max(OptionMinWidth, ems * OptionTextSize + OptionPad * 2f);
    }

    private float FittedWidth(ModalRequest request)
    {
        float row = 0f;
        foreach (var option in request.Options)
            row += OptionWidth(option.Label.Resolve());
        row += ButtonSpacing * System.Math.Max(0, request.Options.Count - 1) + SidePadding * 2f;
        // a menu on a panel of its own makes room for what its dialog needs
        float room = OwnDash is { OnOwnPanel: true } ? QuickMenu.BigWidth : AvailableSize.x;
        return System.Math.Min(System.Math.Max(PanelWidth, row), System.Math.Max(PanelWidth, room - 32f));
    }

    // sized to the text, but with widgets or ExtraMessageHeight it keeps at least the room it asked for
    // a fallback font for a name can load a moment later and make the text taller - xlinka
    private static float MessageRoom(ModalRequest request, IAssetProvider<FontSet>? font, float width)
    {
        if (request.Message.IsEmpty)
            return 0f;
        float words = new SettingsRowFit().Block(font, request.Message.Resolve(), MessageSize, width) + 6f;
        return request.BuildBody != null || request.ExtraMessageHeight > 0f
            ? System.Math.Max(words, MessageHeight + request.ExtraMessageHeight)
            : words;
    }

    private float MeasureHeight(ModalRequest request)
    {
        if (request.SearchChoices)
            return SearchableChromeHeight(request) + SearchableListHeight(request);
        float height = SidePadding * 2f + TitleHeight + ButtonsHeight + RowSpacing;
        if (_messageRoom > 0f)
            height += _messageRoom + RowSpacing;
        if (request.Prompt)
            height += PromptHeight + RowSpacing;
        if (request.BuildBody != null)
            height += request.BodyHeight + RowSpacing;
        if (request.Choices.Count > 0)
        {
            int visible = System.Math.Min(request.Choices.Count, MaxVisibleChoices);
            height += visible * ChoiceHeight + (visible - 1) * ChoiceSpacing + RowSpacing;
        }
        return height;
    }

    private IAssetProvider<FontSet>? ResolveFont()
    {
        var dashboard = Dashboard.Of(Slot);
        if (dashboard?.Font.Target != null)
            return dashboard.Font.Target;
        // no dashboard above, world space panel with its own canvas, borrow a font the canvas already uses
        // text with no font renders NOTHING and the dialog is bloody empty
        var canvasSlot = Slot.GetComponentInParents<Canvas>()?.Slot ?? Slot;
        foreach (var text in canvasSlot.GetComponentsInChildren<Text>())
        {
            if (text.Font.Target != null)
                return text.Font.Target;
        }
        return null;
    }

    private static Text AddLabel(Slot parent, string name, in LocaleText content, float size, color textColor,
        float height, IAssetProvider<FontSet>? font, bool wrap = false)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        SetFixedHeight(slot, height);
        var text = slot.AttachComponent<Text>();
        text.Font.Target = font!;
        text.Size.Value = size;
        text.Color.Value = textColor;
        text.WordWrap.Value = wrap;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return LocaleTextRegistry.Bind(text, in content);
    }

    private static Text AddFillLabel(Slot parent, in LocaleText content, float size, color textColor,
        IAssetProvider<FontSet>? font)
    {
        var slot = parent.AddSlot("Label");
        Fill(slot.AttachComponent<RectTransform>());
        var text = slot.AttachComponent<Text>();
        text.Font.Target = font!;
        text.Size.Value = size;
        text.Color.Value = textColor;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return LocaleTextRegistry.Bind(text, in content);
    }

    private static void SetFixedHeight(Slot slot, float height)
    {
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
        element.FlexibleWidth.Value = 1f;
    }

    private static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }

    private void MarkDirty()
    {
        if (Slot != null)
            Face.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }
}
