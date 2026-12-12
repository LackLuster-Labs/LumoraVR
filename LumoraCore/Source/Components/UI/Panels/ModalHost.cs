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
    private const float TitleHeight = 40f;
    private const float MessageHeight = 72f;
    private const float PromptHeight = 40f;
    private const float ChoiceHeight = 46f;
    private const float ChoiceSpacing = 6f;
    // past this the list scrolls, the dialog doesn't grow taller than the screen
    private const int MaxVisibleChoices = 7;
    private const float ButtonsHeight = 52f;
    private const float CornerRadius = DashTheme.RadiusCard;

    private static readonly color ScrimFill = DashTheme.ModalScrim;
    private static readonly color PanelFill = DashTheme.Panel;
    private static readonly color PanelBorder = DashTheme.OutlineStrong;
    private static readonly color NeutralFill = DashTheme.Surface;
    private static readonly color AccentFill = DashTheme.Accent;
    private static readonly color DestructiveFill = DashTheme.Negative;
    private static readonly color FieldFill = DashTheme.Field;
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

    public bool IsOpen => _stack.Count > 0;
    public int Depth => _stack.Count;
    public ModalRequest? Current => _stack.Count > 0 ? _stack[_stack.Count - 1] : null;
    public Slot? ScrimSlot => _scrim;
    public Slot? PanelSlot => _panel;
    public TextInput? PromptInput => _promptInput;
    public IReadOnlyList<Button> OptionButtons => _relay?.Options ?? (IReadOnlyList<Button>)Array.Empty<Button>();

    public event Action<ModalHost, Slot?>? Closed;

    // nearest host above this slot, else makes one on the dashboard or canvas root. non-null in a world
    // since a missing modal branch at call sites would quietly skip confirmations
    public static ModalHost? For(Slot? context)
    {
        if (context == null || context.IsDestroyed)
            return null;
        var existing = context.GetComponentInParents<ModalHost>();
        if (existing != null && !existing.IsDestroyed)
            return existing;

        var owner = context.GetComponentInParents<Dashboard>()?.Slot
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
    }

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
        var rounded = Dashboard.Of(Slot)?.RoundedSprite;

        _scrim = Slot.AddSlot("ModalScrim");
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

        _panel = Slot.AddSlot("ModalPanel");
        _panel.Persistent.Value = false;
        float height = MeasureHeight(request);
        float width = request.SearchChoices ? System.Math.Min(PanelWidth, AvailableSize.x - 32f)
            : request.FitOptions ? FittedWidth(request)
            : PanelWidth;
        var panelRect = _panel.AttachComponent<RectTransform>();
        panelRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        panelRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        panelRect.OffsetMin.Value = new float2(-width * 0.5f, -height * 0.5f);
        panelRect.OffsetMax.Value = new float2(width * 0.5f, height * 0.5f);
        _panel.OrderOffset.Value = 20001L;
        _panel.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        RoundedPanel(_panel, PanelFill, PanelBorder, rounded);
        // eats panel background presses so they never fall through to the scrim dismiss
        _panel.AttachComponent<Button>();

        _relay = _panel.AttachComponent<ModalDialogRelay>();
        _relay.Host = this;

        if (request.DismissOnScrim)
            _scrim.AttachComponent<Button>().SetAction(_relay.OnScrimPressed);
        // image after the button so Button.OnAttach doesn't put a hover/press tint driver on the whole backdrop
        _scrim.AttachComponent<Image>().Tint.Value = ScrimFill;

        var column = _panel.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.PaddingLeft.Value = SidePadding;
        column.PaddingRight.Value = SidePadding;
        column.PaddingTop.Value = SidePadding;
        column.PaddingBottom.Value = SidePadding;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        AddLabel(_panel, "Title", request.Title, 26f, TextPrimary, TitleHeight, font);
        if (!request.SearchChoices || !request.Message.IsEmpty)
            AddLabel(_panel, "Message", request.Message, 17f, TextDim, MessageHeight + request.ExtraMessageHeight, font, wrap: true);

        if (request.SearchChoices)
            BuildSearchableChoices(_panel, request, font, rounded);
        else if (request.Choices.Count > 0)
            BuildChoices(_panel, request, font, rounded);

        if (request.BuildBody != null)
            BuildCustomBody(_panel, request);

        if (request.Prompt)
            BuildPrompt(_panel, request, font);

        BuildButtons(_panel, request, font, rounded);

        MarkDirty();
    }

    private void BuildCustomBody(Slot panel, ModalRequest request)
    {
        var body = panel.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        SetFixedHeight(body, request.BodyHeight);
        request.BuildBody!(body, this);
        // a chunk draws in its own level's band, at 0 that's under this panel
        foreach (var chunk in body.GetComponentsInChildren<DrawBatchRoot>(false))
            chunk.OverlayLevel = 3;
    }

    private void BuildChoices(Slot panel, ModalRequest request, IAssetProvider<FontSet>? font,
        IAssetProvider<TextureAsset>? rounded)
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

            bool selected = i == request.SelectedChoice;
            var image = RoundedPanel(row, selected ? AccentFill : NeutralFill, PanelBorder, rounded);

            var button = row.AttachComponent<Button>();
            button.SetAction(_relay!.OnChoicePressed);
            _relay.Choices.Add(button);
            _relay.ChoicePanels.Add(image);

            AddChoiceLabel(row, choice.Label, 17f, TextPrimary, font, TextHorizontalAlignment.Left,
                new float2(0f, 0f), new float2(0.68f, 1f), new float2(14f, 0f), float2.Zero);
            Text? detail = null;
            if (!string.IsNullOrEmpty(choice.Detail.Resolve()))
                detail = AddChoiceLabel(row, choice.Detail, 14f, DetailColor(selected), font, TextHorizontalAlignment.Right,
                    new float2(0.68f, 0f), new float2(1f, 1f), float2.Zero, new float2(-14f, 0f));
            _relay.ChoiceDetails.Add(detail);
        }

        // the scroller puts its content in its own chunk and a chunk draws in its own levels band
        // at 0 every row draws under this panel at level 2 and a long list shows empty
        foreach (var chunk in host.GetComponentsInChildren<DrawBatchRoot>(false))
            chunk.OverlayLevel = 3;
    }

    // dim grey vanishes on the accent of a picked row
    private static color DetailColor(bool selected) => selected ? DashTheme.OnAccent : TextDim;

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
            {
                var panel = panels[i];
                if (panel == null || panel.IsDestroyed)
                    continue;
                panel.Tint.Value = i == index ? AccentFill : NeutralFill;
            }
        }

        var details = _relay?.ChoiceDetails;
        if (details != null)
        {
            for (int i = 0; i < details.Count; i++)
            {
                var detail = details[i];
                if (detail != null && !detail.IsDestroyed)
                    detail.Color.Value = DetailColor(i == index);
            }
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

        var builder = new UIBuilder(host);
        builder.Font(font)
            .TextColor(TextPrimary)
            .ForegroundColor(AccentFill)
            .BackgroundColor(FieldFill);
        var input = builder.TextInput(request.PromptInitial, request.PromptPlaceholder.Resolve());
        Fill(input.Slot.GetComponent<RectTransform>()!);
        input.SetSubmitAction(_relay!.OnPromptSubmitted);
        _relay.PromptInput = input;
        _promptInput = input;

        input.Focus();
    }

    private void BuildButtons(Slot panel, ModalRequest request, IAssetProvider<FontSet>? font,
        IAssetProvider<TextureAsset>? rounded)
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
            var fill = FillFor(option.Style);
            var background = RoundedPanel(cell, fill, PanelBorder, rounded);

            var button = cell.AttachComponent<Button>();
            // Button only auto-binds plain Images, bordered fills need an explicit driver
            var driver = button.AddStateTint(background.Tint, fill, TintBlend.Replace);
            driver.HoverColor.Value = option.Style switch
            {
                ModalOptionStyle.Accent => DashTheme.AccentHover,
                ModalOptionStyle.Destructive => DashTheme.NegativeHover,
                _ => DashTheme.SurfaceHover,
            };
            driver.PushedColor.Value = option.Style switch
            {
                ModalOptionStyle.Accent => DashTheme.AccentPressed,
                ModalOptionStyle.Destructive => color.Lerp(DestructiveFill, color.Black, 0.15f),
                _ => DashTheme.SurfacePressed,
            };
            // an answer that can't be pressed yet has to look it, a live looking dead button gets clicked again and
            // again and the click that finally lands is followed by more on whatever card comes next - xlinka
            driver.DisabledColor.Value = color.Lerp(fill, PanelFill, 0.6f);
            driver.Apply();
            button.SetAction(_relay!.OnOptionPressed);
            _relay.Options.Add(button);

            var label = AddFillLabel(cell, option.Label, OptionTextSize, TextPrimary, font);
            label.AutoSizeHorizontal.Value = true;
            label.AutoSizeFloor.Value = 12f;
            var ink = button.AddStateTint(label.Color, TextPrimary, TintBlend.Replace);
            ink.HoverColor.Value = TextPrimary;
            ink.PushedColor.Value = TextPrimary;
            ink.DisabledColor.Value = DashTheme.TextMuted;
            ink.Apply();
        }
    }

    private const float OptionTextSize = 18f;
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
        return System.Math.Min(System.Math.Max(PanelWidth, row), System.Math.Max(PanelWidth, AvailableSize.x - 32f));
    }

    private static color FillFor(ModalOptionStyle style) => style switch
    {
        ModalOptionStyle.Accent => AccentFill,
        ModalOptionStyle.Destructive => DestructiveFill,
        _ => NeutralFill,
    };

    private float MeasureHeight(ModalRequest request)
    {
        if (request.SearchChoices)
            return SearchableChromeHeight(request) + SearchableListHeight(request);
        float height = SidePadding * 2f + TitleHeight + MessageHeight + request.ExtraMessageHeight + ButtonsHeight + RowSpacing * 2f;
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

    private static BorderedImage RoundedPanel(Slot slot, color fill, color border, IAssetProvider<TextureAsset>? rounded)
    {
        var image = slot.GetComponent<BorderedImage>() ?? slot.AttachComponent<BorderedImage>();
        image.Tint.Value = fill;
        image.BorderTint.Value = border;
        if (rounded != null)
        {
            image.Texture.Target = rounded;
            image.NineSlice.Value = true;
            image.Borders.Value = new float4(CornerRadius, CornerRadius, CornerRadius, CornerRadius);
        }
        return image;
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

    private void MarkDirty() => Slot?.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
}
