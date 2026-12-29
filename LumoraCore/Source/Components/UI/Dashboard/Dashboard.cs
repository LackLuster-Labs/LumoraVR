// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI.Feedback;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public class Dashboard : UIComponent, IUIDropTarget
{
    public const float Outer = 14f;
    public const float IslandTop = 14f;
    public const float IslandHeight = DashStatusIsland.Height;
    public const float DeskTopGap = 8f;
    public const float DockGap = 12f;
    // right-hand desk widget column. windows can cover it, first run leaves it clear
    public const float GadgetColumnWidth = 304f;
    public const float GadgetColumnGap = 12f;

    private const long DeskOrder = 10L;
    private const long QuickOrder = 15L;
    private const long WindowsOrder = 20L;
    private const long ShellOrder = 30L;
    private const long DialogOrder = 40L;
    // snap guide is dashed so it reads as a preview, not a window
    private const float GuideDash = 14f;
    private const float GuideGap = 9f;
    private const float GuideStroke = 2f;


    public readonly Sync<float2> Size;
    public readonly Sync<string> Title;
    public readonly Sync<string> Version;
    public readonly AssetRef<FontSet> Font;
    public readonly AssetRef<FontSet> FontSemibold;
    public readonly AssetRef<FontSet> FontBold;
    public readonly AssetRef<FontSet> FontMono;

    private readonly List<DashboardScreen> _screens = new();
    private readonly Dictionary<int, RoundedRectTextureProvider> _roundedByRadius = new();
    private readonly Dictionary<string, ImageProvider> _icons = new();

    private bool _built;
    private RectTransform? _rootRect;
    private RoundedRectTextureProvider? _rounded;
    private Canvas? _canvas;
    private Slot? _deskSlot;
    private Slot? _windowsSlot;
    private Slot? _shellSlot;
    private Slot? _iconSlot;
    private StackLayer? _shellLayer;
    private DashWorkspace? _workspace;
    private DashDock? _dock;
    private DashStatusIsland? _island;
    private DashTopBar? _topBar;
    private DashSnapPicker? _snapPicker;
    private UIUnlitMaterial? _backing;
    private DashboardScreen? _desk;
    private DashboardScreen? _lastCurrent;
    private Slot? _guide;
    private readonly List<Slot> _guideDashes = new();
    private float2 _guideDashed;
    private Slot? _tip;
    private Text? _tipText;
    private DashDialog? _dialog;
    private int _lifted;
    private Slot? _quickSlot;
    private QuickMenu? _quick;
    private Image? _veil;
    private bool _simple;
    private PanelSurface? _face;

    public IReadOnlyList<DashboardScreen> Screens => _screens;

    // the screen that gets the keyboard. in the simple menu its that menus own screen, but account dialogs type through the
    // desk
    public DashboardScreen? CurrentScreen
    {
        get
        {
            if (_simple && Quick is { } quick)
                return _topBar?.Account is { DialogOpen: true } ? _desk : quick.KeyTarget ?? _desk;
            return Dialog?.Screen ?? _workspace?.Focused?.Screen ?? _desk;
        }
    }

    public DashboardScreen? DeskScreen => _desk;
    public DashWorkspace? Workspace => _workspace;
    public DashDock? Dock => _dock;
    public DashStatusIsland? Island => _island;
    public DashTopBar? TopBar => _topBar;
    public DashSnapPicker? SnapPicker => _snapPicker;
    public DashDialog? Dialog => _dialog is { IsDestroyed: false } dialog ? dialog : null;
    public Canvas? Canvas => _canvas;
    public Slot? ScreenHostSlot => _windowsSlot;
    public Slot? DeskSlot => _deskSlot;
    public Slot? GuideSlot => _guide;
    public Slot? TipSlot => _tip;
    public RoundedRectTextureProvider? RoundedSprite => _rounded;

    // the quick menu in place of the desk, dock, bar and island
    public bool Simple => _simple;
    public QuickMenu? Quick => _quick is { IsDestroyed: false } quick ? quick : null;
    public event Action<bool>? ModeChanged;

    // depth-writing material shared by every window backing, hides what's under a window
    public UIUnlitMaterial? BackingMaterial => _backing;

    public event Action<DashboardScreen?>? ScreenChanged;

    // own dash, or the one it was popped out of
    // a popped app's canvas is on its own rig, so find its panel through the canvas, not up the tree
    public static Dashboard? Of(Slot? slot)
    {
        if (slot == null)
            return null;
        return slot.GetComponentInParents<Dashboard>() ?? DashWindowPanel.Of(slot)?.Owner
            ?? slot.GetComponentInParents<DashWindowPanel>()?.Owner ?? QuickStand.Of(slot)?.Dash;
    }

    public Dashboard()
    {
        Size = new Sync<float2>(this, new float2(1180f, 720f));
        Title = new Sync<string>(this, "Lumora");
        Version = new Sync<string>(this, BuildInfo.Version == "0.0.0-dev" ? "Lumora development build" : $"Lumora v{BuildInfo.Version}");
        Font = new AssetRef<FontSet>(this);
        FontSemibold = new AssetRef<FontSet>(this);
        FontBold = new AssetRef<FontSet>(this);
        FontMono = new AssetRef<FontSet>(this);
    }

    public override void OnStart()
    {
        base.OnStart();
        EnsureBuilt();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        ApplyRootSize();
        ApplyDeskRect();
    }

    public override void OnDestroy()
    {
        if (_canvas != null)
            _canvas.PressBegan -= OnPressBegan;
        if (_face is { IsDestroyed: false, Canvas: { } lent })
            lent.PressBegan -= OnPressBegan;
        base.OnDestroy();
    }

    // nine-slice corner sprite per theme radius, slicing at another border width cuts the arc and dents the corner.
    // cached per dash
    public RoundedRectTextureProvider RoundedSpriteFor(float radius)
    {
        int r = (int)MathF.Round(radius);
        if (r < 2) r = 2;
        if (r > 32) r = 32;
        if (_roundedByRadius.TryGetValue(r, out var existing) && !existing.IsDestroyed)
            return existing;

        var provider = Slot.AddSlot("Theme" + r).AttachComponent<RoundedRectTextureProvider>();
        provider.Size.Value = r * 4;
        provider.Radius.Value = r;
        _roundedByRadius[r] = provider;
        return provider;
    }

    // one provider per bundled icon per dash, a glyph repeated on every window is one texture
    public ImageProvider IconProvider(string icon)
    {
        if (_icons.TryGetValue(icon, out var cached) && !cached.IsDestroyed)
            return cached;
        _iconSlot ??= Slot.AddSlot("Icons");
        var provider = _iconSlot.AttachComponent<ImageProvider>();
        provider.URL.Value = new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        _icons[icon] = provider;
        return provider;
    }

    // SCREENS

    public T AddScreen<T>(string label, color? activeColor = null, bool showInNav = true, string? icon = null,
        int dockGroup = 0) where T : DashboardScreen, new()
    {
        EnsureBuilt();

        if (typeof(HomeScreen).IsAssignableFrom(typeof(T)))
        {
            var deskSlot = _deskSlot!.AddSlot(label);
            Fill(deskSlot.AttachComponent<RectTransform>());
            var desk = deskSlot.AttachComponent<T>();
            desk.Label.Value = label;
            if (activeColor.HasValue)
                desk.ActiveColor.Value = activeColor.Value;
            _desk = desk;
            _screens.Add(desk);
            desk.ShowScreen();
            return desk;
        }

        var tint = activeColor ?? DashTheme.Accent;
        var window = _workspace!.AddWindow(KeyFor(typeof(T), label), label, icon ?? "workspace", tint, showInNav, dockGroup,
            DefaultSizeFor(typeof(T)), MinSizeFor(typeof(T)));
        window.OpensFilled = OpensFilledFor(typeof(T));
        var slot = window.Body!.AddSlot(label);
        Fill(slot.AttachComponent<RectTransform>());
        var screen = slot.AttachComponent<T>();
        screen.Label.Value = label;
        if (activeColor.HasValue)
            screen.ActiveColor.Value = activeColor.Value;
        window.Attach(screen);
        _screens.Add(screen);
        screen.HideScreen();
        return screen;
    }

    // placeholders key off the label, real screens off the type so a relabel doesn't break it
    private static string KeyFor(Type type, string label)
    {
        if (type != typeof(DashboardScreen))
            return type.Name;
        var sb = new System.Text.StringBuilder();
        foreach (char c in label)
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool OpensFilledFor(Type type)
        => type == typeof(WorldsScreen) || type == typeof(InventoryScreen) || type == typeof(DesktopScreen) || type == typeof(MarketScreen);

    // open size and minimum per app, picked to fit the layout in the dash's 720 unit height. unlisted = workspace default
    private static float2 DefaultSizeFor(Type type)
    {
        if (type == typeof(WorldsScreen)) return new float2(1120f, 640f);
        if (type == typeof(MarketScreen)) return new float2(1120f, 640f);
        if (type == typeof(DesktopScreen)) return new float2(900f, 540f);
        if (type == typeof(SessionScreen)) return new float2(760f, 560f);
        if (type == typeof(SettingsScreen)) return new float2(900f, 600f);
        if (type == typeof(InventoryScreen)) return new float2(960f, 600f);
        if (type == typeof(GroupsScreen)) return new float2(1000f, 620f);
        if (type == typeof(PeopleScreen)) return new float2(1000f, 620f);
        if (type == typeof(ProfileScreen)) return new float2(1160f, 640f);
        if (type == typeof(FileBrowserScreen)) return new float2(800f, 540f);
        if (type == typeof(DebugScreen)) return new float2(880f, 580f);
        if (type == typeof(FeedbackScreen)) return new float2(760f, 640f);
        return new float2(420f, 320f);
    }

    private static float2 MinSizeFor(Type type)
    {
        if (type == typeof(WorldsScreen)) return new float2(680f, 500f);
        if (type == typeof(MarketScreen)) return new float2(680f, 500f);
        if (type == typeof(InventoryScreen)) return new float2(680f, 560f);
        if (type == typeof(SessionScreen)) return new float2(520f, 420f);
        // below this width the list and page stack, the header still needs the height
        if (type == typeof(GroupsScreen)) return new float2(460f, 500f);
        if (type == typeof(PeopleScreen)) return new float2(460f, 500f);
        if (type == typeof(ProfileScreen)) return new float2(640f, 480f);
        if (type == typeof(SettingsScreen)) return new float2(600f, 440f);
        if (type == typeof(DesktopScreen)) return new float2(560f, 400f);
        if (type == typeof(FileBrowserScreen)) return new float2(460f, 400f);
        if (type == typeof(DebugScreen)) return new float2(480f, 360f);
        if (type == typeof(FeedbackScreen)) return new float2(560f, 480f);
        if (type == typeof(DashboardScreen)) return new float2(300f, 200f);
        return new float2(380f, 280f);
    }

    public DashWindow? WindowOf(DashboardScreen? screen) => _workspace?.WindowOf(screen);

    // window opens or comes back from the dock or room and takes the keyboard
    // the desk gets it by having no window in front
    public void SwitchTo(DashboardScreen screen)
    {
        if (_simple && Quick is { } quick)
        {
            quick.Present(screen);
            return;
        }
        if (ReferenceEquals(screen, _desk))
        {
            _workspace?.FocusDesk();
            return;
        }
        var window = WindowOf(screen);
        if (window != null)
            _workspace!.Present(window);
    }

    // fills the whole workspace, like a dash stand in a world shows it
    public void OpenFilled(DashboardScreen screen)
    {
        SwitchTo(screen);
        if (_simple)
            return;
        var window = WindowOf(screen);
        if (window is { IsDialog: false } && window.Snap != DashWindow.WindowSnap.Fill)
            _workspace!.ApplySnap(window, DashWindow.WindowSnap.Fill);
    }

    public void ToggleWidgetEdit() => WidgetPanel.EditMode = !WidgetPanel.EditMode;

    // the canvas only renders when dirty and the parked render rig coming back doesn't dirty it, so re-show on open
    // re-showing also makes screens refresh
    public void ForceRebuild()
    {
        if (_simple && Quick is { } quick)
            quick.Wake();
        else
            _desk?.ShowScreen();
        if (_workspace != null)
        {
            foreach (var window in _workspace.Windows)
            {
                if (window.State == DashWindow.WindowState.Open)
                    window.Screen?.ShowScreen();
            }
        }
        Dialog?.Screen?.ShowScreen();
        FaceCanvas?.MarkDirty();
    }

    // restore last session's layout or open the first-run pair. only the user's own dash persists
    public void RestoreLayout(bool persist, params DashboardScreen?[] firstRun)
    {
        EnsureBuilt();
        if (_workspace == null)
            return;
        _workspace.PersistLayout = persist;
        (_desk as HomeScreen)?.RestoreDesk(persist);
        var windows = new List<DashWindow>();
        foreach (var screen in firstRun)
        {
            var window = WindowOf(screen);
            if (window != null)
                windows.Add(window);
        }
        _workspace.RestoreLayout(windows);
    }

    public void FlushLayout()
    {
        _workspace?.Flush();
        (_desk as HomeScreen)?.SaveDesk();
    }

    // the simple menu replaces the desk, dock, bar and island and takes the app screens into itself. open windows get
    // minimised and only get their screens back when the big dash returns - xlinka
    public void SetSimple(bool simple)
    {
        EnsureBuilt();
        if (simple == _simple)
            return;
        CloseDialog();
        _simple = simple;
        if (simple)
            EnsureQuick();
        else
            _quick?.ReturnScreens();
        if (_veil != null)
            _veil.Tint.Value = simple ? color.Transparent : DashTheme.Veil;
        _topBar?.SetPopover(false);
        _topBar?.SetVoiceOpen(false);
        _topBar?.SetMoreOpen(false);
        _topBar?.SetStatusOpen(false);
        _quick?.SetStatusOpen(false);
        _snapPicker?.Close();
        ShowGuide(null);
        ShowDockTip(null, default);
        ShowTipBelow(null, 0f, 0f);
        SetShown(_deskSlot, !simple);
        SetShown(_dock?.Slot, !simple);
        SetShown(_topBar?.Slot, !simple);
        SetShown(_island?.Slot, !simple);
        SetShown(_quickSlot, simple);
        if (simple)
        {
            _workspace?.MinimizeAll();
            _quick?.Reset();
        }
        _canvas?.MarkDirty();
        ModeChanged?.Invoke(simple);
    }

    // the users own dash only, one on a stand in a world has no mode to switch
    public void ShowModeButton()
    {
        EnsureBuilt();
        _topBar?.ShowModeButton();
    }

    // FACE, where the simple menu and every dialog are drawn. the dash itself, or the panel the menu has for itself in a
    // headset. anything put over the menu goes on FaceSlot or nobody in a headset ever sees it - xlinka

    public bool OnOwnPanel => _face is { IsDestroyed: false };
    public Slot FaceSlot => _face is { IsDestroyed: false, CanvasSlot: { } slot } ? slot : Slot;
    public Canvas? FaceCanvas => _face is { IsDestroyed: false } face ? face.Canvas : _canvas;
    public float2 FaceSize => _face is { IsDestroyed: false } face ? face.NextSize : Size.Value;
    // kept free round the menu, its own panel ends where the menu does
    internal float FaceRim => OnOwnPanel ? 0f : Outer;
    // a page or a dialog that needs another size went up or away
    internal event Action? FaceRefit;

    internal void RefitFace() => FaceRefit?.Invoke();

    internal void MoveFace(PanelSurface? face)
    {
        EnsureBuilt();
        if (ReferenceEquals(_face, face))
            return;
        var from = FaceSlot;
        if (_face is { IsDestroyed: false, Canvas: { } left })
        {
            left.PressBegan -= OnPressBegan;
            left.OverlayLift = 0f;
        }
        _face = face;
        if (face?.Canvas is { } taken)
            taken.PressBegan += OnPressBegan;
        var to = FaceSlot;
        foreach (var part in new List<Slot>(from.Children))
        {
            if (!part.IsDestroyed && part.GetComponent<RectTransform>() != null && !ReferenceEquals(part, _deskSlot) && !ReferenceEquals(part, _windowsSlot)
                && !ReferenceEquals(part, _shellSlot) && !ReferenceEquals(part, _dialog?.Slot))
                Canvas.Move(part, to);
        }
        SetStackHeight(_lifted);
        _canvas?.MarkDirty();
        FaceCanvas?.MarkDirty();
    }

    // the most room an open dialog takes, zero with none up. one that fills the face with its backdrop has no size
    internal float2 DialogRoom()
    {
        var most = float2.Zero;
        foreach (var part in FaceSlot.Children)
        {
            if (!part.ActiveSelf.Value || ReferenceEquals(part, _quickSlot) || part.GetComponent<RectTransform>() is not { } rect
                || rect.AnchorMin.Value != rect.AnchorMax.Value)
                continue;
            var size = rect.OffsetMax.Value - rect.OffsetMin.Value;
            most = new float2(MathF.Max(most.x, size.x), MathF.Max(most.y, size.y));
        }
        return most;
    }

    private void EnsureQuick()
    {
        if (_quick != null && !_quick.IsDestroyed)
            return;
        _quickSlot = Slot.AddSlot("QuickMenu");
        _quickSlot.OrderOffset.Value = QuickOrder;
        _quick = _quickSlot.AttachComponent<QuickMenu>();
        _quick.Bind(this);
    }

    private static void SetShown(Slot? slot, bool shown)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != shown)
            slot.ActiveSelf.Value = shown;
    }

    // GEOMETRY, top-down canvas units, x right and y down from the canvas top-left

    public Rect DeskRect => DashDockLayout.DeskRect(Size.Value, EngineSettings.HotbarPosition);

    // windows fill and snap over the whole desk, widgets stay behind. the quick menu has no desk, the whole dash is theirs
    public Rect WindowZone => _simple ? SimpleZone : DeskRect;

    private Rect SimpleZone => new(Outer, Outer, MathF.Max(1f, Size.Value.x - Outer * 2f), MathF.Max(1f, Size.Value.y - Outer * 2f));

    public Rect OpenZone
    {
        get
        {
            if (_simple)
                return SimpleZone;
            var desk = DeskRect;
            float width = desk.width - GadgetColumnWidth - GadgetColumnGap;
            if (width < desk.width * 0.5f)
                width = desk.width;
            return new Rect(desk.x, desk.y, width, desk.height);
        }
    }

    public float2 TopDown(in float2 canvasPoint)
        => new(canvasPoint.x + Size.Value.x * 0.5f, Size.Value.y * 0.5f - canvasPoint.y);

    public float2 CanvasPoint(in float2 topDown)
        => new(topDown.x - Size.Value.x * 0.5f, Size.Value.y * 0.5f - topDown.y);

    internal void ShowDialog(DashWindow window)
    {
        if (_dialog == null || _dialog.IsDestroyed)
        {
            var slot = Slot.AddSlot("Dialog");
            slot.OrderOffset.Value = DialogOrder;
            Fill(slot.AttachComponent<RectTransform>());
            _dialog = slot.AttachComponent<DashDialog>();
            _dialog.Bind(this);
        }
        // popovers draw over everything, left open they sit on top of the dark
        _topBar?.SetPopover(false);
        _topBar?.SetVoiceOpen(false);
        _topBar?.SetMoreOpen(false);
        _topBar?.SetStatusOpen(false);
        _snapPicker?.Close();
        ShowDockTip(null, default);
        _dialog.Show(window);
    }

    public bool CloseDialog()
    {
        if (Dialog is not { IsOpen: true } dialog)
            return false;
        dialog.Close();
        return true;
    }

    internal void DialogChanged()
    {
        SetStackHeight(_lifted);
        NotifyFocus();
        _canvas?.MarkDirty();
    }

    // STACK

    // shell sits one step above the top lifted window, overlays one step above that
    internal void SetStackHeight(int lifted)
    {
        _lifted = lifted;
        float shell = DashWorkspace.LiftStep * (lifted + 1);
        if (_shellLayer != null && !_shellLayer.IsDestroyed && _shellLayer.Lift.Value != shell)
            _shellLayer.Lift.Value = shell;
        float overlay = shell + DashWorkspace.LiftStep;
        if (Dialog is { IsOpen: true } dialog)
        {
            dialog.SetLift(overlay);
            overlay += DashWorkspace.LiftStep * 2f;
        }
        LiftOverlays(_canvas, overlay);
        if (OnOwnPanel)
            LiftOverlays(FaceCanvas, overlay);
    }

    private static void LiftOverlays(Canvas? canvas, float lift)
    {
        if (canvas == null || canvas.OverlayLift == lift)
            return;
        canvas.OverlayLift = lift;
        canvas.MarkPlacementDirty();
    }

    internal void NotifyFocus()
    {
        var current = CurrentScreen;
        if (ReferenceEquals(current, _lastCurrent))
            return;
        _lastCurrent = current;
        ScreenChanged?.Invoke(current);
    }

    // press in a window raises it, press on the desk gives the desk the keyboard
    private void OnPressBegan(IUIPointerTarget? target, UIInteractionContext context)
    {
        // a dash press takes the keyboard back from popped-out apps
        DashWindowPanel.ClearKeyFocus();
        var slot = (target as Component)?.Slot;
        _topBar?.OnDashPress(slot);
        _quick?.OnDashPress(slot);
        _snapPicker?.OnDashPress(slot);
        if (slot == null || _workspace == null)
            return;
        var window = slot.GetComponentInParents<DashWindow>();
        if (window != null)
        {
            if (!window.IsFocused)
                _workspace.Focus(window);
            return;
        }
        if (_deskSlot != null && (ReferenceEquals(slot, _deskSlot) || slot.IsDescendantOf(_deskSlot)))
            _workspace.FocusDesk();
    }

    // a popped window dropped on the dash docks back
    public bool TryReceive(IReadOnlyList<IGrabbable> items, in UIInteractionContext context)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var panel = DashWindowPanel.From(items[i]);
            if (panel == null || !ReferenceEquals(panel.Owner, this) || panel.Window == null)
                continue;
            var grab = panel.GrabHandle;
            grab?.Grabber?.Release(grab);
            _workspace?.DockBack(panel.Window);
            return true;
        }
        return false;
    }

    // GUIDE AND TIP

    internal void ShowGuide(Rect? area)
    {
        if (_guide == null || _guide.IsDestroyed)
            return;
        if (area.HasValue)
        {
            var r = area.Value;
            var rect = SettingsUI.Rect(_guide);
            SettingsUI.SetOffsets(rect, new float2(r.x, -(r.y + r.height)), new float2(r.x + r.width, -r.y));
            LayGuideDashes(r.Size);
        }
        if (_guide.ActiveSelf.Value != area.HasValue)
            _guide.ActiveSelf.Value = area.HasValue;
    }

    public int GuideDashCount
    {
        get
        {
            int count = 0;
            foreach (var dash in _guideDashes)
            {
                if (dash.ActiveSelf.Value)
                    count++;
            }
            return count;
        }
    }

    // dashes on all four edges, off the rounded corners, spread evenly
    private void LayGuideDashes(float2 size)
    {
        if (_guide == null || size == _guideDashed)
            return;
        _guideDashed = size;
        float inset = DashWindow.Corner;
        int used = GuideEdge(0, true, size.x, inset, size.y - GuideStroke);
        used = GuideEdge(used, true, size.x, inset, 0f);
        used = GuideEdge(used, false, size.y, inset, 0f);
        used = GuideEdge(used, false, size.y, inset, size.x - GuideStroke);
        for (int i = used; i < _guideDashes.Count; i++)
        {
            if (_guideDashes[i].ActiveSelf.Value)
                _guideDashes[i].ActiveSelf.Value = false;
        }
    }

    private int GuideEdge(int used, bool horizontal, float length, float inset, float across)
    {
        float span = length - inset * 2f;
        if (span < GuideDash)
            return used;
        int count = (int)((span + GuideGap) / (GuideDash + GuideGap));
        float total = count * GuideDash + (count - 1) * GuideGap;
        float start = inset + (span - total) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            var rect = SettingsUI.Rect(GuideDashAt(used++));
            float at = start + i * (GuideDash + GuideGap);
            if (horizontal)
                SettingsUI.SetOffsets(rect, new float2(at, across), new float2(at + GuideDash, across + GuideStroke));
            else
                SettingsUI.SetOffsets(rect, new float2(across, at), new float2(across + GuideStroke, at + GuideDash));
        }
        return used;
    }

    private Slot GuideDashAt(int index)
    {
        while (_guideDashes.Count <= index)
        {
            var slot = SettingsUI.Child(_guide!, "Dash", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
            var image = slot.AttachComponent<Image>();
            image.Tint.Value = DashTheme.Accent.WithAlpha(0.8f);
            image.HitTarget.Value = false;
            _guideDashes.Add(slot);
        }
        var dash = _guideDashes[index];
        if (!dash.ActiveSelf.Value)
            dash.ActiveSelf.Value = true;
        return dash;
    }

    internal void ShowDockTip(string? text, Rect plate, float maxWidth = 260f)
    {
        if (_tip == null || _tip.IsDestroyed || _tipText == null)
            return;
        if (text != null)
        {
            var bounds = DashDockLayout.TipRect(Size.Value, EngineSettings.HotbarPosition, _dock?.Bounds ?? plate,
                plate, MathF.Min(maxWidth, 24f + text.Length * 8f));
            SettingsUI.SetOffsets(SettingsUI.Rect(_tip), new float2(bounds.x, -bounds.yMax), new float2(bounds.xMax, -bounds.y));
            Helio.UI.Listing.ListingStyle.SetText(_tipText, text);
        }
        if (_tip.ActiveSelf.Value != (text != null))
            _tip.ActiveSelf.Value = text != null;
    }

    // name under the top bar, centred on its target and kept on the dash, null hides
    internal void ShowTipBelow(string? text, float centerX, float top)
    {
        if (_tip == null || _tip.IsDestroyed || _tipText == null)
            return;
        if (text != null)
        {
            float width = MathF.Max(80f, MathF.Min(260f, 24f + text.Length * 8f));
            float left = MathF.Max(Outer, MathF.Min(centerX - width * 0.5f, Size.Value.x - Outer - width));
            SettingsUI.SetOffsets(SettingsUI.Rect(_tip), new float2(left, -(top + 32f)), new float2(left + width, -top));
            Helio.UI.Listing.ListingStyle.SetText(_tipText, text);
        }
        if (_tip.ActiveSelf.Value != (text != null))
            _tip.ActiveSelf.Value = text != null;
    }

    public string? TipText => _tip != null && !_tip.IsDestroyed && _tip.ActiveSelf.Value ? _tipText?.Content.Value : null;

    // text widgets dropped onto the desk from a carried panel get the pill chrome and mono font, matching the placed ones
    public void StyleDroppedWidget(WidgetPreset preset)
    {
        if (preset is ConnectionWidgetPreset connection)
        {
            connection.Font.Target = Font.Target;
            connection.BackgroundSprite.Target = _rounded!;
            connection.CornerRadius.Value = DashTheme.RadiusCard;
            connection.Background.Value = DashTheme.GlassCard;
            connection.BorderColor.Value = DashTheme.Outline;
            connection.LabelColor.Value = DashTheme.TextDim;
            return;
        }
        if (preset is not TextWidgetPreset text)
            return;
        text.Font.Target = FontMono.Target ?? Font.Target;
        text.TextSize.Value = DashTheme.FontBody;
        text.TextColor.Value = DashTheme.TextDim;
        text.Background.Value = DashTheme.GlassCard;
        text.BorderColor.Value = DashTheme.Outline;
        text.BackgroundSprite.Target = _rounded!;
        text.CornerRadius.Value = DashTheme.RadiusCard;
    }

    // BUILD

    private void EnsureBuilt()
    {
        if (_built) return;
        _built = true;

        _rootRect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        ApplyRootSize();
        _canvas = Slot.GetComponent<Canvas>() ?? Slot.AttachComponent<Canvas>();
        _canvas.FollowTextScale = true;
        _canvas.PressBegan += OnPressBegan;

        // a veil, not a wall. the capture already sits over a blurred darkened world, this only calms the room behind the widgets
        var background = Slot.GetComponent<Image>() ?? Slot.AttachComponent<Image>();
        background.Tint.Value = DashTheme.Veil;
        _veil = background;

        _rounded = Slot.AddSlot("Theme").AttachComponent<RoundedRectTextureProvider>();
        _rounded.Size.Value = 48;
        _rounded.Radius.Value = 14;

        var backingSlot = Slot.AddSlot("Backing");
        _backing = backingSlot.AttachComponent<UIUnlitMaterial>();
        _backing.DepthWrite.Value = ZWrite.On;

        // desk = home widgets, behind every window
        _deskSlot = Slot.AddSlot("Desk");
        _deskSlot.OrderOffset.Value = DeskOrder;
        _deskSlot.AttachComponent<RectTransform>();
        ApplyDeskRect();
        // flat but still a layer, so an overlay-level desk widget stays on the desk and doesn't get the canvas-root modal lift
        _deskSlot.AttachComponent<StackLayer>();

        _windowsSlot = Slot.AddSlot("Windows");
        _windowsSlot.OrderOffset.Value = WindowsOrder;
        Fill(_windowsSlot.AttachComponent<RectTransform>());
        _workspace = _windowsSlot.AttachComponent<DashWorkspace>();
        _workspace.Bind(this);

        _shellSlot = Slot.AddSlot("Shell");
        _shellSlot.OrderOffset.Value = ShellOrder;
        Fill(_shellSlot.AttachComponent<RectTransform>());
        _shellLayer = _shellSlot.AttachComponent<StackLayer>();

        var dockSlot = _shellSlot.AddSlot("Dock");
        _dock = dockSlot.AttachComponent<DashDock>();
        _dock.Bind(this, _workspace);

        var barSlot = _shellSlot.AddSlot("TopBar");
        _topBar = barSlot.AttachComponent<DashTopBar>();
        var islandSlot = _shellSlot.AddSlot("Island");
        _island = islandSlot.AttachComponent<DashStatusIsland>();
        _island.Bind(this);
        _topBar.Bind(this, _island);

        BuildGuide();
        _snapPicker = _shellSlot.AddSlot("SnapPicker").AttachComponent<DashSnapPicker>();
        _snapPicker.Bind(this);
        BuildTip();
        SetStackHeight(0);
    }

    private void BuildGuide()
    {
        _guide = _shellSlot!.AddSlot("SnapGuide");
        var rect = _guide.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(0f, 1f);
        // overlay, a tint must land after the window content to tint it
        _guide.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        var panel = _guide.AttachComponent<RoundedPanel>();
        panel.CornerRadius.Value = DashWindow.Corner;
        panel.Color.Value = DashTheme.Accent.WithAlpha(0.10f);
        panel.OutlineThickness.Value = 0f;
        _guide.ActiveSelf.Value = false;
    }

    private void BuildTip()
    {
        _tip = _shellSlot!.AddSlot("DockTip");
        var rect = _tip.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(0f, 1f);
        // above top bar popovers too, they draw at modal level
        _tip.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        // hangs over the window beside the dock, so it covers like a window
        var panel = _tip.AttachComponent<RoundedPanel>();
        panel.CornerRadius.Value = 8f;
        panel.Color.Value = DashTheme.Panel;
        panel.OutlineColor.Value = DashTheme.OutlineStrong;
        panel.OutlineThickness.Value = DashTheme.OutlineWidth;
        panel.Material.Target = _backing!;
        _tipText = SettingsUI.FillLabel(_tip, "Text", FontSemibold.Target ?? Font.Target, DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Center, true);
        _tipText.HitTarget.Value = false;
        _tip.ActiveSelf.Value = false;
    }

    private void ApplyRootSize()
    {
        if (_rootRect == null) return;
        SettingsUI.SetAnchors(_rootRect, new float2(0.5f, 0.5f), new float2(0.5f, 0.5f));
        SettingsUI.SetOffsets(_rootRect, Size.Value * -0.5f, Size.Value * 0.5f);
    }

    private void ApplyDeskRect()
    {
        if (_deskSlot == null || _deskSlot.IsDestroyed)
            return;
        var rect = SettingsUI.Rect(_deskSlot);
        var desk = DeskRect;
        var size = Size.Value;
        SettingsUI.SetAnchors(rect, float2.Zero, float2.One);
        SettingsUI.SetOffsets(rect, new float2(desk.x, size.y - desk.yMax), new float2(desk.xMax - size.x, -desk.y));
    }

    private static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }
}
