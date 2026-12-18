// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

public abstract class ImportPanel : Component, IPaneScrolls
{
    public const int GridItemsPerRow = 2;
    public const float GridItemSpacing = 10f;
    public const float GridPadding = 12f;
    public const float ButtonHeight = 56f;
    public const float HeaderRowHeight = 44f;

    public static readonly color BackColor = DashTheme.Surface;
    public static readonly color SectionTitleColor = DashTheme.Text;
    public static readonly color BorderColor = DashTheme.Outline;
    public static readonly color ButtonFill = DashTheme.Surface;
    public static readonly color ButtonText = DashTheme.Text;

    // Semibold is the tool-panel default, callers can override the URL. each dialog owns its provider in its own
    // world so font refs never cross worlds -xlinka
    public static System.Uri? DefaultFontUrl { get; set; } = DashTheme.FontSemibold;

    // startup URL is null without the dash, headless or template spawn, and text with no font renders fucking NOTHING
    // borrow the URL not the provider, no ref into another slot so a dialog can outlive its source -xlinka
    public static Uri? ResolveFontUrl(World? world)
    {
        if (DefaultFontUrl != null)
            return DefaultFontUrl;

        var provider = world?.RootSlot?.GetComponentInChildren<FontProvider>();
        var url = provider?.URL?.Value;
        return url;
    }

    public readonly List<string> Paths = new();

    // world the result spawns in. the dialog is shared with importer-only controls. set by ImportDispatcher before
    // OnStart, importers machine only -xlinka
    public World? TargetWorld { get; set; }

    public readonly SyncRef<User> ImportingUser = new();

    // attached on this machine. one that came from another machine only shows what its maker built
    private bool _attachedHere;
    private PanelShell? _panel;
    private WizardSheet? _wizard;
    private FontProvider? _fontProvider;

    protected World ResolveTargetWorld() => TargetWorld ?? World;

    protected virtual float2 CanvasSize => new float2(460f, 520f);
    protected virtual LocaleText TitleText => ImportLocale.Title;

    // panel height in world metres. canvas px are scaled by PhysicalHeight / CanvasSize.y so the panel stays
    // arm's-length however many rows the wizard needs -xlinka
    protected virtual float PhysicalHeight => 0.5f;

    protected bool CanInteract => IsExecutionAllowed && MayUse(ImportingUser, World);

    public PanelShell? Panel => _panel;
    public WizardSheet? Wizard => _wizard;

    PaneScrollWatch IPaneScrolls.Scrolls => _scrolls;
    private readonly PaneScrollWatch _scrolls = new();

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _scrolls.Tick();
    }

    public void SetLocalUserAsImporting()
    {
        if (!ImportingUser.Value.IsNull)
            throw new InvalidOperationException("This dialog has its importer already");
        ImportingUser.Target = World.LocalUser;
    }

    public override void OnAttach()
    {
        base.OnAttach();
        _attachedHere = true;
    }

    // a restored or duplicated dialog builds afresh, inherited buttons lead nowhere
    public override void OnStart()
    {
        base.OnStart();
        if (_attachedHere || IsMintedHere)
        {
            if (!_attachedHere || ImportingUser.Value.IsNull)
                ImportingUser.Target = World.LocalUser;
            EnsureBuilt(copied: !_attachedHere);
        }
    }

    public override void OnUserLeft(User user) => TakeDownForLeaver(this, ImportingUser, user);

    // missing or unresolved ownership never grants access to local files
    internal static bool MayUse(SyncRef<User> importer, World? world)
        => importer.Target is { } user && ReferenceEquals(user, world?.LocalUser);

    internal static void TakeDownForLeaver(Component dialog, SyncRef<User> importer, User leaver)
    {
        if (dialog.World is not { IsAuthority: true } world || leaver == null || importer.Value.IsNull
            || importer.Value != leaver.ReferenceID || dialog.Slot is not { IsDestroyed: false } slot)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
            slot.Destroy();
    }

    // recheck at every action, the right can go while the dialog is up
    // a host-refused import only appears on the importers machine -xlinka
    public static string? SpawnRefusal(World? world) => SpawnRefusalLine(world)?.Resolve();

    public static LocaleText? SpawnRefusalLine(World? world)
    {
        if (world == null)
            return ImportLocale.NoWorld;
        if (!world.AllowsItemSpawning
            || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
            return ImportLocale.NoSpawning;
        return null;
    }

    internal static void ClaimCanvas(Slot? inside, SyncRef<User> importer)
    {
        var canvas = inside?.GetComponentInParents<Helio.UI.Canvas>();
        if (canvas != null && importer.Target is { } user)
        {
            using (CanvasUpkeep(canvas))
                canvas.Exclusive.Target = user;
        }
    }

    internal static void ReleaseClaim(Slot? inside)
    {
        if (inside?.GetComponentInParents<Helio.UI.Canvas>() is { } canvas)
        {
            using (CanvasUpkeep(canvas))
                canvas.Exclusive.Target = null!;
        }
    }

    // the claim comes and goes in the panels own steps, often after a wait, so it runs as the canvas keeping itself.
    // a panel the world made would be refused in a frozen world otherwise, a persons own panel is judged as before
    private static Lumora.Warden.PermissionEngine.OwnUpkeepScope CanvasUpkeep(Helio.UI.Canvas canvas)
        => canvas.World?.DataModelPermissions is { } gate ? gate.EnterOwnUpkeep(canvas) : default;

    private void EnsureBuilt(bool copied)
    {
        if (_panel != null) return;

        // canvas->world scale so the panel is PhysicalHeight metres tall whatever the canvas px height
        // without it 1 canvas px = 1 world unit and the panel fills the bloody view -xlinka
        var canvasScale = CanvasSize.y > 0f ? PhysicalHeight / CanvasSize.y : 0.001f;
        Slot.LocalScale.Value = new float3(canvasScale, canvasScale, canvasScale);

        _panel = Slot.GetComponent<PanelShell>() ?? Slot.AttachComponent<PanelShell>();
        _panel.SetTitle(TitleText);
        _panel.Size.Value = CanvasSize;
        _panel.BackgroundColor.Value = DashTheme.Panel;
        if (copied)
        {
            Slot.FindChild("DialogFont", recursive: false)?.Destroy();
            Slot.FindChild(PaneIcons.HolderName, recursive: false)?.Destroy();
            _panel.ClearContent();
        }

        // per-dialog FontProvider in this dialogs own world cos PanelShell.Font.Target cant cross worlds, SyncRef
        // rejects it even with the userspace overlay, ffs -xlinka
        var fontUrl = ResolveFontUrl(World);
        if (fontUrl != null)
        {
            var fontSlot = Slot.AddSlot("DialogFont");
            _fontProvider = fontSlot.AttachComponent<FontProvider>();
            _fontProvider.URL.Value = fontUrl;
            _fontProvider.FallbackURLs.Add(DashTheme.FontRegular);
            _panel.Font.Target = _fontProvider;
        }

        var wizardHost = _panel.ContentSlot!.AddSlot("Wizard");
        var rect = wizardHost.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;

        _wizard = wizardHost.AttachComponent<WizardSheet>();
        _wizard.CanvasSize.Value = CanvasSize;
        ClaimCanvas(wizardHost, ImportingUser);
        var refusal = SpawnRefusalLine(ResolveTargetWorld());
        _wizard.OpenRoot(WithFont(refusal is { } line ? ui => BuildRefusal(ui, line) : OpenRoot));
    }

    protected bool RefuseSpawn()
    {
        if (SpawnRefusalLine(ResolveTargetWorld()) is not { } refusal)
            return false;
        Logger.Warn($"{GetType().Name}: {LocaleManager.ResolveEnglish(in refusal)} {Paths.Count} file(s) not imported.");
        OpenPage(ui => BuildRefusal(ui, refusal));
        return true;
    }

    private void BuildRefusal(UIBuilder ui, LocaleText refusal)
    {
        ReleaseClaim(Panel?.ContentSlot);
        var body = SetupSection(ui, ImportLocale.CantImportHere, backButton: false);
        body.PushStyle().FlexibleHeight(1f);
        var msg = body.Text(refusal, 14f, ButtonText);
        msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        msg.WordWrap.Value = true;
        body.PopStyle();

        SetupGrid(body);
        GridButton(body, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    protected abstract void OpenRoot(UIBuilder ui);

    // each dialog keeps a provider in its own world, see EnsureBuilt, cross-world AssetRef gets rejected -xlinka
    protected Action<UIBuilder> WithFont(Action<UIBuilder> build)
    {
        return ui =>
        {
            if (_fontProvider != null) ui.Font(_fontProvider);
            ui.FontSize(DashTheme.FontBody).BackgroundColor(ButtonFill).TextColor(ButtonText);
            build(ui);
        };
    }

    // opens a wizard page with the default font/style. subclasses call this not `Wizard?.Open(menu)` -xlinka
    protected void OpenPage(Action<UIBuilder> build)
    {
        _wizard?.Open(WithFont(build));
    }

    // VerticalLayout on the page slot itself, ui.VerticalLayout() adds a child with the default 100x100 rect, ffs -xlinka
    protected UIBuilder SetupSection(UIBuilder ui, LocaleText title, bool backButton = true)
    {
        var page = ui.Root;
        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = 8f;
        vLayout.PaddingLeft.Value = GridPadding;
        vLayout.PaddingRight.Value = GridPadding;
        vLayout.PaddingTop.Value = GridPadding;
        vLayout.PaddingBottom.Value = GridPadding;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        if (backButton)
        {
            var headerRow = page.AddSlot("BackRow");
            headerRow.AttachComponent<RectTransform>();
            var hLE = headerRow.AttachComponent<LayoutElement>();
            hLE.MinHeight.Value = HeaderRowHeight;
            hLE.PreferredHeight.Value = HeaderRowHeight;
            var hLayout = headerRow.AttachComponent<HorizontalLayout>();
            hLayout.Spacing.Value = 8f;
            hLayout.StretchWidth.Value = false;
            hLayout.StretchHeight.Value = true;

            AddBackButton(headerRow);

            var promptSlot = headerRow.AddSlot("Prompt");
            promptSlot.AttachComponent<RectTransform>();
            var pLE = promptSlot.AttachComponent<LayoutElement>();
            pLE.FlexibleWidth.Value = 1f;
            pLE.MinHeight.Value = HeaderRowHeight;
            pLE.PreferredHeight.Value = HeaderRowHeight;
            var pBuilder = new UIBuilder(promptSlot);
            if (_fontProvider != null) pBuilder.Font(_fontProvider);
            var pText = pBuilder.Text(title, 16f, SectionTitleColor);
            pText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            pText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            FillRect(pText.RectTransform!);
        }
        else
        {
            var promptRow = page.AddSlot("Prompt");
            promptRow.AttachComponent<RectTransform>();
            var pLE = promptRow.AttachComponent<LayoutElement>();
            pLE.MinHeight.Value = HeaderRowHeight;
            pLE.PreferredHeight.Value = HeaderRowHeight;
            var pBuilder = new UIBuilder(promptRow);
            if (_fontProvider != null) pBuilder.Font(_fontProvider);
            var pText = pBuilder.Text(title, 16f, SectionTitleColor);
            pText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            pText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            FillRect(pText.RectTransform!);
        }

        var body = page.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        var bLE = body.AttachComponent<LayoutElement>();
        bLE.FlexibleHeight.Value = 1f;
        bLE.MinHeight.Value = 200f;

        // Body needs a layout controller, the pages VerticalLayout stops here and a fresh rect is a centred 100x100 box -xlinka
        var bodyLayout = body.AttachComponent<VerticalLayout>();
        bodyLayout.Spacing.Value = GridItemSpacing;
        bodyLayout.PaddingTop.Value = 4f;
        bodyLayout.PaddingBottom.Value = 4f;
        bodyLayout.StretchWidth.Value = true;
        bodyLayout.StretchHeight.Value = false;

        var bodyBuilder = new UIBuilder(body);
        if (_fontProvider != null) bodyBuilder.Font(_fontProvider);
        bodyBuilder.FontSize(DashTheme.FontBody).BackgroundColor(ButtonFill).TextColor(ButtonText);
        return bodyBuilder;
    }

    // Current is the builders last label/spacer, Root is the body container. Current here puts the whole grid INSIDE
    // that labels default rect and collapses its buttons, lovely
    protected void SetupGrid(UIBuilder ui)
    {
        var row = ui.Root.AddSlot("Buttons");
        row.AttachComponent<RectTransform>();

        _gridRowElement = row.AttachComponent<LayoutElement>();
        _gridRowElement.AllowZero.Value = true;
        _gridRowElement.FlexibleHeight.Value = 0f;
        _gridButtonCount = 0;
        _buttonGrid = row.AttachComponent<GridLayout>();
        _buttonGrid.Spacing.Value = GridItemSpacing;
        GrowGridRow();

        ui.DescendInto(row);
    }

    private LayoutElement? _gridRowElement;
    private GridLayout? _buttonGrid;
    private int _gridButtonCount;

    private void GrowGridRow()
    {
        if (_gridRowElement == null)
            return;

        int columns = System.Math.Clamp(_gridButtonCount, 1, GridItemsPerRow);
        if (_buttonGrid != null) _buttonGrid.Columns.Value = columns;
        int rows = System.Math.Max(1, (_gridButtonCount + columns - 1) / columns);
        float height = rows * ButtonHeight + (rows - 1) * GridItemSpacing;
        _gridRowElement.MinHeight.Value = height;
        _gridRowElement.PreferredHeight.Value = height;
    }

    protected void TextureSizeButton(UIBuilder ui, Sync<int> size, Action<UIBuilder> returnPage)
    {
        var shown = size.Value > 0 ? $"{size.Value} px" : "Import.TextureSize.Original".AsLocale("Original").Resolve();
        ActionButton(ui, LocaleText.Keyed("Import.TextureSize.Current", "Max texture size: {0}", shown), () =>
        {
            if (!CanInteract) return;
            OpenPage(page =>
            {
                var body = SetupSection(page, "Import.TextureSize.Title".AsLocale("Texture size"));
                var hint = body.Text("Import.TextureSize.Hint".AsLocale("Shrink stored source images on import. Keeps aspect ratio and leaves smaller images unchanged."), 16f, DashTheme.Text);
                hint.WordWrap.Value = true;
                SetupGrid(body);
                foreach (int cap in new[] { -1, 256, 512, 1024, 2048, 4096, 8192 })
                    GridButton(body, cap < 0 ? "Import.TextureSize.Original".AsLocale("Original") : $"{cap} px", () =>
                    {
                        size.Value = cap;
                        OpenPage(returnPage);
                    }, primary: size.Value == cap);
            });
        }, icon: "image");
    }

    protected void GridButton(UIBuilder ui, LocaleText label, Action onClick, color? tint = null, bool primary = false, string? icon = null)
    {
        _gridButtonCount++;
        GrowGridRow();

        ActionButton(ui, label, () => { if (CanInteract) onClick(); }, tint, primary, icon);
    }

    internal static Button ActionButton(UIBuilder ui, LocaleText label, Action onClick, color? tint = null, bool primary = false, string? icon = null)
        => ActionButton(ui, label, onClick, out _, tint, primary, icon);

    // with an icon the words sit left of a fixed icon column so stacked buttons line up, without one they centre
    internal static Button ActionButton(UIBuilder ui, LocaleText label, Action onClick, out StateTint driver,
        color? tint = null, bool primary = false, string? icon = null)
    {
        var slot = ui.Next(label.Args == null ? label.Fallback ?? string.Empty : LocaleManager.ResolveEnglish(in label));
        var le = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        le.AllowZero.Value = true;
        le.MinHeight.Value = ButtonHeight;
        le.PreferredHeight.Value = ButtonHeight;
        le.FlexibleHeight.Value = 0f;

        var bg = slot.AttachComponent<RoundedPanel>();
        var fill = primary ? DashTheme.Accent : tint ?? ButtonFill;
        bg.Color.Value = fill;
        bg.OutlineColor.Value = primary ? color.Transparent : DashTheme.Outline;
        bg.OutlineThickness.Value = primary ? 0f : DashTheme.OutlineWidth;
        bg.CornerRadius.Value = DashTheme.RadiusControl;

        var ink = primary ? DashTheme.OnAccent : ButtonText;
        var window = icon != null ? PaneIcons.WindowOf(slot) : null;
        var labelBuilder = new UIBuilder(slot).SetStyle(ui.Style);
        var text = labelBuilder.Text(label, DashTheme.FontBody, ink);
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = true;
        if (window != null)
        {
            PaneIcons.Glyph(slot, PaneIcons.Provider(window, icon!), primary ? ink : DashTheme.TextDim);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            FillRect(text.RectTransform!, PaneIcons.Inset + PaneIcons.Size + PaneIcons.Gap, 12f, 8f, 8f);
        }
        else
        {
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            FillRect(text.RectTransform!, 12f, 12f, 8f, 8f);
        }

        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => onClick();
        driver = StyleButton(button, bg, fill, primary);
        return button;
    }

    private static StateTint StyleButton(Button button, RoundedPanel panel, color fill, bool primary = false)
    {
        var driver = button.AddStateTint(panel.Color, fill, TintBlend.Replace);
        driver.HoverColor.Value = primary ? DashTheme.AccentHover : DashTheme.SurfaceHover;
        driver.PushedColor.Value = primary ? DashTheme.AccentPressed : DashTheme.SurfacePressed;
        driver.DisabledColor.Value = DashTheme.Field;
        return driver;
    }

    // the scrolling content owns its layout, the caller keeps its body builder for fixed actions
    internal static UIBuilder ScrollContent(UIBuilder ui) => ScrollContent(ui, out _);

    // rows keep clear of the slim bar so it never sits over a button
    internal static UIBuilder ScrollContent(UIBuilder ui, out DashScrollbar bar)
    {
        ui.PushStyle().MinHeight(0f).PreferredHeight(0f).FlexibleHeight(1f);
        var scroll = ui.ScrollRect(out var content, background: color.Transparent);
        scroll.RowsActOnRelease.Value = true;
        ui.PopStyle();
        var viewport = scroll.Slot.GetComponent<LayoutElement>();
        if (viewport != null) viewport.AllowZero.Value = true;
        var layout = content.Slot.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 6f;
        layout.PaddingTop.Value = 4f;
        layout.PaddingBottom.Value = 4f;
        layout.PaddingRight.Value = ScrollRoom;
        layout.StretchHeight.Value = false;
        bar = DashScrollbar.OnRightEdge(scroll.Slot, -6f, 4f, 4f);
        var viewportRect = scroll.Slot.GetComponent<RectTransform>()!;
        bar.Bind(scroll, viewportRect, content);
        PaneIcons.ScrollsOf(scroll.Slot)?.Add(bar, viewportRect, content);
        return new UIBuilder(content.Slot).SetStyle(ui.Style);
    }

    private const float ScrollRoom = 10f;

    protected void ShowUnsupported(LocaleText message)
    {
        ReleaseClaim(Panel?.ContentSlot);
        OpenPage(ui =>
        {
            var body = SetupSection(ui, ImportLocale.NotSupported, backButton: false);
            body.PushStyle().FlexibleHeight(1f);
            var msg = body.Text(message, 14f, ButtonText);
            msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            msg.WordWrap.Value = true;
            body.PopStyle();

            SetupGrid(body);
            GridButton(body, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
        });
    }

    private void AddBackButton(Slot parent)
    {
        var slot = parent.AddSlot("Back");
        slot.AttachComponent<RectTransform>();
        var le = slot.AttachComponent<LayoutElement>();
        le.MinWidth.Value = BackWidth;
        le.PreferredWidth.Value = BackWidth;
        le.FlexibleWidth.Value = 0f;

        var bg = slot.AttachComponent<RoundedPanel>();
        bg.Color.Value = BackColor;
        bg.OutlineColor.Value = BorderColor;
        bg.OutlineThickness.Value = DashTheme.OutlineWidth;
        bg.CornerRadius.Value = DashTheme.RadiusControl;

        PaneIcons.Glyph(slot, PaneIcons.Provider(Slot, "back"), DashTheme.TextDim, 10f, 18f);
        var b = new UIBuilder(slot);
        if (_fontProvider != null) b.Font(_fontProvider);
        var t = b.Text(ImportLocale.Back, DashTheme.FontBody, ButtonText);
        t.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        t.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        t.AutoSizeHorizontal.Value = true;
        t.AutoSizeFloor.Value = 12f;
        FillRect(t.RectTransform!, 34f, 8f);

        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => { if (CanInteract) _wizard?.Return(); };
        StyleButton(button, bg, BackColor);
    }

    // room for the arrow and Zurück
    private const float BackWidth = 104f;

    private static void FillRect(RectTransform rect, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(left, bottom);
        rect.OffsetMax.Value = new float2(-right, -top);
    }

    private static readonly LocaleText BringingRaw = "Files.Dialog.Bringing".AsLocale("Bringing it in…");
    private static readonly LocaleText RawProblemTitle = "Files.Dialog.ProblemTitle".AsLocale("Can't bring that in");
    private static readonly LocaleText RawClose = "Files.Dialog.Close".AsLocale("Close");

    // set once the files are on their way as cards, a dialog still reading them mustnt reopen a convert page
    protected bool TakingRaw { get; private set; }

    // each file becomes a card with its bytes in the asset store, the window stays up while a big one copies and the
    // world stays live, closing it stops what hasnt started
    public void AsRawFile()
    {
        if (TakingRaw || !CanInteract || RefuseSpawn()) return;
        TakingRaw = true;
        var files = new List<string>(Paths);
        int rowSize = (int)MathF.Max(1f, MathF.Ceiling(MathF.Sqrt(files.Count)));
        var basePos = Slot.GlobalPosition;
        var baseRot = Slot.GlobalRotation;
        var target = ResolveTargetWorld();

        OpenPage(ui => SetupSection(ui, BringingRaw, backButton: false));
        StartTask(async () =>
        {
            int index = 0;
            LocaleText? problem = null;
            foreach (var file in files)
            {
                var offset = ImportDispatcher.GridOffset(ref index, rowSize) * 0.4f;
                problem = await ImportDispatcher.BringInRawAsync(file, target, basePos + baseRot * offset, baseRot) ?? problem;
            }
            await WorldContext.ToWorld();
            if (problem is not { } shown)
            {
                Slot.Destroy();
                return;
            }
            ReleaseClaim(Panel?.ContentSlot);
            OpenPage(ui =>
            {
                var body = SetupSection(ui, RawProblemTitle, backButton: false);
                body.PushStyle().FlexibleHeight(1f);
                var msg = body.Text(shown, 14f, ButtonText);
                msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
                msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
                msg.WordWrap.Value = true;
                body.PopStyle();
                SetupGrid(body);
                ActionButton(body, RawClose, () => Slot.Destroy(), icon: "close");
            });
        });
    }
}
