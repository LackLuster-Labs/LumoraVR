// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// nothing is written before Continue
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class UiModePanel : Component
{
    public const int ContinueIndex = 0;
    private const float Gap = 16f;
    private const float TurnHintHeight = 42f;
    private const float TurnSectionHeight = Gap + SetupChoices.RowHeight + TurnHintHeight;
    public const float Height = 236f + TurnSectionHeight;
    private const float PreviewHeight = 100f;
    private const float Inset = 12f;
    private const float CheckSize = 22f;

    public static readonly LocaleText Title = "Quick.Mode.Title".AsLocale("Menu and turning");
    public static readonly LocaleText Message = "Quick.Mode.Message".AsLocale("Choose a menu and how you turn in VR. You can change both in Settings.");
    public static readonly LocaleText SimpleName = "Quick.Mode.Simple".AsLocale("Simple");
    public static readonly LocaleText SimpleHint = "Quick.Mode.Simple.Hint".AsLocale("One small menu with worlds, avatars, friends, groups and your settings. Best if you are new here.");
    public static readonly LocaleText AdvancedName = "Quick.Mode.Advanced".AsLocale("Advanced");
    // as long as the simple card's, the two cards' pictures and names then line up when both are centred
    public static readonly LocaleText AdvancedHint = "Quick.Mode.Advanced.Hint".AsLocale("The full dashboard, with app windows, widgets and every building tool. Best if you build or script.");
    public static readonly LocaleText Continue = "Quick.Mode.Continue".AsLocale("Continue");

    public sealed class Choice
    {
        public EngineSettings.InterfaceMode Mode = EngineSettings.InterfaceMode.Simple;
        public EngineSettings.TurnStyle Turn = EngineSettings.TurnMode;
    }

    private sealed class Card
    {
        public EngineSettings.InterfaceMode Mode;
        public Slot Slot = null!;
        public RoundedPanel Panel = null!;
        public Slot Check = null!;
        public RoundedPanel CheckPlate = null!;
        public Image CheckGlyph = null!;
        public Slot Preview = null!;
        public bool Hovered;
    }

    private Choice _choice = new();
    private Card? _simple;
    private Card? _advanced;

    public Choice Current => _choice;
    public Slot? SimpleSlot => _simple?.Slot;
    public Slot? AdvancedSlot => _advanced?.Slot;

    // done runs after the pick is written, index < 0 = closed unanswered
    public static ModalRequest? Open(Slot? context, Action<ModalResult>? done = null)
    {
        var host = ModalHost.For(context);
        if (host == null)
            return null;
        var choice = new Choice();
        var request = new ModalRequest
        {
            Title = Title,
            Message = Message,
            Invoker = context,
            DismissOnScrim = false,
            StaysUntilChosen = true,
            CancelIndex = -1,
            BodyHeight = Height,
            BuildBody = (body, modal) => body.AttachComponent<UiModePanel>().Setup(choice),
        };
        request.AddOption(Continue, ModalOptionStyle.Accent);
        request.Completed = result =>
        {
            if (result.Index == ContinueIndex)
            {
                EngineSettings.ApplyBatch(() =>
                {
                    EngineSettings.TurnMode = choice.Turn;
                    EngineSettings.UiMode = choice.Mode;
                    EngineSettings.UiModeDue = false;
                });
            }
            done?.Invoke(result);
        };
        return host.Open(request) ? request : null;
    }

    private void Setup(Choice choice)
    {
        _choice = choice;
        var dash = Dashboard.Of(Slot);
        var semibold = dash?.FontSemibold.Target ?? dash?.Font.Target;
        var bold = dash?.FontBold.Target ?? semibold;
        var font = dash?.Font.Target ?? semibold;
        _simple = BuildCard("Simple", EngineSettings.InterfaceMode.Simple, float2.Zero, new float2(0.5f, 1f), new float2(0f, TurnSectionHeight),
            new float2(-Gap * 0.5f, 0f), bold, font, SimpleName, SimpleHint, dash);
        _advanced = BuildCard("Advanced", EngineSettings.InterfaceMode.Advanced, new float2(0.5f, 0f), float2.One, new float2(Gap * 0.5f, TurnSectionHeight),
            float2.Zero, bold, font, AdvancedName, AdvancedHint, dash);
        DrawSimple(_simple.Preview);
        DrawAdvanced(_advanced.Preview);
        BuildTurning(new SettingsFonts { Regular = font, Semibold = semibold, Bold = bold });
        Paint();
    }

    private void BuildTurning(SettingsFonts fonts)
    {
        var row = SettingsUI.Child(Slot, "Turning", float2.Zero, new float2(1f, 0f),
            new float2(0f, TurnHintHeight), new float2(0f, TurnHintHeight + SetupChoices.RowHeight));
        var hint = SettingsUI.Label(Slot, "TurnHint", fonts.Body, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, TurnHintHeight));
        hint.WordWrap.Value = true;
        hint.Ellipsis.Value = false;

        string[] labels = { "Quick.Turn.Snap".AsLocale("Snap").Resolve(), "Quick.Turn.Smooth".AsLocale("Smooth").Resolve() };
        SetupChoices.Build(row, fonts, "Settings.Movement.TurnStyle".AsLocale("Turn Style"), labels,
            _choice.Turn == EngineSettings.TurnStyle.Smooth ? 1 : 0, index =>
            {
                _choice.Turn = index == 0 ? EngineSettings.TurnStyle.Snap : EngineSettings.TurnStyle.Smooth;
                ShowHint();
            });
        ShowHint();

        void ShowHint()
        {
            LocaleTextRegistry.Bind(hint, _choice.Turn == EngineSettings.TurnStyle.Snap
                ? "Quick.Turn.Snap.Hint".AsLocale("Flick the stick to turn {0}° at a time.", EngineSettings.SnapTurnAngle.ToString("0"))
                : "Quick.Turn.Smooth.Hint".AsLocale("Hold the stick to keep turning. Push it farther to turn faster."));
        }
    }

    private Card BuildCard(string name, EngineSettings.InterfaceMode mode, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin,
        in float2 offsetMax, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? bold,
        Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, in LocaleText title, in LocaleText hint, Dashboard? dash)
    {
        // no chunk of its own, a plain one would sit under the dialog it is in and only its words would show
        var slot = SettingsUI.Child(Slot, name, anchorMin, anchorMax, offsetMin, offsetMax);
        var card = new Card { Mode = mode, Slot = slot };
        card.Panel = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusCard);
        var lines = QuickCentre.Column(slot, "Lines", 8f, Inset, Inset);
        card.Preview = QuickCentre.Box(lines, "Preview", 0f, PreviewHeight);
        var titleRow = QuickCentre.Strip(lines, "TitleRow", 6f, Helio.UI.Layout.MainAxisAlignment.SpaceBetween);
        var label = QuickCentre.Word(titleRow, "Title", bold, DashTheme.FontHeading + 1f, DashTheme.Text, TextHorizontalAlignment.Left);
        LocaleTextRegistry.Bind(label, title);
        // stays in the row when not picked, only unpainted, so the name keeps its place
        card.Check = QuickCentre.Box(titleRow, "Check", CheckSize, CheckSize);
        card.CheckPlate = SettingsUI.Panel(card.Check, DashTheme.Accent, color.Transparent, CheckSize * 0.5f);
        var glyph = SettingsUI.Child(card.Check, "Glyph", float2.Zero, float2.One, new float2(5f, 5f), new float2(-5f, -5f));
        var image = glyph.AttachComponent<Image>();
        if (dash != null)
            image.Texture.Target = dash.IconProvider("check");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.OnAccent;
        card.CheckGlyph = image;

        var hintSlot = lines.AddSlot("Hint");
        hintSlot.AttachComponent<RectTransform>();
        var text = hintSlot.AttachComponent<Text>();
        text.Font.Target = font!;
        text.Size.Value = DashTheme.FontSmall;
        text.Color.Value = DashTheme.TextDim;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        LocaleTextRegistry.Bind(text, hint);
        text.HitTarget.Value = false;

        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        button.Clicked += (_, _) => Pick(mode);
        button.HoverEntered += _ => { card.Hovered = true; Paint(); };
        button.HoverExited += _ => { card.Hovered = false; Paint(); };
        return card;
    }

    public void Pick(EngineSettings.InterfaceMode mode)
    {
        _choice.Mode = mode;
        Paint();
    }

    private void Paint()
    {
        PaintCard(_simple);
        PaintCard(_advanced);
    }

    private void PaintCard(Card? card)
    {
        if (card == null || card.Panel.IsDestroyed)
            return;
        bool on = _choice.Mode == card.Mode;
        SettingsUI.SetPaint(card.Panel, on ? DashTheme.AccentSoft : card.Hovered ? DashTheme.SurfaceHover : DashTheme.Surface,
            on ? DashTheme.Accent : DashTheme.Outline, on ? 2f : DashTheme.OutlineWidth);
        SettingsUI.SetFill(card.CheckPlate, on ? DashTheme.Accent : color.Transparent);
        SettingsUI.SetTint(card.CheckGlyph, on ? DashTheme.OnAccent : color.Transparent);
    }

    private static void Box(Slot parent, string name, in float2 min, in float2 max, in color fill, float radius)
    {
        var slot = SettingsUI.Child(parent, name, min, max, float2.Zero, float2.Zero);
        SettingsUI.Panel(slot, fill, color.Transparent, radius);
    }

    private static void DrawSimple(Slot area)
    {
        SettingsUI.Panel(area, DashTheme.Field, color.Transparent, DashTheme.RadiusControl);
        var panel = SettingsUI.Child(area, "Menu", new float2(0.22f, 0.08f), new float2(0.78f, 0.92f), float2.Zero, float2.Zero);
        SettingsUI.Panel(panel, DashTheme.Panel, DashTheme.OutlineStrong, 6f);
        Box(panel, "Header", new float2(0.06f, 0.8f), new float2(0.94f, 0.92f), DashTheme.Surface, 3f);
        int[] hues = { ActionColour.Worlds, ActionColour.Avatar, ActionColour.Friends, ActionColour.Inventory };
        for (int i = 0; i < 4; i++)
        {
            float x = 0.06f + i * 0.225f;
            Box(panel, "Tile" + i, new float2(x, 0.5f), new float2(x + 0.19f, 0.72f), ActionColour.Of(hues[i]).WithAlpha(0.55f), 3f);
            Box(panel, "Small" + i, new float2(x, 0.28f), new float2(x + 0.19f, 0.44f), DashTheme.Surface, 3f);
        }
        Box(panel, "Tabs", new float2(0.06f, 0.07f), new float2(0.94f, 0.19f), DashTheme.Surface, 3f);
        Box(panel, "Tab", new float2(0.06f, 0.07f), new float2(0.24f, 0.19f), QuickMenu.HomeHue.WithAlpha(0.6f), 3f);
    }

    private static void DrawAdvanced(Slot area)
    {
        SettingsUI.Panel(area, DashTheme.Field, color.Transparent, DashTheme.RadiusControl);
        Box(area, "Bar", new float2(0.04f, 0.84f), new float2(0.96f, 0.94f), DashTheme.Surface, 3f);
        Box(area, "Dock", new float2(0.04f, 0.1f), new float2(0.1f, 0.78f), DashTheme.Surface, 3f);
        int[] hues = { ActionColour.Worlds, ActionColour.Groups, ActionColour.Friends, ActionColour.Inventory, ActionColour.Session, ActionColour.Settings };
        for (int i = 0; i < hues.Length; i++)
        {
            float y = 0.68f - i * 0.1f;
            Box(area, "Plate" + i, new float2(0.055f, y), new float2(0.085f, y + 0.06f), ActionColour.Of(hues[i]).WithAlpha(0.7f), 2f);
        }
        var back = SettingsUI.Child(area, "WindowBack", new float2(0.16f, 0.24f), new float2(0.62f, 0.78f), float2.Zero, float2.Zero);
        SettingsUI.Panel(back, DashTheme.Panel, DashTheme.OutlineStrong, 4f);
        Box(back, "Title", new float2(0f, 0.84f), new float2(1f, 1f), DashTheme.Surface, 3f);
        var front = SettingsUI.Child(area, "WindowFront", new float2(0.46f, 0.1f), new float2(0.96f, 0.6f), float2.Zero, float2.Zero);
        SettingsUI.Panel(front, DashTheme.Panel, DashTheme.Accent.WithAlpha(0.6f), 4f);
        Box(front, "Title", new float2(0f, 0.82f), new float2(1f, 1f), DashTheme.Surface, 3f);
        Box(area, "Widget", new float2(0.7f, 0.66f), new float2(0.96f, 0.78f), DashTheme.Surface, 3f);
    }
}
