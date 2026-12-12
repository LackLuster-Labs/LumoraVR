// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Lumora.Core.Audio;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.UI;

// mint all slots in the owners byte, creating under own root passes on structure, destroying needs id ownership
// a ring minted in another byte cant come down and the rings stack, lovely -xlinka
[ComponentCategory("UI/Context Menu")]
public class ContextMenuSystem : Component
{
    // canvas units are mm at the menus scale, user scale in VR
    private const float CanvasScale = 0.001f;
    // hub names what's under the pointer, plates on a ring around it with no text outside, thin outer row for history
    // and page turns
    // every action keeps its own direction so a stick flick reaches each one -xlinka
    private const float HubRadius = 48f;
    private const float PlateSize = 50f;
    private const float PlateCorner = 17f;
    private const float PlateHitSize = 56f;
    private const float PlateHitCorner = 24f;
    private const float PlateReach = 30f;
    private const float PlateGap = 3f;
    private const float IconSize = 24f;
    // ring grows only when plates need room. past the most a page holds, a setting, the page splits into windows
    // RingMax is the stock ring of ten that the size settings measure against - xlinka
    private const float RingMin = HubRadius + 8f + PlateReach;
    private const float RingMax = 104f;
    private const float OuterGap = 5f;
    private const float OuterThickness = 18f;
    private const float OuterLength = 48f;
    private const float BackLength = 66f;
    // toggle switch and choice dot on a plate's bottom edge
    private const float SwitchWidth = 16f;
    private const float SwitchHeight = 6f;
    private const float SwitchKnob = 4f;
    private const float ChoiceDot = 6f;
    private const float PipY = -19f;
    // pointer can go this far past the outermost control before the menu closes
    private const float EdgeMargin = 30f;
    private const float EdgeMin = 150f;
    private const float AnimationRate = 8f;
    private const float OpeningScale = 0.92f;
    private const float ClosingScale = 1.04f;
    // plates stagger in over this fraction of the open animation
    private const float Stagger = 0.35f;
    private const float FocusArc = 28f;
    // the menu follows past the hub, the reusable control owns the dial geometry - xlinka
    private const float DialFollow = HubRadius + 6f;
    private const float DialReach = 112f;
    // back pill in the gap under the track, straight down, clear of the end labels
    private const float DialGap = ContextMenuDial.Start - (360f - ContextMenuDial.Sweep) * 0.5f;
    private const float DialBackInner = 94f;
    // a stick pushed this near straight down counts as aiming at it
    private const float DialGapAim = (360f - ContextMenuDial.Sweep) * 0.5f - 4f;
    // track along a value plate's bottom edge
    private const float ValueBar = 22f;
    // pad for a two or four way item, see ContextMenuPad. square the dot gets dragged on while pressed, stays where
    // released
    // way names outside the edges, item name above, value below, then a back disc where the dial has its hub -xlinka
    private const float PadHalf = 62f;
    private const float PadCorner = 14f;
    // middle to the dot at either end of an axis
    private const float PadTravel = 50f;
    private const float PadDot = 8f;
    // presses this far off the frame still take the dot, to the edge
    private const float PadGrab = 6f;
    private const float PadBackRadius = 12f;
    // seconds the stick has to push down against the bottom edge before it goes back
    private const float PadBackHold = 0.6f;
    private const float PadBackAt = PadHalf + 44f;
    private const float PadReach = PadBackAt + PadBackRadius;
    // full stick moves the dot this much of an axis per second, it stays where it stops
    private const float PadStickSpeed = 1.4f;
    private const float PadStickRest = 0.2f;
    // small square on a pad plate, where a value plate has its track
    private const float PadMark = 8f;
    private const float PadMarkY = -18.5f;
    // VR, how far past the summoning pointer the ring opens
    // a hand carrying something on its beam reads this to keep the load behind the ring -xlinka
    public const float OpenDistance = 0.075f;
    // headset ring opens at the hand about a palm across, the stock ring of ten 0.17 m wide at user scale and size 1
    // full size is a quarter metre plus that close to the face -xlinka
    private const float HeadsetRingScale = 0.085f / ((RingMax + PlateSize * 0.5f) * CanvasScale);
    private const double SlowBuildMs = 50.0;
    // a screen ring at size 1 is drawn for this lens, the stock 75 degree view. any other lens scales it by the slope
    // so it keeps one size on the screen - xlinka
    private static readonly float ReferenceSlope = MathF.Tan(75f * 0.5f * (MathF.PI / 180f));

    // the person's own ring is the one on the Context Menu slot their user was built with. one added anywhere else
    // under them, on the avatar say, is just a component, it never takes over their rings and Destroy questions and it
    // comes off like any other. the own one stays, without it nothing could ask before destroying - xlinka
    public const string MenuSlotName = "Context Menu";

    public static ContextMenuSystem? Of(Slot? userRoot)
    {
        if (userRoot == null || userRoot.IsDestroyed)
            return null;
        if (userRoot.FindChild(MenuSlotName, recursive: false)?.GetComponent<ContextMenuSystem>() is { IsDestroyed: false } own)
            return own;
        return OwnParts.Component<ContextMenuSystem>(userRoot);
    }

    // the one Of finds, so a copied Context Menu slot under the body comes off too - xlinka
    public bool IsPersonsMenu => Slot is { IsDestroyed: false } slot && slot.Name.Value == MenuSlotName && OwnParts.IsBody(slot.Parent)
        && ReferenceEquals(Of(slot.Parent), this);

    public readonly Sync<bool> IsOpen = null!;

    // local menu state. IsOpen is for other peers, menu logic never reads a synced field for this
    // one reading closed while the ring is up rejects every Close and leaves the ring and its stick hold behind
    // -xlinka
    public bool IsShown => _shown;
    private bool _shown;

    // null when closed
    public ContextMenuPage? CurrentPage { get; private set; }

    // null when closed
    public ContextMenuContext? CurrentContext { get; private set; }

    public bool HasPageHistory => _pageStack.Count > 0;

    // window index and count when the page has more actions than the ring fits
    public int Window => _window;
    public int WindowCount => _windowCount;

    public event Action<ContextMenuPage>? MenuOpened;
    public event Action? MenuClosed;
    public event Action<ContextMenuPage>? PageChanged;

    private readonly Stack<ContextMenuPage> _pageStack = new();
    // window each stacked page was on, so going back lands where it was
    private readonly Dictionary<ContextMenuPage, int> _windows = new();
    private int _window;
    private int _windowCount = 1;

    private Slot _menuRoot = null!;

    // kept between opens, the ring under it comes and goes with the menu
    public Slot? VisualRoot => _menuRoot != null && !_menuRoot.IsDestroyed ? _menuRoot : null;
    private Slot _canvasSlot = null!;
    private FontProvider _font = null!;
    private readonly Dictionary<string, Lumora.Core.Assets.ImageProvider> _icons = new();

    // flick select, push the summoning hands stick toward an item and release to pick
    private const float FlickEngageThreshold = 0.65f;
    private const float FlickReleaseThreshold = 0.35f;
    // the ring's stick ball. a resting thumb under BallRest leaves it hidden in the hub, past StickAim the item it
    // points at lights like a laser hover, past StickArm the spring back under FlickReleaseThreshold takes it. easing
    // back slower than FlickWindow takes nothing -xlinka
    private const float BallRest = 0.2f;
    private const float StickAim = 0.5f;
    private const float StickAimOff = 0.4f;
    private const float StickArm = 0.8f;
    private const float FlickWindow = 0.25f;
    private const float BallRadius = 6f;
    private readonly List<BuiltItem> _builtItems = new();
    private BuiltCenter? _center;
    private ContextMenuItem? _flickItem;
    // stick seen back at rest since this ring was built, a push left over from before takes nothing -xlinka
    private bool _stickArmed;
    private ContextMenuItem? _stickTaken;
    private float _stickBack;
    private bool _stickBackSeen;
    // canvas units from the hub centre, and how much of the ball shows -xlinka
    private float2 _ballWant;
    private float _ballShow;
    // current dial, and where the next one centres in menu space
    private BuiltDial? _dial;
    private float3 _dialCentre;
    // current pad, when the page is a pad
    private BuiltPad? _pad;

    private readonly ContextMenuItem _previousWindow = new() { Label = ContextMenuText.Previous.Resolve(), IconPath = "back", Colour = ActionColour.Previous, OnPressed = _ => { } };
    private readonly ContextMenuItem _nextWindow = new() { Label = ContextMenuText.Next.Resolve(), IconPath = "forward", Colour = ActionColour.Next, OnPressed = _ => { } };
    // every page the ring went into gets this on the outer row at twelve, where undo sits on the root. the hub went
    // back too but nobody found it and a stick flick could never reach it, so people got stuck in submenus -xlinka
    private readonly ContextMenuItem _back = new() { Label = ContextMenuText.Back.Resolve(), IconPath = "back", Colour = ActionColour.Back, OnPressed = _ => { } };
    // colour each item shows with on the window up now, worked out once per layout
    private readonly Dictionary<ContextMenuItem, color> _colours = new();

    public void Toggle(ContextMenuContext? context = null)
    {
        if (_shown) Close();
        else Open(context);
    }

    // collects items from ContextMenuRootEntry and ContextMenuOffer components under this
    // slot's user hierarchy
    public void Open(ContextMenuContext? context = null)
    {
        // runs on observers for a remote hand too, without this gate local input opens a ghost menu there -xlinka
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
        {
            return;
        }

        // a dash-owned hand has no world pointer. the summoning press is on the panel and the menu would open on the
        // world behind -xlinka
        if (IsHandOwnedByUserspace(context?.Side))
        {
            return;
        }

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        CurrentContext = context ?? new ContextMenuContext();
        _guardOpeningPress = false;  // opens on a non-select button, no opening-press guard needed
        _disableAutoClose = false;   // radial keeps its edge-close, point away to dismiss
        var page = BuildRootPage(CurrentContext);
        if (page.Items.Count == 0)
        {
            LumoraLogger.Debug("ContextMenuSystem: No items to show");
            CurrentContext = null;
            return;
        }

        page.LayoutItems();

        _pageStack.Clear();
        _windows.Clear();
        _window = 0;
        CurrentPage = page;
        _shown = true;
        IsOpen.Value = true;

        _openTime = 0f;
        _edgeArmed = Engine.Current?.InputInterface?.VR_Active == true;
        PositionMenu(CurrentContext.Pointer);
        RebuildVisual();
        SuppressLocomotion();

        MenuOpened?.Invoke(page);
        if (!ReportSlowBuild("Opened", page, started))
            LumoraLogger.Debug($"ContextMenuSystem: Opened '{page.Title}' ({page.Items.Count} items)");
    }

    // confirm pages bypass collected root-menu entries - xlinka
    public void OpenConfirm(string title, string confirmLabel, float[] confirmColor, Action onConfirm, ContextMenuContext? context = null)
    {
        var page = new ContextMenuPage(title);
        page.AddItem(new ContextMenuItem
        {
            Label = confirmLabel,
            FillColor = confirmColor,
            OnPressed = _ => { Close(); onConfirm?.Invoke(); },
        });
        page.AddItem(new ContextMenuItem
        {
            Label = ContextMenuText.Cancel.Resolve(),
            FillColor = new[] { 0.30f, 0.30f, 0.32f, 0.92f },
            OnPressed = _ => Close(),
        });
        OpenPage(page, context);
    }

    // item handlers have to call Close themselves, multi step flows PushPage instead
    // persistent = no edge-close on pointer drift -xlinka
    public void OpenPage(ContextMenuPage page, ContextMenuContext? context = null, bool persistent = true)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;
        if (page == null || page.Items.Count == 0)
            return;

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        // carry the summoning hands laser slot + side like the radial menu or edge-close and desktop mouse aim have
        // no laser
        // and the menu shuts a frame after opening ffs -xlinka
        CurrentContext = context ?? new ContextMenuContext { Pointer = Slot };
        _guardOpeningPress = true;   // opened by the primary button, still held. ring ignores input until release
        _openingPrimaryReleased = false;
        _disableAutoClose = persistent;
        page.LayoutItems();
        _pageStack.Clear();
        _windows.Clear();
        _window = 0;
        CurrentPage = page;
        _shown = true;
        IsOpen.Value = true;
        _openTime = 0f;
        _edgeArmed = Engine.Current?.InputInterface?.VR_Active == true;
        PositionMenu(CurrentContext.Pointer);
        RebuildVisual();
        SuppressLocomotion();
        MenuOpened?.Invoke(page);
        ReportSlowBuild("Opened", page, started);
    }

    // true when it took long enough to log
    private static bool ReportSlowBuild(string what, ContextMenuPage? page, long started)
    {
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (took <= SlowBuildMs)
            return false;
        LumoraLogger.Log($"ContextMenuSystem: {what} '{page?.Title}' ({page?.Items.Count ?? 0} items) in {took:0} ms");
        return true;
    }

    // PopPage goes back
    public void PushPage(ContextMenuPage page)
    {
        if (page == null || CurrentPage == null) return;

        _windows[CurrentPage] = _window;
        _pageStack.Push(CurrentPage);
        CurrentPage = page;
        _window = 0;
        CurrentPage.LayoutItems();
        RebuildVisual(pageChange: true);
        PageChanged?.Invoke(CurrentPage);
    }

    // closes the menu if already at the root page
    public void PopPage()
    {
        // same guard as SelectItem. the opening press lands on the centre back disc, menu opens under the laser, and
        // would
        // close it at once
        // ignore till that press is released -xlinka
        if (_guardOpeningPress) return;

        if (_pageStack.Count == 0) { Close(); return; }

        CurrentPage = _pageStack.Pop();
        _window = RecallWindow(CurrentPage);
        RebuildVisual(pageChange: true);
        PageChanged?.Invoke(CurrentPage);
    }

    private int RecallWindow(ContextMenuPage page)
    {
        if (!_windows.Remove(page, out int window))
            window = 0;
        return window;
    }

    public void Close()
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
        {
            return;
        }

        if (!_shown) return;

        _pageStack.Clear();
        _windows.Clear();
        _window = 0;
        CurrentPage = null;
        CurrentContext = null;
        _shown = false;
        IsOpen.Value = false;

        ReleaseLocomotionSuppression();
        BeginClosing();
        MenuClosed?.Invoke();
    }

    public void SelectItem(ContextMenuItem item) => Select(item, null, null);

    // wraps at either end
    public void TurnWindow(int step)
    {
        if (!_shown || CurrentPage == null || _windowCount <= 1)
            return;
        _window = ((_window + step) % _windowCount + _windowCount) % _windowCount;
        RebuildVisual(pageChange: true);
    }

    private void Select(ContextMenuItem item, Button? button, UIInteractionContext? context)
    {
        if (item == null || !item.IsEnabled) return;

        if (_guardOpeningPress) return;

        // a canvas press pulses through the canvas, a flick has no element so pulse here
        if (button == null)
            PulseHand(TouchHaptics.Click);

        if (ReferenceEquals(item, _back))
        {
            PopPage();
        }
        else if (ReferenceEquals(item, _previousWindow) || ReferenceEquals(item, _nextWindow))
        {
            TurnWindow(ReferenceEquals(item, _nextWindow) ? 1 : -1);
        }
        else if (item.IsValue || item.IsPad)
        {
            OpenDial(item, context);
        }
        else if (item.SubPage != null)
        {
            // going back lands on the window holding it, even when code pressed it from another
            if (WindowOf(item) is int at and >= 0)
                _window = at;
            PushPage(item.SubPage);
        }
        else if (item.OnButton != null)
        {
            // fired while the ring is up so listeners get a pressable button. off-window items rotate in first
            var by = button ?? ButtonFor(item);
            if (by == null && Reveal(item))
                by = ButtonFor(item);
            if (by == null || by.IsDestroyed)
                return;
            item.OnButton(this, by, context ?? PressAt(by));
            if (!item.KeepsOpen && _shown)
                Close();
        }
        else if (item.KeepsOpen)
        {
            // its Refresh updates the plate still under the pointer
            item.OnPressed?.Invoke(item);
        }
        else
        {
            var pressed = item.OnPressed;
            Close();
            pressed?.Invoke(item);
        }
    }

    // value item opens its dial centred under the pressing pointer, the value only moves once the pointer leaves the
    // hub
    // a flick opens it in the middle. pads are placed the same way, the dot only moves for a press on the pad
    private void OpenDial(ContextMenuItem item, UIInteractionContext? context)
    {
        if (WindowOf(item) is int window and >= 0)
            _window = window;
        _dialCentre = float3.Zero;
        if (context is { } press && _menuRoot != null && !_menuRoot.IsDestroyed)
        {
            var under = _menuRoot.GlobalPointToLocal(press.WorldPoint);
            _dialCentre = new float3(under.x, under.y, 0f);
        }
        PushPage(new ContextMenuPage(item.Label) { Dial = item });
    }

    private void PulseHand(TouchHaptics preset)
    {
        if (CurrentContext?.Side is Input.Chirality side)
            Haptics.Pulse(World?.LocalUser, side, preset);
    }

    private Button? ButtonFor(ContextMenuItem item)
    {
        foreach (var built in _builtItems)
        {
            if (ReferenceEquals(built.Item, item))
                return built.Button;
        }
        return null;
    }

    // false when no other window has it
    private bool Reveal(ContextMenuItem item)
    {
        int window = WindowOf(item);
        if (window < 0 || window == _window)
            return false;
        _window = window;
        RebuildVisual(pageChange: true);
        return true;
    }

    // -1 if none
    private int WindowOf(ContextMenuItem item)
    {
        var page = CurrentPage;
        if (page == null || !page.Items.Contains(item))
            return -1;
        for (int window = 0; window < _windowCount; window++)
        {
            foreach (var placed in Arrange(page, window).Items)
            {
                if (ReferenceEquals(placed.Item, item))
                    return window;
            }
        }
        return -1;
    }

    // a flick has no pointer on the button, press its middle from the summoning pointer
    private UIInteractionContext PressAt(Button button)
    {
        var point = button.Slot.GlobalPosition;
        var origin = CurrentContext?.Pointer is { IsDestroyed: false } pointer ? pointer.GlobalPosition : point;
        var toward = point - origin;
        float distance = toward.Length;
        var source = CurrentContext?.Side switch
        {
            Input.Chirality.Left => UIInteractionSource.VRLeft,
            Input.Chirality.Right => UIInteractionSource.VRRight,
            _ => UIInteractionSource.Desktop,
        };
        return new UIInteractionContext(_canvasSlot.GetComponent<Canvas>()!, source, 0, float2.Zero, point, origin,
            distance > 1e-6f ? toward / distance : float3.Forward, distance, World?.LocalUser);
    }

    public void OpenBranch(ContextMenuPage page)
    {
        if (!_shown || CurrentPage == null || page == null || page.Items.Count == 0)
            return;
        ContextMenuPage? passed = null;
        int window = 0;
        if (page.Key != null && Equals(CurrentPage.Key, page.Key))
        {
            passed = CurrentPage;
            window = _window;
        }
        else if (page.Key != null && _pageStack.Any(earlier => Equals(earlier.Key, page.Key)))
        {
            while (!Equals(_pageStack.Peek().Key, page.Key))
                _windows.Remove(_pageStack.Pop());
            passed = _pageStack.Pop();
            window = RecallWindow(passed);
        }
        if (passed == null)
        {
            PushPage(page);
            return;
        }
        page.Title = passed.Title;
        CurrentPage = page;
        _window = window;
        CurrentPage.LayoutItems();
        RebuildVisual(pageChange: true);
        PageChanged?.Invoke(CurrentPage);
    }

    // a state change remakes the ring since state decides whether the plate is a button
    private void RefreshItems()
    {
        if (!_shown || _closing || _canvasSlot == null || _canvasSlot.IsDestroyed)
            return;
        bool remake = false;
        foreach (var built in _builtItems)
        {
            var item = built.Item;
            if (item.Refresh == null)
                continue;
            bool enabled = item.IsEnabled;
            if (!item.Refresh(item))
                continue;
            if (item.IsEnabled != enabled || built.HasIcon != HasIcon(item) || (!built.Outer && (built.Branch != null) != LeadsOn(item))
                || (!built.Outer && (built.Switch != (item.IsToggle && !item.IsChoice) || built.Choice != (item.IsToggle && item.IsChoice))))
            {
                remake = true;
                continue;
            }
            (built.Rich, built.Content) = LabelText(item);
            if (built.Label != null)
            {
                built.Label.RichText.Value = built.Rich;
                built.Label.Content.Value = built.Content;
            }
            built.Accent = ColourOf(item);
            if (built.Icon != null && item.IconAsset != null && !ReferenceEquals(built.Icon.Texture.Target, item.IconAsset))
                built.Icon.Texture.Target = item.IconAsset;
        }
        if (remake)
            RebuildVisual(pageChange: true);
    }

    public override void OnDestroy()
    {
        ReleaseLocomotionSuppression();
        DropStickHold();
        DestroyVisual();
        base.OnDestroy();
    }

    // ── Flick select ────────────────────────────────────────────────────────

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        // hand on the dash silences its world laser so the ring cant be picked or dismissed, close it
        if (_shown && IsHandOwnedByUserspace(CurrentContext?.Side))
        {
            Close();
            return;
        }
        // ring destroyed by anything but Close still closes properly, and the stick hold never outlives it by more
        // than a frame
        if (_shown && (VisualRoot == null || _canvasSlot == null || _canvasSlot.IsDestroyed))
        {
            Close();
            return;
        }
        if (_shown && World?.Focus == World.WorldFocus.Background)
            Close();
        if ((_heldState != null || _cursorFreed) && !_shown)
            ReleaseLocomotionSuppression();
        UpdateStickHold();
        RefreshItems();
        UpdateDialInput();
        UpdatePadInput(delta);
        PinToView();
        UpdateVisuals(delta);
        UpdateOpeningPressGuard();
        UpdateFlickSelect(delta);
        UpdateEdgeClose(delta);
    }

    // VR only. on desktop the hand tools are off while the dash is up, and the dash flag is set hit or no hit
    public static bool IsHandOwnedByUserspace(Input.Chirality? side)
    {
        if (side == null)
            return false;
        var input = Engine.Current?.InputInterface;
        return input != null && input.IsVRActive && input.IsUserspaceLaserActive(side.Value);
    }

    private float _openLerp = 1f;
    private float _openRate = AnimationRate;
    private bool _closing;
    // still easing onto the summoning pointer, VR while opening
    private bool _placing;

    private void UpdateVisuals(float delta)
    {
        if (_canvasSlot == null || _canvasSlot.IsDestroyed)
            return;

        if (_closing)
        {
            _openLerp = MathF.Max(0f, _openLerp - delta * AnimationRate);
            if (_openLerp <= 0f)
            {
                DestroyCanvas();
                return;
            }
        }
        else if (_openLerp < 1f)
        {
            _openLerp = MathF.Min(1f, _openLerp + delta * _openRate);
            if (_placing)
                TrackPointer();
            if (_openLerp >= 1f)
                _placing = false;
        }

        float shown = Smoother(_openLerp);
        float scale = _closing ? ClosingScale + (1f - ClosingScale) * shown : OpeningScale + (1f - OpeningScale) * shown;
        _canvasSlot.LocalScale.Value = float3.One * (CanvasScale * scale);
        LayoutVisuals(delta, shown);
    }

    private static float Smoother(float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }

    private static float MoveTowards(float value, float target, float step)
        => value < target ? MathF.Min(value + step, target) : MathF.Max(value - step, target);

    private void LayoutVisuals(float delta, float shown)
    {
        BuiltItem? hovered = null;
        int count = _builtItems.Count;
        for (int i = 0; i < count; i++)
        {
            var built = _builtItems[i];
            bool hover = !_closing && built.Item.IsEnabled && built.Button != null && !built.Button.IsDestroyed
                && (built.Button.Hovered.Value || ReferenceEquals(built.Item, _flickItem));
            // the hub names what the stick points at over a laser hover -xlinka
            if (hover && (hovered == null || !ReferenceEquals(hovered.Item, _flickItem)))
                hovered = built;
            built.Hovered = hover;
            built.Hover = MoveTowards(built.Hover, hover ? 1f : 0f, delta * AnimationRate * 1.5f);
            built.On = MoveTowards(built.On, built.Item.IsToggle && built.Item.IsToggled ? 1f : 0f, delta * AnimationRate * 2f);
            ApplyItem(built, Appear(i, count, shown));
        }
        UpdateCenter(hovered, shown, delta);
        if (_dial != null)
            LayoutDial(delta, shown);
        if (_pad != null)
            LayoutPad(delta, shown);
    }

    // closing fades the whole menu at once, opening staggers each item after the one before
    private float Appear(int index, int count, float shown)
    {
        if (_closing || count <= 1)
            return shown;
        float delay = Stagger * index / (count - 1);
        return Smoother((_openLerp - delay) / (1f - Stagger));
    }

    private void ApplyItem(BuiltItem built, float appear)
    {
        var item = built.Item;
        bool enabled = item.IsEnabled;
        bool actionable = built.Button != null && !built.Button.IsDestroyed;
        bool pressed = actionable && built.Button!.Pushed.Value;
        bool switchable = item.IsToggle;
        float lit = switchable ? Smoother(built.On) : 0f;
        float hover = Smoother(built.Hover);
        var tone = built.Accent;

        color ground, edge;
        float edgeWidth;
        // greyed out still keeps a hint of its colour, so it reads as that action switched off and not as no colour
        if (!enabled)
        {
            ground = Faded(PlateRest, 0.45f);
            edge = tone.WithAlpha(0.22f);
            edgeWidth = 1f;
        }
        else if (!actionable)
        {
            ground = color.Transparent;
            edge = tone.WithAlpha(0.35f);
            edgeWidth = 1f;
        }
        else
        {
            // a plate sits washed in its colour with a rim of it. toggles rest lightly washed and light right up
            // while on, so on and off differ in brightness, rim and switch, never in colour
            float wash = switchable ? OffWash + (ToggleWash - OffWash) * lit : RestWash;
            ground = color.Lerp(built.Outer ? OuterRest : PlateRest, tone, wash);
            ground = color.Lerp(ground, color.Lerp(PlateHover, tone, HoverWash + 0.2f * lit), hover);
            if (pressed)
                ground = color.Lerp(PlatePressed, tone, 0.3f);
            var calm = switchable ? tone.WithAlpha(0.4f + 0.6f * lit) : tone.WithAlpha(0.75f);
            edge = color.Lerp(calm, tone, hover);
            edgeWidth = 1.25f + 0.5f * MathF.Max(hover, lit);
        }
        var ink = !enabled ? Faded(DashTheme.TextMuted, 0.7f) : !actionable ? DashTheme.TextDim
            : switchable ? color.Lerp(DashTheme.TextDim, DashTheme.Text, MathF.Max(lit, hover)) : DashTheme.Text;
        // glyphs carry the colour, words stay near white for contrast
        var glyph = !enabled ? Faded(color.Lerp(DashTheme.TextMuted, tone, 0.35f), 0.7f)
            : actionable && !switchable ? color.Lerp(DashTheme.GlyphInk(tone), DashTheme.Text, hover)
            : ink;
        var pip = tone;
        // a colour swatch is the colour itself, ink flips dark on a light one and the chosen one gets a bright rim
        if (item.Swatch && enabled && actionable && item.FillColor is { Length: >= 3 } paint)
        {
            var swatch = new color(paint[0], paint[1], paint[2], 1f).ToLinear();
            ground = pressed ? color.Lerp(swatch, PlatePressed, 0.35f) : color.Lerp(swatch, DashTheme.Text, 0.2f * hover);
            edge = color.Lerp(Hairline, DashTheme.Text, MathF.Max(hover, lit));
            edgeWidth = 1f + MathF.Max(hover, lit);
            ink = glyph = pip = WidgetScreen.OnFill(swatch);
        }

        if (built.Plate != null)
        {
            built.Plate.Color.Value = Faded(ground, appear);
            built.Plate.OutlineColor.Value = Faded(edge, appear);
            built.Plate.OutlineThickness.Value = edgeWidth;
            // lifts out on hover, sinks on press, slides out from the hub while opening
            float lift = hover * 1.5f - (pressed ? 1f : 0f) - (1f - appear) * 10f;
            float size = PlateSize + hover * 2f - (pressed ? 2f : 0f);
            CenterRect(built.PlateRect!, built.Direction * lift, new float2(size, size));
        }
        if (built.Arc != null)
        {
            built.Arc.Tint.Value = Faded(ground, appear);
            built.Arc.OutlineColor.Value = Faded(edge, appear);
            built.Arc.OutlineThickness.Value = edgeWidth;
        }
        if (built.Icon != null)
            built.Icon.Tint.Value = Faded(glyph, appear);
        if (built.Label != null)
            built.Label.Color.Value = Faded(ink, appear);
        if (built.Status != null)
        {
            float shown = appear * (enabled ? 1f : 0.5f);
            built.Status.Color.Value = Faded(pip, shown * lit);
            built.Status.OutlineColor.Value = Faded(color.Lerp(Faded(DashTheme.TextMuted, 0.9f), pip, lit), shown);
        }
        if (built.Knob != null && built.KnobRect != null)
        {
            CenterRect(built.KnobRect, new float2(KnobX(lit), PipY), new float2(SwitchKnob, SwitchKnob));
            built.Knob.Color.Value = Faded(color.Lerp(DashTheme.TextMuted, DashTheme.Text, lit), appear * (enabled ? 1f : 0.5f));
        }
        if (built.ValueFill != null && built.ValueFillRect != null && item.ReadValue != null)
        {
            float value = ContextMenuDial.Clamp01(item.ReadValue());
            float width = MathF.Max(3f, ValueBar * value);
            CenterRect(built.ValueFillRect, new float2((width - ValueBar) * 0.5f, -19.5f), new float2(width, 3f));
            built.ValueTrack!.Color.Value = Faded(Faded(DashTheme.TextMuted, 0.35f), appear);
            built.ValueFill.Color.Value = Faded(value > 0.001f ? built.Accent : color.Transparent, appear);
        }
        if (built.PadFrame != null && built.PadSpot != null && built.PadSpotRect != null && item.Pad?.Read != null)
        {
            var at = item.Pad.Clamp(item.Pad.Read());
            CenterRect(built.PadSpotRect, new float2(0f, PadMarkY) + at * ((PadMark - 3f) * 0.5f), new float2(3f, 3f));
            built.PadFrame.OutlineColor.Value = Faded(Faded(DashTheme.TextMuted, 0.5f), appear);
            built.PadSpot.Color.Value = Faded(at.x != 0f || at.y != 0f ? built.Accent : Faded(DashTheme.TextMuted, 0.8f), appear);
        }
        if (built.Branch != null)
            built.Branch.Tint.Value = Faded(DashTheme.GlyphInk(tone), appear * (enabled ? 0.85f : 0.4f));
    }

    private void UpdateCenter(BuiltItem? hovered, float shown, float delta)
    {
        var center = _center;
        if (center == null || center.Disc.IsDestroyed)
            return;
        bool own = hovered == null && !_closing && !center.Button.IsDestroyed;
        bool hubHover = own && center.Button.Hovered.Value;
        bool hubPress = hubHover && center.Button.Pushed.Value;
        center.Disc.Tint.Value = Faded(hubPress ? PlatePressed : hubHover ? PlateHover : HubRest, shown);
        center.Disc.OutlineColor.Value = Faded(hubHover ? DashTheme.Accent : Hairline, shown);
        center.Rail.Tint.Value = Faded(RailColor, shown);
        center.Title.Color.Value = Faded(DashTheme.TextMuted, shown);
        center.Label.Color.Value = Faded(DashTheme.Text, shown);

        center.Title.Content.Value = center.TitleText;

        string detail;
        bool lit = false;
        if (hovered != null)
        {
            var item = hovered.Item;
            center.Label.RichText.Value = hovered.Rich;
            center.Label.Content.Value = hovered.Content;
            if (ReferenceEquals(item, _previousWindow))
                detail = center.PreviousText;
            else if (ReferenceEquals(item, _nextWindow))
                detail = center.NextText;
            else if (ReferenceEquals(item, _back))
                detail = center.BackText;
            else if (item.IsToggle)
            {
                detail = ContextMenuText.Cached(item.IsToggled ? ContextMenuText.On : item.IsChoice ? ContextMenuText.Select : ContextMenuText.Off);
                lit = item.IsToggled;
            }
            else if (item.IsValue)
            {
                detail = ContextMenuDial.Percent(item.ReadValue!());
                lit = true;
            }
            else if (item.IsPad)
            {
                detail = item.Pad!.Describe(item.Pad.Clamp(item.Pad.Read!()), brief: true);
                lit = true;
            }
            else
                detail = ContextMenuText.Cached(LeadsOn(item) ? ContextMenuText.Open : ContextMenuText.Select);
            if (!string.IsNullOrEmpty(item.Detail))
                detail = item.Detail;
        }
        else
        {
            center.Label.RichText.Value = false;
            center.Label.Content.Value = ContextMenuText.Cached(HasPageHistory ? ContextMenuText.Back : ContextMenuText.Close);
            detail = center.WindowText;
        }
        center.Detail.Content.Value = detail;
        center.Detail.Color.Value = Faded(lit ? hovered!.Accent : DashTheme.TextDim, shown);

        // pointer arc swings the short way to the hovered item, fades out with no hover
        // lands exactly so a settled hover doesn't touch the mesh
        float target = hovered?.Item.AngleMiddle ?? center.FocusAngle;
        if (center.FocusShown <= 0f)
            center.FocusAngle = target;
        float turn = target - center.FocusAngle;
        turn -= MathF.Floor((turn + 180f) / 360f) * 360f;
        center.FocusAngle = MathF.Abs(turn) < 0.05f ? target : center.FocusAngle + turn * MathF.Min(1f, delta * 16f);
        center.FocusShown = MoveTowards(center.FocusShown, hovered != null ? 1f : 0f, delta * AnimationRate * 1.5f);
        center.Focus.AngleStart.Value = center.FocusAngle - FocusArc * 0.5f;
        center.Focus.Tint.Value = Faded(hovered?.Accent ?? DashTheme.Accent, shown * Smoother(center.FocusShown));
        LayoutBall(center, hovered, shown, delta);
    }

    // eases after the stick and fades in as it leaves rest, takes the lit item's colour and fills once armed -xlinka
    private void LayoutBall(BuiltCenter center, BuiltItem? hovered, float shown, float delta)
    {
        if (center.Ball.IsDestroyed || center.BallCore.IsDestroyed)
            return;
        var want = _closing ? float2.Zero : _ballWant;
        var gap = want - center.BallAt;
        float ease = 1f - MathF.Exp(-delta * 30f);
        center.BallAt = gap.x * gap.x + gap.y * gap.y < 0.01f ? want : center.BallAt + gap * ease;
        center.BallFade = MoveTowards(center.BallFade, _closing ? 0f : _ballShow, delta * AnimationRate * 2f);
        float fade = shown * Smoother(center.BallFade);
        var lit = hovered != null && ReferenceEquals(hovered.Item, _flickItem) ? hovered : null;
        bool armed = lit != null && ReferenceEquals(lit.Item, _stickTaken);
        var tone = lit?.Accent ?? DashTheme.Accent;
        CenterRect(center.BallRect, center.BallAt, new float2(BallRadius * 4f, BallRadius * 4f));
        center.Ball.OuterRadius.Value = BallRadius + (armed ? 1.5f : 0f);
        center.Ball.Tint.Value = Faded(armed ? tone : DashTheme.Text, fade);
        center.Ball.OutlineColor.Value = Faded(lit != null ? tone : DashTheme.AccentPressed, fade);
        center.BallCore.Tint.Value = Faded(armed ? DashTheme.Text : tone, fade);
    }

    private static color Faded(in color c, float shown) => new(c.r, c.g, c.b, c.a * shown);

    // theme colours are linear already, which is what the canvas takes -xlinka
    private static readonly color HubRest = Faded(DashTheme.Panel, 0.96f);
    private static readonly color PlateRest = Faded(DashTheme.Surface, 0.94f);
    private static readonly color OuterRest = Faded(DashTheme.Panel, 0.92f);
    private static readonly color PlateHover = color.Lerp(DashTheme.SurfaceHover, DashTheme.Accent, 0.12f);
    private static readonly color PlatePressed = DashTheme.SurfacePressed;
    private static readonly color Hairline = new(1f, 1f, 1f, 0.1f);
    private static readonly color RailColor = new(1f, 1f, 1f, 0.06f);
    // dial track is fully opaque, the few percent a plate lets through tints the dark ground with a bright sky behind
    private static readonly color TrackGround = new(PlateRest.r, PlateRest.g, PlateRest.b, 1f);

    // how much of its colour a plate takes at rest, under the pointer, and a toggle while off and while on
    private const float RestWash = 0.22f;
    private const float HoverWash = 0.32f;
    private const float OffWash = 0.1f;
    private const float ToggleWash = 0.45f;

    // red for destructive, an author's own tint as tinted, else the colour this window worked out for it
    public color ColourOf(ContextMenuItem item)
    {
        if (item.Destructive)
            return ActionColour.Destroy;
        if (AuthorTint(item) is { } tint)
            return tint;
        if (_colours.TryGetValue(item, out var worked))
            return worked;
        return ActionColour.Of(item.Colour ?? ActionColour.FromName(ContextMenuEntry.Plain(item.Label)));
    }

    // a grey or white tint is no colour, it gets one like an untinted item
    private static color? AuthorTint(ContextMenuItem item)
    {
        if (item.OutlineColor is not { Length: >= 3 } outline)
            return null;
        var tint = new color(outline[0], outline[1], outline[2], 1f);
        return ActionColour.TrySlot(tint, out _, out _) ? tint : null;
    }

    // every item shown on this window gets a colour no other one on it has. named actions go first and keep the one
    // assigned unless another named one already took it, the rest start from one picked by the label and move to the
    // free colour furthest from those taken. an author's tint is never moved, only kept clear of -xlinka
    private void ResolveColours(List<ContextMenuItem> shown)
    {
        _colours.Clear();
        var taken = new List<int>();
        foreach (var item in shown)
        {
            if (!item.Destructive && AuthorTint(item) is { } tint && ActionColour.TrySlot(tint, out int own, out bool red) && !red)
                taken.Add(own);
        }
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (var item in shown)
            {
                if (item.Destructive || item.Swatch || AuthorTint(item) != null || (item.Colour != null) != (pass == 0))
                    continue;
                int slot = FreeSlot(item.Colour ?? ActionColour.FromName(ContextMenuEntry.Plain(item.Label)), taken, pass == 0);
                taken.Add(slot);
                _colours[item] = ActionColour.Of(slot);
            }
        }
    }

    // a named colour stays put while free. otherwise the free colour furthest from every taken one, nearest the wanted
    // one on a tie. with all twelve taken, the least used
    private static int FreeSlot(int wanted, List<int> taken, bool named)
    {
        if (named && !taken.Contains(wanted))
            return wanted;
        int best = -1, bestApart = -1, bestNear = int.MaxValue;
        for (int slot = 0; slot < ActionColour.Count; slot++)
        {
            if (taken.Contains(slot))
                continue;
            int apart = int.MaxValue;
            foreach (int t in taken)
                apart = System.Math.Min(apart, System.Math.Abs(slot - t));
            int near = System.Math.Abs(slot - wanted);
            if (!named && apart >= 2 && slot == wanted)
                return slot;
            if (apart > bestApart || apart == bestApart && near < bestNear)
            {
                best = slot;
                bestApart = apart;
                bestNear = near;
            }
        }
        if (best >= 0)
            return best;
        int least = wanted, leastUsed = int.MaxValue;
        for (int slot = 0; slot < ActionColour.Count; slot++)
        {
            int used = taken.FindAll(t => t == slot).Count;
            if (used < leastUsed)
            {
                least = slot;
                leastUsed = used;
            }
        }
        return least;
    }

    // confirm menu opens on primary, left/trigger, also the select button. ignore selection till that press
    // is released or it picks an item on open
    // cleared the frame AFTER release so nothing on that release gets through -xlinka
    private bool _guardOpeningPress;
    private bool _openingPrimaryReleased;
    private bool _disableAutoClose;

    private void UpdateOpeningPressGuard()
    {
        if (!_guardOpeningPress) return;
        if (_openingPrimaryReleased)
        {
            _guardOpeningPress = false;
            return;
        }
        if (!OpeningHandPrimaryHeld())
            _openingPrimaryReleased = true;
    }

    private bool OpeningHandPrimaryHeld()
    {
        var side = CurrentContext?.Side;
        var userRoot = Slot?.ActiveUserRoot?.Slot;
        if (side == null || userRoot == null) return false;
        foreach (var hand in OwnParts.Components<Lumora.Core.Components.Interaction.HandTool>(userRoot))
            if (hand.Side.Value == side) return hand.PrimaryHeld;
        return false;
    }

    // closes when the pointer goes EdgeMargin past the outermost control, no button needed. set on each layout
    private float _edgeRadius = EdgeMin;
    private float _openTime;
    // screen = edge-close arms once the pointer reaches the controls or a ring opened out of reach shuts at once
    // headset = armed from the start
    private bool _edgeArmed;

    private void UpdateEdgeClose(float delta)
    {
        if (!_shown || _canvasSlot == null || _canvasSlot.IsDestroyed)
            return;

        if (_disableAutoClose)
            return;

        // a drag that runs on past the edge is still the pad's
        if (_pad is { Dragging: true })
            return;

        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        // 0.35s grace so it doesn't dismiss while settling
        _openTime += delta;
        if (_openTime < 0.35f)
            return;

        // pointing away from the plane counts as leaving
        if (!TryAimPoint(out var point, out bool behind))
        {
            if (behind && _edgeArmed)
                Close();
            return;
        }
        float reach = MathF.Sqrt(point.x * point.x + point.y * point.y);
        if (reach <= _edgeRadius - EdgeMargin)
            _edgeArmed = true;
        else if (reach > _edgeRadius && _edgeArmed)
            Close();
    }

    // pointer ray hit on the ring plane, canvas units from the ring centre
    // false with no ray, behind set when it points away from the plane
    private bool TryAimPoint(out float2 point, out bool behind)
    {
        point = float2.Zero;
        behind = false;
        if (_canvasSlot == null || _canvasSlot.IsDestroyed)
            return false;

        Slot? rayOrigin = CurrentContext?.Pointer;
        if (rayOrigin == null || rayOrigin.IsDestroyed)
            rayOrigin = Slot?.ActiveUserRoot?.HeadSlot;
        if (rayOrigin == null || rayOrigin.IsDestroyed)
            return false;

        // CAST ray, under an external camera the exposed ray is re-anchored at the hand
        // and crosses this plane elsewhere, often behind it, slamming the bloody menu shut -xlinka
        float3 origin, direction;
        var laser = rayOrigin.GetComponent<Interaction.InteractionBeam>();
        var input = Engine.Current?.InputInterface;
        if (input?.IsVRActive == false && input.CursorFree && input.DesktopCursorRayValid
            && TryDesktopView(out var viewPosition, out var viewRotation))
        {
            // the menu already followed the view this update, use the same view for the pointer
            // or walking makes last frame's cast look like the cursor left the ring -xlinka
            origin = viewPosition;
            direction = viewRotation * (input.DesktopCameraRotation.Inverse * input.DesktopCursorRayDirection);
        }
        else if (laser != null)
        {
            origin = laser.CastOrigin;
            direction = laser.CastDirection;
        }
        else
        {
            origin = rayOrigin.GlobalPosition;
            direction = rayOrigin.GlobalRotation * float3.Backward;
        }

        var planeNormal = _canvasSlot.GlobalRotation * float3.Forward;
        float denom = float3.Dot(direction, planeNormal);
        if (MathF.Abs(denom) < 1e-4f)
            return false;

        float t = float3.Dot(_canvasSlot.GlobalPosition - origin, planeNormal) / denom;
        if (t < 0f)
        {
            behind = true;
            return false;
        }

        var local = _canvasSlot.GlobalPointToLocal(origin + direction * t);
        point = new float2(local.x, local.y);
        return true;
    }

    // dial follows the stick while pushed and the pointer anywhere past the hub
    // value is written live while turning, not on release
    private void UpdateDialInput()
    {
        var dial = _dial;
        if (dial == null || !_shown || _closing || _canvasSlot == null || _canvasSlot.IsDestroyed)
            return;
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;
        var item = dial.Item;
        item.Refresh?.Invoke(item);
        if (!item.IsEnabled || !item.IsValue)
        {
            PopPage();
            return;
        }

        float current = ContextMenuDial.Clamp01(item.ReadValue!());
        float? wanted = null;
        dial.Turning = false;
        var side = CurrentContext?.Side;
        var actions = Engine.Current?.InputInterface?.Actions;
        if (side != null && actions != null && HasStick(side.Value))
        {
            var push = actions.Interaction(side.Value).Stick.Value;
            float magnitude = MathF.Sqrt(push.x * push.x + push.y * push.y);
            if (magnitude >= FlickEngageThreshold)
            {
                float angle = ContextMenuDial.AngleAt(push.x, push.y);
                // pushed from rest straight into the gap is aiming at the back pill there and turns nothing, let go to
                // take it. a stick already going round that runs into the gap still stops at the end like before -xlinka
                bool inGap = ContextMenuDial.Wrap(angle - DialGap + 180f) - 180f is > -DialGapAim and < DialGapAim;
                if (inGap && (dial.StickFresh || dial.AimingBack))
                {
                    dial.AimingBack = true;
                    _flickItem = _back;
                }
                else
                {
                    if (dial.AimingBack)
                    {
                        dial.AimingBack = false;
                        _flickItem = null;
                    }
                    dial.StickFresh = false;
                    dial.Turning = dial.Stick.IsArmed;
                    wanted = dial.Stick.Point(angle);
                }
            }
            else if (magnitude <= FlickReleaseThreshold)
            {
                if (dial.AimingBack)
                {
                    dial.AimingBack = false;
                    _flickItem = null;
                    Select(_back, null, null);
                    return;
                }
                dial.Stick.Centre();
                dial.StickFresh = true;
            }
        }
        dial.Aimed = false;
        if (!dial.Turning && TryAimPoint(out var point, out _))
        {
            float radius = MathF.Sqrt(point.x * point.x + point.y * point.y);
            if (radius < DialFollow)
            {
                dial.Pointer.Centre();
            }
            else if (radius <= _edgeRadius)
            {
                wanted = dial.Pointer.Point(ContextMenuDial.AngleAt(point.x, point.y));
                dial.Aimed = dial.Pointer.IsArmed;
            }
        }

        if (wanted is not float value || MathF.Abs(value - current) < 1e-4f)
            return;
        (dial.Turning ? dial.Pointer : dial.Stick).Yield();
        item.WriteValue!(value);
        // haptic tick every tenth, firmer one at either end
        if ((value <= 0f || value >= 1f) && current > 0f && current < 1f)
            PulseHand(TouchHaptics.Medium);
        else if ((int)MathF.Floor(value * 10f + 1e-4f) != (int)MathF.Floor(current * 10f + 1e-4f))
            PulseHand(TouchHaptics.Light);
    }

    // dot follows a press on the pad via DragPad. with nothing holding it the stick steers it
    // faster the further its pushed, stays put once the stick rests
    private void UpdatePadInput(float delta)
    {
        var pad = _pad;
        if (pad == null || !_shown || _closing || _canvasSlot == null || _canvasSlot.IsDestroyed)
            return;
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;
        var item = pad.Item;
        item.Refresh?.Invoke(item);
        if (!item.IsEnabled || !item.IsPad)
        {
            PopPage();
            return;
        }
        pad.Steering = false;
        // canvas dropped the press without a release, still let the dot go
        if (pad.Dragging && (pad.Surface.IsDestroyed || !pad.Surface.Pushed.Value))
            pad.Dragging = false;
        if (pad.Dragging)
            return;
        var side = CurrentContext?.Side;
        var actions = Engine.Current?.InputInterface?.Actions;
        if (side == null || actions == null || !HasStick(side.Value))
            return;
        var push = actions.Interaction(side.Value).Stick.Value;
        float magnitude = MathF.Sqrt(push.x * push.x + push.y * push.y);
        var spec = pad.Spec;
        var at = spec.Clamp(spec.Read!());
        // the stick steers the dot everywhere, so back is pushing on down against the bottom edge, toward the back disc
        // under the pad, and holding it there. the disc fills while it counts. a pad that never moves down counts at once
        // -xlinka
        bool down = magnitude >= FlickEngageThreshold && push.y < -0.8f * magnitude;
        if (down && (spec.Max.y <= spec.Min.y || at.y <= spec.Min.y + 0.001f))
        {
            pad.BackHold += delta;
            if (pad.BackHold >= PadBackHold)
            {
                pad.BackHold = 0f;
                PopPage();
                return;
            }
        }
        else
        {
            pad.BackHold = 0f;
        }
        if (magnitude <= PadStickRest)
            return;
        float speed = PadStickSpeed * MathF.Min(1f, (magnitude - PadStickRest) / (1f - PadStickRest)) / magnitude;
        pad.Steering = true;
        MovePad(pad, new float2(at.x + push.x * speed * delta, at.y + push.y * speed * delta));
    }

    // dot goes to the press point, clamped at the edge
    private void DragPad(BuiltPad pad, UIInteractionContext context)
    {
        if (!ReferenceEquals(pad, _pad) || _closing || pad.Ground.IsDestroyed)
            return;
        var point = context.PointIn(pad.Ground.Slot);
        MovePad(pad, pad.Spec.Snap(new float2(point.x / PadTravel, point.y / PadTravel)));
    }

    // haptic tick on landing on or crossing a centre line, firmer one at an edge
    private void MovePad(BuiltPad pad, float2 wanted)
    {
        var spec = pad.Spec;
        if (spec.Read == null || spec.Write == null)
            return;
        var current = spec.Clamp(spec.Read());
        wanted = spec.Clamp(wanted);
        if (MathF.Abs(wanted.x - current.x) < 1e-4f && MathF.Abs(wanted.y - current.y) < 1e-4f)
            return;
        spec.Write(wanted);
        if (Arrives(wanted.x, current.x) || Arrives(wanted.y, current.y))
            PulseHand(TouchHaptics.Medium);
        else if (Lands(wanted.x, current.x) || Lands(wanted.y, current.y))
            PulseHand(TouchHaptics.Light);
    }

    private static bool Arrives(float now, float was) => MathF.Abs(now) >= 1f && MathF.Abs(was) < 1f;

    private static bool Lands(float now, float was) => now == 0f && was != 0f || now * was < 0f;

    // the summoning hands stick moves the ball out of the hub the way its pushed. past StickAim the item that way
    // lights, past StickArm it is armed and the stick springing back takes it. a toggle keeps the ring up so the next
    // flick takes it back
    // the ring holds that stick while up via UpdateStickHold so the flick never walks or snap turns -xlinka
    private void UpdateFlickSelect(float delta)
    {
        // a dial or pad owns the stick, its back pill takes its own gesture
        if (!_shown || _builtItems.Count == 0 || _dial != null || _pad != null)
            return;

        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var side = CurrentContext?.Side;
        if (side == null)
            return;

        var actions = Engine.Current?.InputInterface?.Actions;
        if (actions == null || !HasStick(side.Value))
        {
            if (_flickItem != null)
                SetFlickItem(null);
            ResetStick();
            return;
        }

        var stick = actions.Interaction(side.Value).Stick.Value;
        float magnitude = MathF.Sqrt(stick.x * stick.x + stick.y * stick.y);
        if (!_stickArmed)
        {
            if (magnitude > FlickReleaseThreshold)
                return;
            _stickArmed = true;
        }

        float reach = System.Math.Clamp((magnitude - BallRest) / (1f - BallRest), 0f, 1f);
        _ballShow = System.Math.Clamp(reach * 4f, 0f, 1f);
        _ballWant = reach > 0f ? new float2(stick.x, stick.y) * (reach * (_center?.BallTravel ?? 0f) / magnitude) : float2.Zero;
        // stick up = top item, same clockwise-from-right angles as the arc layout
        float angle = MathF.Atan2(-stick.y, stick.x) * (180f / MathF.PI);

        if (magnitude >= StickArm)
        {
            var item = FindItemAtAngle(angle);
            if (item != null && !ReferenceEquals(item, _stickTaken))
                PulseHand(TouchHaptics.Light);
            _stickTaken = item;
            _stickBack = 0f;
            _stickBackSeen = false;
            _flickItem = item;
            return;
        }

        if (magnitude <= FlickReleaseThreshold)
        {
            var taken = _stickTaken;
            _stickTaken = null;
            _flickItem = null;
            if (taken != null)
                Select(taken, null, null);
            return;
        }

        if (_stickTaken != null)
        {
            // the update it first drops under StickArm says nothing about speed, the drop can be anywhere in it -xlinka
            if (_stickBackSeen)
                _stickBack += delta;
            _stickBackSeen = true;
            if (_stickBack <= FlickWindow)
                return;
            _stickTaken = null;
        }

        bool aiming = magnitude >= (_flickItem != null ? StickAimOff : StickAim);
        SetFlickItem(aiming ? FindItemAtAngle(angle) : null);
    }

    private void ResetStick()
    {
        _stickArmed = false;
        _stickTaken = null;
        _stickBack = 0f;
        _stickBackSeen = false;
        _ballWant = float2.Zero;
        _ballShow = 0f;
    }

    // nearest action by direction on either row, so gaps are never a dead zone. pressable items only
    private ContextMenuItem? FindItemAtAngle(float angle)
    {
        ContextMenuItem? best = null;
        float bestDistance = float.MaxValue;
        foreach (var built in _builtItems)
        {
            var item = built.Item;
            if (!item.IsEnabled || built.Button == null)
                continue;
            float distance = MathF.Abs(angle - item.AngleMiddle);
            distance -= MathF.Floor(distance / 360f) * 360f;
            distance = MathF.Min(distance, 360f - distance);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = item;
            }
        }
        return best;
    }

    // flicked item draws like a hovered one, LayoutVisuals reads it
    private void SetFlickItem(ContextMenuItem? item)
    {
        if (item != null && !ReferenceEquals(item, _flickItem))
            PulseHand(TouchHaptics.Light);
        _flickItem = item;
    }

    // ── The summoning hand's stick ──────────────────────────────────────────

    // holds only the controls bound to the hand's flick action, at the hand's priority. walking below reads centred
    // taken once at rest after opening, kept past close until back at rest, so the picking release never turns or
    // walks -xlinka
    private const float StickRest = 0.15f;
    // counted in input passes, not time, so one long hitch can't let a held stick through
    private const int StickHoldStalePasses = 30;

    private static readonly Input.Chirality[] StickHands = { Input.Chirality.Left, Input.Chirality.Right };

    // one bit per held hand stick. written on world update, read by the input pass
    private int _stickHands;
    private int _stickPassesSinceStep;
    private Input.Actions.InputBindingMap? _stickMap;

    private static int StickBit(Input.Chirality side)
        => side == Input.Chirality.Left ? 1 : side == Input.Chirality.Right ? 2 : 0;

    // headset = once the ring holds it. screen = a pad owns the stick while up and the view stays still via
    // SuppressLocomotion
    private bool HasStick(Input.Chirality side)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive)
            return true;
        return (System.Threading.Volatile.Read(ref _stickHands) & StickBit(side)) != 0;
    }

    private void UpdateStickHold()
    {
        var input = Engine.Current?.InputInterface;
        var map = input?.Actions;
        int hands = System.Threading.Volatile.Read(ref _stickHands);
        if (map == null)
        {
            hands = 0;
        }
        else
        {
            int wanted = 0;
            if (_shown && input!.IsVRActive && World != null && World.Focus != World.WorldFocus.Background
                && Slot?.ActiveUserRoot?.ActiveUser == World.LocalUser && CurrentContext?.Side is Input.Chirality side)
                wanted = StickBit(side);
            foreach (var hand in StickHands)
            {
                int bit = StickBit(hand);
                bool atRest = map.Interaction(hand).Stick.Value.Length <= StickRest;
                if ((wanted & bit) != 0)
                {
                    if (atRest)
                        hands |= bit;
                }
                else if (atRest)
                {
                    hands &= ~bit;
                }
            }
        }
        System.Threading.Volatile.Write(ref _stickPassesSinceStep, 0);
        System.Threading.Volatile.Write(ref _stickHands, hands);
        BindStickHold(hands != 0 ? map : null);
    }

    private void DropStickHold()
    {
        System.Threading.Volatile.Write(ref _stickHands, 0);
        BindStickHold(null);
    }

    private void BindStickHold(Input.Actions.InputBindingMap? map)
    {
        if (ReferenceEquals(map, _stickMap))
            return;
        if (_stickMap != null)
            _stickMap.BeforeEvaluate -= HoldSticks;
        _stickMap = map;
        if (map != null)
            map.BeforeEvaluate += HoldSticks;
    }

    // in the input pass, before any action is read
    // a hold lapses a pass after the last request, so renew every pass
    private void HoldSticks()
    {
        var map = _stickMap;
        int hands = System.Threading.Volatile.Read(ref _stickHands);
        if (map == null || hands == 0)
            return;
        if (System.Threading.Interlocked.Increment(ref _stickPassesSinceStep) > StickHoldStalePasses
            || IsDestroyed || !Enabled.Value || World == null || World.Focus == World.WorldFocus.Background)
            return;
        foreach (var hand in StickHands)
        {
            if ((hands & StickBit(hand)) == 0)
                continue;
            var actions = map.Interaction(hand);
            var bindings = actions.Stick.Bindings;
            for (int i = 0; i < bindings.Count; i++)
                map.HoldControl(actions.Set, bindings[i].Control);
        }
    }

    // release this same state, a world switch while up frees the wrong worlds and leaves this ones locomotion off
    // -xlinka
    private UserInputState? _heldState;

    private UserInputState? OwnInputState()
        => Slot?.ActiveUserRoot?.Slot?.GetComponent<UserInputState>() ?? UserInputState.ForFocusedLocalUser;

    private void SuppressLocomotion()
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive
            && input.Actions?.HintDevice != Lumora.Core.Input.Actions.InputDeviceKind.Gamepad)
        {
            input.SetCursorFree(this, true);
            _cursorFreed = true;
        }

        // headset takes nothing here, the stick is held in the action map by UpdateStickHold
        // walking, turning and the other hand keep working
        if (Engine.Current?.InputInterface?.VR_Active == true)
            return;

        var state = OwnInputState();
        if (state == null)
            return;
        if (_heldState != null && !ReferenceEquals(_heldState, state))
            ReleaseLocomotionSuppression();
        _heldState = state;

        state.SetViewHeld(this, true);
    }

    private bool _cursorFreed;

    private void ReleaseLocomotionSuppression()
    {
        if (_cursorFreed)
        {
            _cursorFreed = false;
            Engine.Current?.InputInterface?.SetCursorFree(this, false);
        }

        var state = _heldState;
        _heldState = null;
        state?.SetDesktopInputSuppressed(this, false);
        state?.SetViewHeld(this, false);
    }

    // visual, a replicated Helio canvas only the owner builds and drives

    private void PositionMenu(Slot? pointer)
    {
        EnsureVisualRoot();
        _placing = false;
        _viewPinned = false;

        var head = Slot.ActiveUserRoot?.HeadSlot;
        var input = Engine.Current?.InputInterface;
        bool vrActive = input?.VR_Active == true;

        // external is published per frame, the free-cam flag is written in the mode switch so never a frame stale
        // either one anchors on the camera, the head branch opens the ring at the body metres behind the lens -xlinka
        bool freeCam = !vrActive
            && input?.DesktopCameraPoseValid == true
            && UserInputState.FocusedFreeCamActive;

        // viewpoint the menu opens in front of. first person = head, third person and free-cam = a camera elsewhere
        // the parked head there puts the menu off screen or inside the avatar's skull, unclickable -xlinka
        bool external = freeCam || input?.DesktopExternalCameraAim == true;
        bool hasView = external || head != null;
        float3 viewPosition = external ? input!.DesktopCameraPosition : (head?.GlobalPosition ?? float3.Zero);
        floatQ viewRotation = external ? input!.DesktopCameraRotation : (head?.GlobalRotation ?? floatQ.Identity);

        // VR, a hands length past the pointer, eased onto the hand while opening by TrackPointer
        if (vrActive && pointer != null && !pointer.IsDestroyed)
        {
            _menuRoot.LocalScale.Value = float3.One * HeadsetScale;
            if (TryPointerPose(pointer, hasView ? viewPosition : pointer.GlobalPosition, out var position, out var rotation))
            {
                _menuRoot.GlobalPosition = position;
                _menuRoot.GlobalRotation = rotation;
                _placing = true;
            }
            return;
        }

        if (hasView && !vrActive)
        {
            float scale = freeCam ? 1f : (Slot.ActiveUserRoot?.GlobalScale ?? 1f);
            _screenSpot = OpenSpot(input, viewRotation);
            _viewDepth = 0.5f * scale;
            _viewPinned = true;
            PinToView();
            return;
        }

        // headset with no pointer goes in front of the head
        if (hasView)
        {
            float scale = freeCam ? 1f : (Slot.ActiveUserRoot?.GlobalScale ?? 1f);
            float distance = 0.5f * scale;
            _menuRoot.GlobalPosition = viewPosition + viewRotation * float3.Backward * distance;
            if (Utility.UserFacing.TryLookRotation(
                    _menuRoot.GlobalPosition, viewPosition, viewRotation * float3.Up, yawOnly: false, out var facing))
            {
                _menuRoot.GlobalRotation = facing;
            }
            float parentScale = MathF.Max(Slot.GlobalScale.x, 1e-4f);
            _menuRoot.LocalScale.Value = float3.One * (1.5f * EngineSettings.ContextMenuSizeVR * distance / parentScale);
            return;
        }

        if (pointer != null && !pointer.IsDestroyed
            && TryPointerPose(pointer, pointer.GlobalPosition, out var fallbackPosition, out var fallbackRotation))
        {
            _menuRoot.LocalScale.Value = float3.One;
            _menuRoot.GlobalPosition = fallbackPosition;
            _menuRoot.GlobalRotation = fallbackRotation;
        }
    }

    // OpenDistance past the tip along the beam, facing halfway between the beam and the eye line
    // tipped toward the summoning hand but readable from the head, kept upright, doesn't roll with the wrist -xlinka
    private bool TryPointerPose(Slot pointer, in float3 eye, out float3 position, out floatQ rotation)
    {
        var beam = (pointer.GlobalRotation * float3.Backward).Normalized;
        float scale = Slot.ActiveUserRoot?.GlobalScale ?? 1f;
        position = pointer.GlobalPosition + beam * (OpenDistance * scale);
        var sight = position - eye;
        var facing = sight.LengthSquared > 1e-8f ? (beam + sight.Normalized) : beam;
        if (facing.LengthSquared < 1e-8f)
            facing = beam;
        facing = facing.Normalized;
        var up = (Slot.ActiveUserRoot?.Slot.GlobalRotation ?? floatQ.Identity) * float3.Up;
        return Utility.UserFacing.TryLookRotation(position, position - facing, up, yawOnly: false, out rotation);
    }

    // eases onto the moving hand while opening, once open it stays put and rides with the user
    // keeps the open lerp to the sixth power of its old spot each frame, follows closely at first and stops by fully
    // open -xlinka
    private void TrackPointer()
    {
        var pointer = CurrentContext?.Pointer;
        var head = Slot.ActiveUserRoot?.HeadSlot;
        if (_menuRoot == null || _menuRoot.IsDestroyed || pointer == null || pointer.IsDestroyed || head == null)
        {
            _placing = false;
            return;
        }
        if (!TryPointerPose(pointer, head.GlobalPosition, out var position, out var rotation))
            return;
        float keep = MathF.Pow(_openLerp, 6f);
        _menuRoot.GlobalPosition = float3.Lerp(position, _menuRoot.GlobalPosition, keep);
        _menuRoot.GlobalRotation = floatQ.Slerp(rotation, _menuRoot.GlobalRotation, keep);
    }

    // DESKTOP: THE RING STAYS IN VIEW
    // pinned in view space, in user space a camera switch takes it out of sight and the edge close shuts it -xlinka
    private bool _viewPinned;
    // where on the window the ring sits, a share of the half window out from the middle with x right and y up, and how
    // deep in view space in metres. kept in window terms so a lens change under it, a zoom easing out as it opens,
    // leaves it on the same spot - xlinka
    private float2 _screenSpot;
    private float _viewDepth = 0.5f;
    // a canvas unit is 1.5 mm per metre of distance at size 1 and the stock lens so the ring keeps one screen size
    // FitRadius = largest ring a page can make with the outer row, so one opened near the window edge pulls in far
    // enough to show whole
    private const float DesktopScalePerMetre = 1.5f;

    private static float FitRadius
        => MathF.Max(RingFor(EngineSettings.ContextMenuItems), RingMax) + PlateSize * 0.5f + OuterGap + OuterThickness;

    // slope of the lens the window is drawn with now, a zoom and a camera that took the view included - xlinka
    private static float LensSlope(Input.InputInterface? input)
        => MathF.Tan(System.Math.Clamp(input?.DesktopCameraFovY ?? 75f, 1f, 179f) * 0.5f * (MathF.PI / 180f));

    // menu scale per metre of depth on a screen. the size setting at the stock lens, grown by the slope of a wider one
    // so the ring covers the same share of the window at any field of view. it follows the lens drawn now rather than
    // the field of view setting, so a zoom or a camera with its own lens never blows it up or shrinks it - xlinka
    private static float ScreenScalePerMetre(Input.InputInterface? input)
        => DesktopScalePerMetre * EngineSettings.ContextMenuSize * LensSlope(input) / ReferenceSlope * HandheldGrowth(input);

    // a phone grows the ring as much as it grows the dash, short of the largest page running off the window - xlinka
    private static float HandheldGrowth(Input.InputInterface? input)
    {
        float compact = Input.HandheldScreen.Compact(input, UserspaceDashboard.DesignWidth, UserspaceDashboard.DesignHeight, layoutFloor: false);
        if (compact >= 1f)
            return 1f;
        float reach = FitRadius * CanvasScale * DesktopScalePerMetre * EngineSettings.ContextMenuSize * LensSlope(input) / ReferenceSlope;
        float fits = reach > 0f ? 0.92f * LensSlope(input) / reach : 1f;
        return MathF.Max(1f, MathF.Min(1f / compact, fits));
    }

    // headset menu scale, a palm across at size 1 - xlinka
    private static float HeadsetScale => HeadsetRingScale * EngineSettings.ContextMenuSizeVR;

    // desktop eye = the camera while its detached, third person, free cam, a view taken by something worn or
    // returning to the head, else the head
    private bool TryDesktopView(out float3 position, out floatQ rotation)
    {
        var input = Engine.Current?.InputInterface;
        bool external = input != null && !input.VR_Active && input.DesktopCameraPoseValid
            && (input.DesktopExternalCameraAim || UserInputState.FocusedFreeCamActive);
        if (external)
        {
            position = input!.DesktopCameraPosition;
            rotation = input.DesktopCameraRotation;
            return true;
        }
        var head = Slot.ActiveUserRoot?.HeadSlot;
        position = head?.GlobalPosition ?? float3.Zero;
        rotation = head?.GlobalRotation ?? floatQ.Identity;
        return head != null && !head.IsDestroyed;
    }

    // window spot to open at, under the free mouse arrow if theres one else the crosshair
    // then pulled in till the largest ring fits the window
    private static float2 OpenSpot(Input.InputInterface? input, in floatQ viewRotation)
    {
        if (input == null)
            return float2.Zero;
        float tanY = LensSlope(input);
        float tanX = tanY * input.DesktopViewportAspect;
        float x = 0f;
        float y = 0f;
        if (input.CursorFree && input.DesktopCursorRayValid)
        {
            float3 through = viewRotation.Inverse * input.DesktopCursorRayDirection;
            if (through.z < -0.05f)
            {
                x = through.x / -through.z / tanX;
                y = through.y / -through.z / tanY;
            }
        }
        // ring reach as a slope off the line of sight, distance-independent since the ring scales with distance
        float reach = FitRadius * CanvasScale * ScreenScalePerMetre(input);
        float limitX = MathF.Max(1f - reach / tanX, 0f);
        float limitY = MathF.Max(1f - reach / tanY, 0f);
        return new float2(System.Math.Clamp(x, -limitX, limitX), System.Math.Clamp(y, -limitY, limitY));
    }

    private void PinToView()
    {
        if (!_viewPinned || _menuRoot == null || _menuRoot.IsDestroyed)
            return;
        var input = Engine.Current?.InputInterface;
        if (input?.VR_Active == true)
        {
            _viewPinned = false;
            return;
        }
        if (!TryDesktopView(out var viewPosition, out var viewRotation))
            return;

        float tanY = LensSlope(input);
        float tanX = tanY * (input?.DesktopViewportAspect ?? 16f / 9f);
        float depth = MathF.Max(_viewDepth, 0.001f);
        var parent = _menuRoot.Parent;
        float3 position = viewPosition + viewRotation * new float3(_screenSpot.x * tanX * depth, _screenSpot.y * tanY * depth, -depth);
        float3 localPosition = parent != null ? parent.GlobalPointToLocal(position) : position;
        floatQ localRotation = parent != null ? parent.GlobalRotationToLocal(viewRotation) : viewRotation;
        float parentScale = MathF.Max(Slot.GlobalScale.x, 1e-4f);
        // screen size follows depth so an off-centre ring fits the same edge margin -xlinka
        float3 localScale = float3.One * (ScreenScalePerMetre(input) * depth / parentScale);

        if ((localPosition - _menuRoot.LocalPosition.Value).LengthSquared > 1e-10f)
            _menuRoot.LocalPosition.Value = localPosition;
        float dot = MathF.Abs(floatQ.Dot(localRotation, _menuRoot.LocalRotation.Value));
        if (1f - dot > 1e-9f)
            _menuRoot.LocalRotation.Value = localRotation;
        if ((localScale - _menuRoot.LocalScale.Value).LengthSquared > 1e-10f)
            _menuRoot.LocalScale.Value = localScale;
    }

    private void EnsureVisualRoot()
    {
        if (_menuRoot != null && !_menuRoot.IsDestroyed)
            return;

        // faced once on open, scale only anim, per frame re-facing lags the body a frame and jitters like shit moving
        using (World.EnterLocalUserAllocation())
        {
            _menuRoot = Slot.AddSlot("ContextMenu");
            _menuRoot.Persistent.Value = false;
            _font = _menuRoot.AttachComponent<FontProvider>();
            _font.URL.Value = DashTheme.FontSemibold;
        }
        _icons.Clear();
    }

    private sealed class BuiltItem
    {
        public ContextMenuItem Item = null!;
        public bool Outer;
        public float2 Direction;
        public Button? Button;
        public RoundedPanel? Plate;
        public RectTransform? PlateRect;
        public ArcSegment? Arc;
        public Text? Label;
        public Image? Icon;
        public bool HasIcon;
        public RoundedPanel? Status;
        public RoundedPanel? ValueTrack;
        public RoundedPanel? ValueFill;
        public RectTransform? ValueFillRect;
        public RoundedPanel? PadFrame;
        public RoundedPanel? PadSpot;
        public RectTransform? PadSpotRect;
        public Image? Branch;
        public RoundedPanel? Knob;
        public RectTransform? KnobRect;
        // what the pip was built as, a switch or a choice dot. a change remakes the ring
        public bool Switch;
        public bool Choice;
        // eases to 1 while the toggle is on, the plate lights and the knob slides with it
        public float On;
        public color Accent;
        public bool Hovered;
        public float Hover;
        public bool Rich;
        public string Content = "";
    }

    private sealed class BuiltCenter
    {
        public ArcSegment Disc = null!;
        public ArcButton Button = null!;
        public ArcSegment Rail = null!;
        public ArcSegment Focus = null!;
        public Text Title = null!;
        public Text Label = null!;
        public Text Detail = null!;
        public float FocusAngle;
        public float FocusShown;
        public ArcSegment Ball = null!;
        public ArcSegment BallCore = null!;
        public RectTransform BallRect = null!;
        // furthest the ball goes from the middle, short of the plates -xlinka
        public float BallTravel;
        public float2 BallAt;
        public float BallFade;
        public string TitleText = "";
        public string WindowText = "";
        public string PreviousText = "";
        public string NextText = "";
        public string BackText = "";
    }

    private sealed class BuiltDial
    {
        public ContextMenuItem Item = null!;
        public CircularSlider Control = null!;
        public readonly ContextMenuDial.Follower Pointer = new();
        public readonly ContextMenuDial.Follower Stick = new();
        public float Grip;
        public bool Aimed;
        public bool Turning;
        // a fresh push into the gap aims at back, crossing it mid turn stops at the end - xlinka
        public bool StickFresh = true;
        public bool AimingBack;
    }

    private sealed class BuiltPad
    {
        public ContextMenuItem Item = null!;
        public ContextMenuPad Spec = null!;
        public PointerElement Surface = null!;
        public RoundedPanel Ground = null!;
        public RoundedPanel Across = null!;
        public RoundedPanel Upright = null!;
        public RoundedPanel GuideX = null!;
        public RoundedPanel GuideY = null!;
        public RectTransform GuideXRect = null!;
        public RectTransform GuideYRect = null!;
        // four ways only, up right down left
        public readonly RoundedPanel?[] Reach = new RoundedPanel?[4];
        public readonly RectTransform?[] ReachRects = new RectTransform?[4];
        public RectTransform DotRect = null!;
        public ArcSegment Dot = null!;
        public ArcSegment Core = null!;
        // up, right, down, left, where the item names them
        public readonly Text?[] Ways = new Text?[4];
        public Text Title = null!;
        public Text Value = null!;
        public ArcSegment Back = null!;
        public ArcButton BackButton = null!;
        public Image BackIcon = null!;
        public float2 Shown;
        public float Grip;
        public bool Dragging;
        public bool Steering;
        // seconds the stick has pushed down against the bottom edge
        public float BackHold;
        public ArcSegment BackProgress = null!;
    }

    private readonly struct Placed
    {
        public readonly ContextMenuItem Item;
        public readonly bool Outer;
        public readonly float Angle;
        public readonly float Arc;

        public Placed(ContextMenuItem item, bool outer, float angle, float arc)
        {
            Item = item;
            Outer = outer;
            Angle = angle;
            Arc = arc;
        }
    }

    private sealed class Arrangement
    {
        public readonly List<Placed> Items = new();
        public float Ring = RingMin;
        public float OuterInner;
        public float OuterOuter;
        public float Edge = EdgeMin;
        public int Window;
        public int Windows = 1;
    }

    private Arrangement Arrange(ContextMenuPage page, int window)
    {
        var result = new Arrangement();
        var history = new List<ContextMenuItem>();
        var primary = new List<ContextMenuItem>();
        foreach (var item in page.Items)
        {
            if (!HasPageHistory && item.Group == ContextMenuGroup.History && history.Count < 2)
                history.Add(item);
            else
                primary.Add(item);
        }
        if (primary.Count == 0)
        {
            primary.AddRange(history);
            history.Clear();
        }
        bool back = WantsBack(page);
        if (back)
            _back.Label = ContextMenuText.Cached(ContextMenuText.Back);

        int limit = System.Math.Max(1, EngineSettings.ContextMenuItems);
        int windows = System.Math.Max(1, (primary.Count + limit - 1) / limit);
        int per = (primary.Count + windows - 1) / windows;
        window = System.Math.Clamp(window, 0, windows - 1);
        int first = window * per;
        int count = System.Math.Min(per, primary.Count - first);
        result.Window = window;
        result.Windows = windows;

        float ring = RingFor(count);
        float step = 360f / System.Math.Max(count, 1);
        float start = history.Count > 0 || back ? 270f + step * 0.5f : 270f;
        result.Ring = ring;
        for (int i = 0; i < count; i++)
            result.Items.Add(new Placed(primary[first + i], false, Wrap(start + step * i), step));

        // preferred angles a few degrees either side of straight up/down, inside the gap the plates leave
        var outer = new List<(ContextMenuItem Item, float Prefer)>();
        for (int i = 0; i < history.Count; i++)
            outer.Add((history[i], history.Count == 1 ? 270f : 262f + 16f * i));
        if (back)
            outer.Add((_back, 270f));
        if (windows > 1)
        {
            outer.Add((_previousWindow, 98f));
            outer.Add((_nextWindow, 82f));
        }

        float reach = ring + PlateReach;
        if (outer.Count > 0)
        {
            result.OuterInner = ring + PlateReach + OuterGap;
            result.OuterOuter = result.OuterInner + OuterThickness;
            float middle = (result.OuterInner + result.OuterOuter) * 0.5f;
            float length = OuterLength / middle * (180f / MathF.PI);
            var angles = OuterAngles(outer, count, start, length + 4f);
            float closest = 360f;
            for (int i = 0; i < angles.Length; i++)
            {
                for (int j = i + 1; j < angles.Length; j++)
                {
                    float apart = MathF.Abs(angles[i] - angles[j]);
                    closest = MathF.Min(closest, MathF.Min(apart, 360f - apart));
                }
            }
            float arc = MathF.Min(length, closest - 3f);
            // back carries its word next to the arrow so it gets a longer pill, nothing else shares the top gap
            float backArc = MathF.Max(arc, BackLength / middle * (180f / MathF.PI));
            for (int i = 0; i < outer.Count; i++)
                result.Items.Add(new Placed(outer[i].Item, true, angles[i], ReferenceEquals(outer[i].Item, _back) ? backArc : arc));
            reach = result.OuterOuter;
        }
        result.Edge = MathF.Max(EdgeMin, reach + EdgeMargin);
        return result;
    }

    // a page the ring went into, not a dial or pad since those come with a back, not opted out and not already
    // carrying the content's own way back
    private bool WantsBack(ContextMenuPage page)
        => HasPageHistory && page.Dial == null && page.ShowsBack && !HasOwnBack(page);

    // packages and hand made menus usually bring a back entry, an entry opening a page further back or a slot above
    // the one this page lists. two backs on one ring is just clutter so that one wins -xlinka
    private bool HasOwnBack(ContextMenuPage page)
    {
        var listed = page.Key as Slot;
        foreach (var item in page.Items)
        {
            if (item.SubPage != null && _pageStack.Contains(item.SubPage))
                return true;
            var to = item.OpensKey;
            if (to == null)
                continue;
            foreach (var earlier in _pageStack)
            {
                if (earlier.Key != null && Equals(earlier.Key, to))
                    return true;
            }
            if (to is Slot above && listed != null && !above.IsDestroyed && listed.IsDescendantOf(above))
                return true;
        }
        return false;
    }

    // items sharing a gap sit a pill's length apart about its middle, or spread evenly if it's too narrow
    private static float[] OuterAngles(List<(ContextMenuItem Item, float Prefer)> outer, int plates, float start, float pitch)
    {
        var angles = new float[outer.Count];
        if (plates <= 1)
        {
            // a lone plate sits at the bottom under history, every preferred angle is clear of it
            for (int i = 0; i < outer.Count; i++)
                angles[i] = outer[i].Prefer;
            return angles;
        }
        float step = 360f / plates;
        var gaps = new Dictionary<int, List<int>>();
        for (int i = 0; i < outer.Count; i++)
        {
            float from = Wrap(outer[i].Prefer - start);
            int gap = System.Math.Min((int)MathF.Floor(from / step), plates - 1);
            if (!gaps.TryGetValue(gap, out var members))
                gaps[gap] = members = new List<int>();
            members.Add(i);
        }
        foreach (var (gap, members) in gaps)
        {
            members.Sort((a, b) => Wrap(outer[a].Prefer - start).CompareTo(Wrap(outer[b].Prefer - start)));
            float spacing = MathF.Min(step / (members.Count + 1), pitch);
            float middle = start + step * (gap + 0.5f);
            for (int j = 0; j < members.Count; j++)
                angles[members[j]] = Wrap(middle + spacing * (j - (members.Count - 1) * 0.5f));
        }
        return angles;
    }

    private static float Wrap(float degrees) => degrees - MathF.Floor(degrees / 360f) * 360f;

    // smallest ring keeping this many plates clear of the hub and each other
    private static float RingFor(int plates)
    {
        if (plates <= 1)
            return RingMin;
        float apart = (2f * PlateReach + PlateGap) / (2f * MathF.Sin(MathF.PI / plates));
        return MathF.Max(RingMin, apart);
    }

    private void RebuildVisual(bool pageChange = false)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        using (World.EnterLocalUserAllocation())
            BuildVisual(pageChange);
        // open is timed including sources
        if (pageChange)
            ReportSlowBuild("Built", CurrentPage, started);
    }

    private void BuildVisual(bool pageChange)
    {
        EnsureVisualRoot();
        _builtItems.Clear();
        _center = null;
        _dial = null;
        _pad = null;
        _flickItem = null;
        ResetStick();
        _closing = false;
        ClearCanvases();
        _canvasSlot = _menuRoot.AddSlot("Canvas");
        _openLerp = 0f;
        _openRate = pageChange ? AnimationRate * 1.5f : AnimationRate;
        _canvasSlot.LocalScale.Value = float3.One * (CanvasScale * OpeningScale);

        var page = CurrentPage;
        var dialed = page?.Dial;
        DialFor(dialed);
        Arrangement? layout = null;
        if (page != null && dialed == null)
        {
            foreach (var item in page.Items)
                item.Refresh?.Invoke(item);
            layout = Arrange(page, _window);
            _window = layout.Window;
            _windowCount = layout.Windows;
            // outer row first, back and history keep the colours assigned and the plates fit round them
            var shown = new List<ContextMenuItem>();
            foreach (var placed in layout.Items)
            {
                if (placed.Outer)
                    shown.Add(placed.Item);
            }
            foreach (var placed in layout.Items)
            {
                if (!placed.Outer)
                    shown.Add(placed.Item);
            }
            ResolveColours(shown);
        }
        else
        {
            _window = 0;
            _windowCount = 1;
            _colours.Clear();
        }
        _edgeRadius = dialed != null ? MathF.Max(EdgeMin, (dialed.IsPad ? PadReach : DialReach) + EdgeMargin) : layout?.Edge ?? EdgeMin;
        if (dialed != null)
            _canvasSlot.LocalPosition.Value = _dialCentre;

        // centred root rect, everything is laid out around its middle
        // it reaches as far as the pointer can go before the menu closes
        var rootRect = _canvasSlot.AttachComponent<RectTransform>();
        rootRect.OffsetMin.Value = new float2(-_edgeRadius, -_edgeRadius);
        rootRect.OffsetMax.Value = new float2(_edgeRadius, _edgeRadius);
        var canvas = _canvasSlot.AttachComponent<Canvas>();
        // only the owner's pointers reach it, the overlay below only applies on the owner's machine
        canvas.Exclusive.Target = World.LocalUser;
        // SortingOrder wins the transparent sort, Overlay skips the depth test, or world geometry clips into the menu
        // other viewers, ring stands in the world, depth tested -xlinka
        canvas.SortingOrder.Value = 10000;
        canvas.Overlay.Value = true;
        canvas.Culling.Value = Lumora.Core.Assets.Culling.None;
        // all text is on the menu's dark ground, no outline needed
        canvas.TextOutlineThickness.Value = 0f;
        canvas.TextFaceDilate.Value = 0f;
        // build parts here, not at start a frame later, so the parts replicate with it
        canvas.EnsureRoot();
        if (dialed != null)
        {
            if (dialed.IsPad)
                BuildPad(dialed);
            else
                BuildDial(dialed);
            LayoutVisuals(0f, 0f);
            return;
        }
        if (layout == null)
            return;

        BuildCenter(layout.Ring);
        foreach (var placed in layout.Items)
        {
            var item = placed.Item;
            item.AngleStart = placed.Angle - placed.Arc * 0.5f;
            item.ArcLength = placed.Arc;
            if (placed.Outer)
            {
                item.RadiusStart = layout.OuterInner;
                item.Thickness = OuterThickness;
                BuildOuter(item, placed.Angle, placed.Arc, layout.OuterInner, layout.OuterOuter);
            }
            else
            {
                item.RadiusStart = layout.Ring - PlateSize * 0.5f;
                item.Thickness = PlateSize;
                BuildPlate(item, placed.Angle, layout.Ring);
            }
        }
        LayoutVisuals(0f, 0f);
    }

    private ArcSegment DecorativeArc(Slot parent, string name, float inner, float outer, float length = 360f)
    {
        var slot = parent.AddSlot(name);
        Fill(slot.AttachComponent<RectTransform>());
        var arc = slot.AttachComponent<ArcSegment>();
        arc.AngleStart.Value = 0f;
        arc.ArcLength.Value = length;
        arc.InnerRadius.Value = inner;
        arc.OuterRadius.Value = outer;
        arc.OutlineThickness.Value = 0f;
        arc.EdgeSoftness.Value = 0.5f;
        arc.CornerRadius.Value = length < 360f ? (outer - inner) * 0.5f : 0f;
        arc.Tint.Value = color.Transparent;
        return arc;
    }

    private void BuildCenter(float ring)
    {
        var center = _canvasSlot.AddSlot("Center");
        Fill(center.AttachComponent<RectTransform>());
        var disc = center.AttachComponent<ArcSegment>();
        disc.AngleStart.Value = 0f;
        disc.ArcLength.Value = 360f;
        disc.InnerRadius.Value = 0f;
        disc.OuterRadius.Value = HubRadius;
        disc.OutlineThickness.Value = 1f;
        disc.Tint.Value = color.Transparent;
        disc.OutlineColor.Value = color.Transparent;
        var button = center.AttachComponent<ArcButton>();
        button.Clicked += (_, _) => PopPage();
        _center = new BuiltCenter
        {
            Disc = disc,
            Button = button,
            Rail = DecorativeArc(center, "Rail", ring - 0.6f, ring + 0.6f),
            Focus = DecorativeArc(center, "Focus", HubRadius + 2.5f, HubRadius + 5f, FocusArc),
            Title = AddMenuText(center, "Page", new float2(0f, 25f), new float2(66f, 11f), 8.5f, 7f),
            Label = AddMenuText(center, "Action", new float2(0f, 1f), new float2(82f, 36f), 15f, 10.5f),
            Detail = AddMenuText(center, "State", new float2(0f, -24f), new float2(66f, 12f), 9.5f, 8f),
        };
        _center.Title.RichText.Value = false;
        _center.Detail.RichText.Value = false;
        // the stick ball sits over the hub words and never takes the laser -xlinka
        var ball = center.AddSlot("Ball");
        _center.BallRect = ball.AttachComponent<RectTransform>();
        CenterRect(_center.BallRect, float2.Zero, new float2(BallRadius * 4f, BallRadius * 4f));
        _center.Ball = ball.AttachComponent<ArcSegment>();
        _center.Ball.AngleStart.Value = 0f;
        _center.Ball.ArcLength.Value = 360f;
        _center.Ball.InnerRadius.Value = 0f;
        _center.Ball.OuterRadius.Value = BallRadius;
        _center.Ball.OutlineThickness.Value = 1.5f;
        _center.Ball.EdgeSoftness.Value = 0.6f;
        _center.Ball.HitTarget.Value = false;
        _center.Ball.Tint.Value = color.Transparent;
        _center.Ball.OutlineColor.Value = color.Transparent;
        _center.BallCore = DecorativeArc(ball, "Core", 0f, 2.5f);
        _center.BallCore.HitTarget.Value = false;
        _center.BallTravel = MathF.Max(HubRadius * 0.5f, ring - PlateSize * 0.5f - BallRadius - 2f);
        // once per layout, not per frame
        string title = HubTitle(CurrentPage);
        _center.TitleText = _windowCount > 1 ? $"{title}  {_window + 1}/{_windowCount}" : title;
        // hovering back names the page it goes to
        _center.BackText = _pageStack.Count > 0 ? HubTitle(_pageStack.Peek()) : "";
        if (_windowCount > 1)
        {
            _center.WindowText = ContextMenuText.Page(_window + 1, _windowCount);
            _center.PreviousText = ContextMenuText.Page((_window + _windowCount - 1) % _windowCount + 1, _windowCount);
            _center.NextText = ContextMenuText.Page((_window + 1) % _windowCount + 1, _windowCount);
        }
    }

    private static string HubTitle(ContextMenuPage? page)
        => page?.Title is { Length: > 0 } named ? (named == "Menu" ? "LUMORA" : named.ToUpperInvariant()) : "";

    private static bool Actionable(ContextMenuItem item)
        => item.IsEnabled && (item.OnPressed != null || item.SubPage != null || item.OnButton != null || item.IsValue || item.IsPad);

    private static bool LeadsOn(ContextMenuItem item) => item.SubPage != null || item.OpensPage;

    private static float2 Direction(float degrees)
    {
        float radians = degrees * (MathF.PI / 180f);
        return new float2(MathF.Cos(radians), -MathF.Sin(radians));
    }

    private void BuildPlate(ContextMenuItem item, float angle, float ring)
    {
        var slot = _canvasSlot.AddSlot(item.Label);
        var direction = Direction(angle);
        CenterRect(slot.AttachComponent<RectTransform>(), direction * ring, new float2(PlateHitSize, PlateHitSize));
        RoundedButton? button = null;
        if (Actionable(item))
        {
            button = slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = PlateHitCorner;
            button.Clicked += (pressed, context) => Select(item, pressed, context);
        }

        var plateSlot = slot.AddSlot("Plate");
        var plateRect = plateSlot.AttachComponent<RectTransform>();
        CenterRect(plateRect, float2.Zero, new float2(PlateSize, PlateSize));
        var plate = plateSlot.AttachComponent<RoundedPanel>();
        plate.CornerRadius.Value = PlateCorner;
        plate.Color.Value = color.Transparent;
        plate.OutlineColor.Value = color.Transparent;
        plate.OutlineThickness.Value = 1f;

        var (rich, content) = LabelText(item);
        var icon = AddIcon(plateSlot, item, new float2(0f, 1f), IconSize);
        Text? label = null;
        if (icon == null)
        {
            bool marked = item.IsToggle || item.IsValue || item.IsPad || LeadsOn(item);
            label = AddMenuText(plateSlot, "Label", float2.Zero, marked ? new float2(42f, 30f) : new float2(44f, 40f), 11f, 8.5f);
            label.RichText.Value = rich;
            label.Content.Value = content;
        }

        // toggle = a little switch on the bottom edge, knob slides right and fills while on. choice = a dot, filled
        // for the one in use. so on and off read by shape and brightness, not by hue alone. page link = chevron
        // top corner
        RoundedPanel? status = null;
        RoundedPanel? knob = null;
        RectTransform? knobRect = null;
        bool choice = item.IsToggle && item.IsChoice;
        if (item.IsToggle)
        {
            var statusSlot = plateSlot.AddSlot("State");
            var size = choice ? new float2(ChoiceDot, ChoiceDot) : new float2(SwitchWidth, SwitchHeight);
            CenterRect(statusSlot.AttachComponent<RectTransform>(), new float2(0f, PipY), size);
            status = statusSlot.AttachComponent<RoundedPanel>();
            status.CornerRadius.Value = size.y * 0.5f;
            status.OutlineThickness.Value = 1f;
            status.Color.Value = color.Transparent;
            status.OutlineColor.Value = color.Transparent;
            if (!choice)
            {
                var knobSlot = plateSlot.AddSlot("Knob");
                knobRect = knobSlot.AttachComponent<RectTransform>();
                CenterRect(knobRect, new float2(KnobX(item.IsToggled ? 1f : 0f), PipY), new float2(SwitchKnob, SwitchKnob));
                knob = knobSlot.AttachComponent<RoundedPanel>();
                knob.CornerRadius.Value = SwitchKnob * 0.5f;
                knob.OutlineThickness.Value = 0f;
                knob.Color.Value = color.Transparent;
            }
        }
        // value = longer track there, filled to the value
        RoundedPanel? valueTrack = null;
        RoundedPanel? valueFill = null;
        RectTransform? valueFillRect = null;
        if (item.IsValue)
        {
            var trackSlot = plateSlot.AddSlot("Value");
            CenterRect(trackSlot.AttachComponent<RectTransform>(), new float2(0f, -19.5f), new float2(ValueBar, 3f));
            valueTrack = trackSlot.AttachComponent<RoundedPanel>();
            valueTrack.CornerRadius.Value = 1.5f;
            valueTrack.OutlineThickness.Value = 0f;
            valueTrack.Color.Value = color.Transparent;
            var fillSlot = plateSlot.AddSlot("Filled");
            valueFillRect = fillSlot.AttachComponent<RectTransform>();
            CenterRect(valueFillRect, new float2((3f - ValueBar) * 0.5f, -19.5f), new float2(3f, 3f));
            valueFill = fillSlot.AttachComponent<RoundedPanel>();
            valueFill.CornerRadius.Value = 1.5f;
            valueFill.OutlineThickness.Value = 0f;
            valueFill.Color.Value = color.Transparent;
        }
        // pad = small square there, a spot where the dot sits
        RoundedPanel? padFrame = null;
        RoundedPanel? padSpot = null;
        RectTransform? padSpotRect = null;
        if (item.IsPad)
        {
            var frameSlot = plateSlot.AddSlot("Pad");
            CenterRect(frameSlot.AttachComponent<RectTransform>(), new float2(0f, PadMarkY), new float2(PadMark, PadMark));
            padFrame = frameSlot.AttachComponent<RoundedPanel>();
            padFrame.CornerRadius.Value = 2f;
            padFrame.OutlineThickness.Value = 1f;
            padFrame.Color.Value = color.Transparent;
            padFrame.OutlineColor.Value = color.Transparent;
            var spotSlot = plateSlot.AddSlot("Spot");
            padSpotRect = spotSlot.AttachComponent<RectTransform>();
            CenterRect(padSpotRect, new float2(0f, PadMarkY), new float2(3f, 3f));
            padSpot = spotSlot.AttachComponent<RoundedPanel>();
            padSpot.CornerRadius.Value = 1.5f;
            padSpot.OutlineThickness.Value = 0f;
            padSpot.Color.Value = color.Transparent;
        }
        Image? branch = null;
        if (LeadsOn(item))
        {
            var branchSlot = plateSlot.AddSlot("Opens");
            CenterRect(branchSlot.AttachComponent<RectTransform>(), new float2(15.5f, 15.5f), new float2(8f, 8f));
            branch = branchSlot.AttachComponent<Image>();
            branch.Texture.Target = IconProvider("forward");
            branch.HitTarget.Value = false;
            branch.Tint.Value = color.Transparent;
        }

        _builtItems.Add(new BuiltItem
        {
            Item = item, Direction = direction, Button = button, Plate = plate, PlateRect = plateRect,
            Label = label, Icon = icon, HasIcon = icon != null, Status = status, Branch = branch,
            ValueTrack = valueTrack, ValueFill = valueFill, ValueFillRect = valueFillRect,
            PadFrame = padFrame, PadSpot = padSpot, PadSpotRect = padSpotRect,
            Knob = knob, KnobRect = knobRect, Switch = item.IsToggle && !choice, Choice = choice,
            On = item.IsToggle && item.IsToggled ? 1f : 0f,
            Accent = ColourOf(item), Rich = rich, Content = content,
        });
    }

    // knob centre along the switch, 0 = off at the left, 1 = on at the right
    private static float KnobX(float on) => (on * 2f - 1f) * (SwitchWidth * 0.5f - SwitchKnob * 0.5f - 1f);

    private void BuildOuter(ContextMenuItem item, float angle, float arcLength, float inner, float outer)
    {
        var slot = _canvasSlot.AddSlot(item.Label);
        Fill(slot.AttachComponent<RectTransform>());
        var arc = slot.AttachComponent<ArcSegment>();
        arc.AngleStart.Value = angle - arcLength * 0.5f;
        arc.ArcLength.Value = arcLength;
        arc.InnerRadius.Value = inner;
        arc.OuterRadius.Value = outer;
        arc.CornerRadius.Value = (outer - inner) * 0.5f - 0.5f;
        arc.OutlineThickness.Value = 1f;
        arc.Tint.Value = color.Transparent;
        arc.OutlineColor.Value = color.Transparent;
        ArcButton? button = null;
        if (Actionable(item))
        {
            button = slot.AttachComponent<ArcButton>();
            button.Clicked += (pressed, context) => Select(item, pressed, context);
        }
        var direction = Direction(angle);
        var middle = direction * ((inner + outer) * 0.5f);
        var (rich, content) = LabelText(item);
        // back says what it is as well as showing the arrow, arrow first along the pill
        bool worded = ReferenceEquals(item, _back);
        // reads left to right wherever on the circle it sits
        var along = new float2(direction.y, -direction.x);
        if (along.x < 0f)
            along = new float2(-along.x, -along.y);
        var icon = AddIcon(slot, item, worded ? middle - along * 15f : middle, worded ? 11f : 12f);
        Text? label = null;
        if (icon == null || worded)
        {
            label = AddMenuText(slot, "Label", worded ? middle + along * 7f : middle,
                new float2(worded ? 32f : OuterLength - 10f, 14f), 8.5f, 7f);
            label.RichText.Value = rich;
            label.Content.Value = content;
        }
        _builtItems.Add(new BuiltItem
        {
            Item = item, Outer = true, Direction = direction, Button = button, Arc = arc, Label = label,
            Icon = icon, HasIcon = icon != null, Accent = ColourOf(item),
            Rich = rich, Content = content,
        });
    }

    private void BuildDial(ContextMenuItem item)
    {
        var dial = new BuiltDial { Item = item };
        var slot = _canvasSlot.AddSlot("Dial");
        CenterRect(slot.AttachComponent<RectTransform>(), float2.Zero, new float2(DialReach * 2f, DialReach * 2f));
        var control = dial.Control = slot.AttachComponent<CircularSlider>();
        control.Font.Target = _font;
        control.FitToRect.Value = false;
        control.Title.Value = ContextMenuEntry.Plain(item.Label).ToUpperInvariant();
        control.Value.Value = item.ReadValue != null ? ContextMenuDial.Clamp01(item.ReadValue()) : 0f;
        control.ShowDefault.Value = item.DefaultValue.HasValue;
        control.DefaultValue.Value = item.DefaultValue ?? 0f;
        control.TrackColor.Value = TrackGround;
        control.HubColor.Value = HubRest;
        control.Opacity.Value = 0f;
        control.DisabledOpacity.Value = 1f;
        control.HitOutset.Value = DialReach - control.Radius.Value - control.HandleRadius.Value;
        // follows the pointer and stick without a press, pressing accepts and goes back - xlinka
        control.DragToSet.Value = false;
        control.ResetOnCenter.Value = false;
        control.Submitted += _ => PopPage();
        control.SetAction((_, value) =>
        {
            if (!item.IsEnabled || !item.IsValue) return;
            item.WriteValue!(value);
            dial.Pointer.Yield();
            dial.Stick.Yield();
        });

        _back.Label = ContextMenuText.Cached(ContextMenuText.Back);
        float backMiddle = DialBackInner + OuterThickness * 0.5f;
        float backArc = BackLength / backMiddle * (180f / MathF.PI);
        _back.AngleStart = DialGap - backArc * 0.5f;
        _back.ArcLength = backArc;
        _back.RadiusStart = DialBackInner;
        _back.Thickness = OuterThickness;
        BuildOuter(_back, DialGap, backArc, DialBackInner, DialBackInner + OuterThickness);

        _dial = dial;
    }

    private void LayoutDial(float delta, float shown)
    {
        var dial = _dial;
        if (dial == null || dial.Control.IsDestroyed)
            return;
        var item = dial.Item;
        var control = dial.Control;
        float value = item.ReadValue != null ? ContextMenuDial.Clamp01(item.ReadValue()) : control.Value.Value;
        bool hubHover = !_closing && control.CenterHovered;
        bool hubPress = hubHover && control.Pushed.Value;
        bool backAimed = !_closing && (dial.AimingBack || _builtItems.Exists(b => b.Hovered && ReferenceEquals(b.Item, _back)));
        dial.Grip = MoveTowards(dial.Grip, !_closing && (dial.Aimed || dial.Turning) ? 1f : 0f, delta * AnimationRate * 1.5f);
        float grip = Smoother(dial.Grip);
        control.Value.Value = value;
        control.Opacity.Value = shown;
        control.Emphasis.Value = grip;
        control.HubColor.Value = hubPress ? PlatePressed : hubHover ? PlateHover : HubRest;
        control.OutlineColor.Value = hubHover ? DashTheme.Accent : color.Lerp(Hairline, DashTheme.AccentSoft, grip);
        control.FillColor.Value = color.Lerp(DashTheme.AccentPressed, DashTheme.AccentHover, grip);
        control.Hint.Value = ContextMenuText.Cached(hubHover || backAimed ? ContextMenuText.Back
            : item.DefaultValue is float fallback && MathF.Abs(fallback - value) < 0.005f ? ContextMenuText.Default : ContextMenuText.TurnToSet);
        control.HintColor.Value = hubHover || backAimed ? ActionColour.Of(ActionColour.Back) : DashTheme.TextDim;
    }

    private void BuildPad(ContextMenuItem item)
    {
        var spec = item.Pad!;
        var pad = new BuiltPad { Item = item, Spec = spec };
        pad.Shown = spec.Clamp(spec.Read!());

        var square = _canvasSlot.AddSlot("Pad");
        CenterRect(square.AttachComponent<RectTransform>(), float2.Zero, new float2(PadHalf * 2f, PadHalf * 2f));
        pad.Ground = square.AttachComponent<RoundedPanel>();
        pad.Ground.CornerRadius.Value = PadCorner;
        pad.Ground.OutlineThickness.Value = 1f;
        pad.Ground.Color.Value = color.Transparent;
        pad.Ground.OutlineColor.Value = color.Transparent;
        pad.Surface = square.AttachComponent<PointerElement>();
        pad.Surface.HitOutset.Value = PadGrab;
        pad.Surface.Pressed += context =>
        {
            pad.Dragging = true;
            DragPad(pad, context);
        };
        pad.Surface.Dragged += context => DragPad(pad, context);
        pad.Surface.Released += _ => pad.Dragging = false;

        // draw order = centre lines, each ways reach, the lines through the dot, dot on top
        float inner = PadHalf * 2f - 18f;
        pad.Across = PadLine(square, "Across", float2.Zero, new float2(inner, 1f), out _);
        pad.Upright = PadLine(square, "Upright", float2.Zero, new float2(1f, inner), out _);
        if (spec.FourWay)
        {
            for (int way = 0; way < 4; way++)
            {
                pad.Reach[way] = PadLine(square, "Reach", float2.Zero, new float2(3f, 3f), out var rect);
                pad.Reach[way]!.CornerRadius.Value = 1.5f;
                pad.ReachRects[way] = rect;
            }
        }
        pad.GuideX = PadLine(square, "Guide", float2.Zero, new float2(1f, inner), out pad.GuideXRect);
        pad.GuideY = PadLine(square, "Guide", float2.Zero, new float2(inner, 1f), out pad.GuideYRect);

        var dot = square.AddSlot("Dot");
        pad.DotRect = dot.AttachComponent<RectTransform>();
        CenterRect(pad.DotRect, pad.Shown * PadTravel, new float2(32f, 32f));
        pad.Dot = dot.AttachComponent<ArcSegment>();
        pad.Dot.AngleStart.Value = 0f;
        pad.Dot.ArcLength.Value = 360f;
        pad.Dot.InnerRadius.Value = 0f;
        pad.Dot.OuterRadius.Value = PadDot;
        pad.Dot.OutlineThickness.Value = 2f;
        pad.Dot.EdgeSoftness.Value = 0.6f;
        pad.Dot.Tint.Value = color.Transparent;
        pad.Dot.OutlineColor.Value = color.Transparent;
        pad.Core = DecorativeArc(dot, "Core", 0f, 3.5f);

        // up/down above and below the square, right/left beside it, reading outward
        for (int way = 0; way < 4; way++)
        {
            var words = way < spec.Labels.Length ? spec.Labels[way]?.Trim() : null;
            if (string.IsNullOrEmpty(words))
                continue;
            var (at, size, align) = way switch
            {
                0 => (new float2(0f, PadHalf + 8f), new float2(inner, 11f), TextHorizontalAlignment.Center),
                1 => (new float2(PadHalf + 27f, 0f), new float2(44f, 24f), TextHorizontalAlignment.Left),
                2 => (new float2(0f, -(PadHalf + 8f)), new float2(inner, 11f), TextHorizontalAlignment.Center),
                _ => (new float2(-(PadHalf + 27f), 0f), new float2(44f, 24f), TextHorizontalAlignment.Right),
            };
            var text = AddMenuText(_canvasSlot, spec.WayName(way), at, size, 8.5f, 7f);
            text.RichText.Value = false;
            text.HorizontalAlignment.Value = align;
            text.Content.Value = words;
            pad.Ways[way] = text;
        }

        pad.Title = AddMenuText(_canvasSlot, "Page", new float2(0f, PadHalf + 24f), new float2(120f, 11f), 8.5f, 6.5f);
        pad.Title.RichText.Value = false;
        pad.Title.Content.Value = ContextMenuEntry.Plain(item.Label).ToUpperInvariant();
        pad.Value = AddMenuText(_canvasSlot, "Value", new float2(0f, -(PadHalf + 22f)), new float2(140f, 14f), 11.5f, 8f);
        pad.Value.RichText.Value = false;

        var back = _canvasSlot.AddSlot("Back");
        CenterRect(back.AttachComponent<RectTransform>(), new float2(0f, -PadBackAt), new float2(PadBackRadius * 2f + 4f, PadBackRadius * 2f + 4f));
        pad.Back = back.AttachComponent<ArcSegment>();
        pad.Back.AngleStart.Value = 0f;
        pad.Back.ArcLength.Value = 360f;
        pad.Back.InnerRadius.Value = 0f;
        pad.Back.OuterRadius.Value = PadBackRadius;
        pad.Back.OutlineThickness.Value = 1f;
        pad.Back.Tint.Value = color.Transparent;
        pad.Back.OutlineColor.Value = color.Transparent;
        pad.BackButton = back.AttachComponent<ArcButton>();
        pad.BackButton.Clicked += (_, _) => PopPage();
        var icon = back.AddSlot("Icon");
        CenterRect(icon.AttachComponent<RectTransform>(), float2.Zero, new float2(12f, 12f));
        pad.BackIcon = icon.AttachComponent<Image>();
        pad.BackIcon.Texture.Target = IconProvider("back");
        pad.BackIcon.PreserveAspect.Value = true;
        pad.BackIcon.HitTarget.Value = false;
        pad.BackIcon.Tint.Value = color.Transparent;
        pad.BackProgress = DecorativeArc(back, "Hold", PadBackRadius + 1.5f, PadBackRadius + 3.5f, 0f);
        pad.BackProgress.AngleStart.Value = 270f;
        pad.BackProgress.CornerRadius.Value = 1f;

        _pad = pad;
    }

    private static RoundedPanel PadLine(Slot parent, string name, float2 at, float2 size, out RectTransform rect)
    {
        var slot = parent.AddSlot(name);
        rect = slot.AttachComponent<RectTransform>();
        CenterRect(rect, at, size);
        var line = slot.AttachComponent<RoundedPanel>();
        line.CornerRadius.Value = 0.5f;
        line.OutlineThickness.Value = 0f;
        line.Color.Value = color.Transparent;
        return line;
    }

    // dot eases toward the value, close enough to read as the drag, slides out from the middle while opening
    // swells while held, a line runs through it on each axis it moves on
    private void LayoutPad(float delta, float shown)
    {
        var pad = _pad;
        if (pad == null || pad.Ground.IsDestroyed)
            return;
        var spec = pad.Spec;
        var value = spec.Read != null ? spec.Clamp(spec.Read()) : pad.Shown;
        float ease = 1f - MathF.Exp(-delta * 24f);
        var gap = value - pad.Shown;
        pad.Shown = gap.x * gap.x + gap.y * gap.y < 1e-6f ? value : pad.Shown + gap * ease;
        var drawn = pad.Shown * (_closing ? 1f : Smoother(_openLerp));
        bool hover = !_closing && !pad.Surface.IsDestroyed && pad.Surface.Hovered.Value;
        bool held = !_closing && (pad.Dragging || pad.Steering);
        pad.Grip = MoveTowards(pad.Grip, held ? 1f : hover ? 0.4f : 0f, delta * AnimationRate * 1.5f);
        float grip = Smoother(pad.Grip);
        bool backHover = !_closing && !pad.BackButton.IsDestroyed && pad.BackButton.Hovered.Value;
        bool backPress = backHover && pad.BackButton.Pushed.Value;
        bool movesX = spec.Max.x > spec.Min.x;
        bool movesY = spec.Max.y > spec.Min.y;

        pad.Ground.Color.Value = Faded(TrackGround, shown);
        pad.Ground.OutlineColor.Value = Faded(color.Lerp(Hairline, DashTheme.AccentSoft, grip), shown);
        pad.Across.Color.Value = Faded(movesX ? Hairline : RailColor, shown);
        pad.Upright.Color.Value = Faded(movesY ? Hairline : RailColor, shown);

        float inner = PadHalf * 2f - 18f;
        var at = drawn * PadTravel;
        CenterRect(pad.GuideXRect, new float2(at.x, 0f), new float2(1f, inner));
        CenterRect(pad.GuideYRect, new float2(0f, at.y), new float2(inner, 1f));
        var guide = Faded(DashTheme.Accent, shown * (0.22f + 0.33f * grip));
        pad.GuideX.Color.Value = movesX && MathF.Abs(drawn.x) > 0.001f ? guide : color.Transparent;
        pad.GuideY.Color.Value = movesY && MathF.Abs(drawn.y) > 0.001f ? guide : color.Transparent;

        float edge = PadHalf - 5f;
        for (int way = 0; way < 4; way++)
        {
            if (pad.Reach[way] is not { } bar || pad.ReachRects[way] is not { } rect)
                continue;
            float reach = ContextMenuPad.Way(drawn, way);
            float length = MathF.Max(3f, reach * (inner - 12f));
            var (centre, size) = way switch
            {
                0 => (new float2(0f, edge), new float2(length, 3f)),
                1 => (new float2(edge, 0f), new float2(3f, length)),
                2 => (new float2(0f, -edge), new float2(length, 3f)),
                _ => (new float2(-edge, 0f), new float2(3f, length)),
            };
            CenterRect(rect, centre, size);
            bar.Color.Value = Faded(reach > 0.001f ? DashTheme.Accent : Faded(DashTheme.TextMuted, 0.35f), shown);
        }

        CenterRect(pad.DotRect, at, new float2(32f, 32f));
        pad.Dot.OuterRadius.Value = PadDot + grip * 2f;
        pad.Dot.Tint.Value = Faded(DashTheme.Text, shown);
        pad.Dot.OutlineColor.Value = Faded(color.Lerp(DashTheme.AccentPressed, DashTheme.Accent, grip), shown);
        pad.Core.OuterRadius.Value = 3.5f + grip * 1.5f;
        pad.Core.Tint.Value = Faded(DashTheme.Accent, shown);

        for (int way = 0; way < 4; way++)
        {
            if (pad.Ways[way] is { } words)
                words.Color.Value = Faded(ContextMenuPad.Way(value, way) >= 0.5f ? DashTheme.Text : DashTheme.TextMuted, shown);
        }
        pad.Title.Color.Value = Faded(DashTheme.TextMuted, shown);
        float holding = MathF.Min(1f, pad.BackHold / PadBackHold);
        var backHue = ActionColour.Of(ActionColour.Back);
        bool backLit = backHover || holding > 0f;
        pad.Value.Content.Value = backLit ? ContextMenuText.Cached(ContextMenuText.Back) : spec.Describe(value, brief: false);
        pad.Value.Color.Value = Faded(backLit ? backHue : DashTheme.Text, shown);
        pad.Back.Tint.Value = Faded(backPress ? PlatePressed : color.Lerp(backLit ? PlateHover : HubRest, backHue, backLit ? HoverWash : RestWash), shown);
        pad.Back.OutlineColor.Value = Faded(backHue.WithAlpha(backLit ? 1f : 0.55f), shown);
        pad.BackIcon.Tint.Value = Faded(backLit ? DashTheme.Text : DashTheme.GlyphInk(backHue), shown);
        pad.BackProgress.ArcLength.Value = 360f * holding;
        pad.BackProgress.Tint.Value = Faded(backHue, shown * (holding > 0f ? 1f : 0f));
    }

    private Image? AddIcon(Slot parent, ContextMenuItem item, float2 at, float size)
    {
        var picture = SharedPicture(item);
        string? name = picture == null ? IconName(item) : null;
        if (picture == null && name == null)
            return null;
        var slot = parent.AddSlot("Icon");
        CenterRect(slot.AttachComponent<RectTransform>(), at, new float2(size, size));
        var icon = slot.AttachComponent<Image>();
        icon.Texture.Target = picture ?? IconProvider(name!);
        icon.PreserveAspect.Value = true;
        icon.HitTarget.Value = false;
        icon.Tint.Value = color.Transparent;
        return icon;
    }

    private static string? IconName(ContextMenuItem item)
    {
        if (!string.IsNullOrEmpty(item.IconPath))
            return item.IconPath;
        return item.SafeMarkup ? null : IconFor(item.Label);
    }

    private bool HasIcon(ContextMenuItem item) => SharedPicture(item) != null || IconName(item) != null;

    // item icon only if every machine can see it. the ring is replicated, a local or other-world texture can't be
    // referenced from it
    private Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.TextureAsset>? SharedPicture(ContextMenuItem item)
        => item.IconAsset is IWorldElement element && (element.ReferenceID.IsLocalID || element.World != World) ? null : item.IconAsset;

    private Text AddMenuText(Slot parent, string name, float2 at, float2 size, float fontSize, float smallest)
    {
        var slot = parent.AddSlot(name);
        CenterRect(slot.AttachComponent<RectTransform>(), at, size);
        var text = slot.AttachComponent<Text>();
        text.Font.Target = _font;
        text.Size.Value = fontSize;
        text.Color.Value = color.Transparent;
        text.LineSpacing.Value = 0.9f;
        text.WordWrap.Value = true;
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeVertical.Value = true;
        text.AutoSizeFloor.Value = smallest;
        text.ClipToRect.Value = true;
        text.HitTarget.Value = false;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return text;
    }

    private static void CenterRect(RectTransform rect, float2 at, float2 size)
    {
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = at - size * 0.5f;
        rect.OffsetMax.Value = at + size * 0.5f;
    }

    // fresh rects carry 50-unit offsets that grow a stretch rect past the canvas, ffs -xlinka
    private static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }

    // second line is the detail, smaller. world text never gets markup parsed unless it went through the entry
    // sanitizer, colour and emphasis only
    private static (bool Rich, string Content) LabelText(ContextMenuItem item)
    {
        bool plain = !item.SafeMarkup && item.Label.Contains('<');
        return (!plain, plain ? item.Label : LabelMarkup(item.Label));
    }

    private static string LabelMarkup(string label)
    {
        int newline = label.IndexOf('\n');
        if (newline < 0)
            return label;
        return label[..newline] + "\n<size=75%>" + label[(newline + 1)..] + "</size>";
    }

    // one provider per icon while the menu is up, shared by every item, so a repeated icon is one texture and one
    // draw
    private Lumora.Core.Assets.ImageProvider IconProvider(string icon)
    {
        if (_icons.TryGetValue(icon, out var cached) && !cached.IsDestroyed)
            return cached;
        var provider = _menuRoot.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        provider.URL.Value = icon.Contains("://")
            ? new Uri(icon)
            : new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        _icons[icon] = provider;
        return provider;
    }

    private static string? IconFor(string label)
    {
        int newline = label.IndexOf('\n');
        string first = newline >= 0 ? label[..newline] : label;
        // labels arrive in the pressers language and every guess below is an English word
        var text = (Lumora.Core.Localization.LocaleManager.EnglishOf(first) ?? first).ToLowerInvariant();
        if (text.StartsWith("undo")) return "undo";
        if (text.StartsWith("redo")) return "redo";
        if (text.Contains("locomotion")) return "walk";
        if (text.Contains("laser")) return "laser";
        if (text.Contains("inspector")) return "inspect";
        if (text.Contains("rotate")) return "rotate";
        if (text.Contains("scal")) return "scale";
        if (text.Contains("gizmo") || text.Contains("translate")) return "move";
        if (text.StartsWith("create") || text == "new" || text.StartsWith("new ")) return "plus";
        if (text.Contains("duplicate") || text.StartsWith("copy")) return "copy";
        if (text.Contains("destroy") || text.StartsWith("delete")) return "trash";
        if (text.StartsWith("unequip") || text.StartsWith("eject")) return "eject";
        if (text.StartsWith("equip avatar")) return "avatar";
        if (text.StartsWith("equip")) return "wrench";
        if (text.StartsWith("save")) return "save";
        if (text.StartsWith("pack") || text.StartsWith("unpack")) return "package";
        if (text.StartsWith("edit")) return "edit-widgets";
        if (text.Contains("material") || text.StartsWith("convert")) return "material";
        if (text.StartsWith("settings")) return "settings";
        if (text.StartsWith("cancel") || text.StartsWith("deselect") || text.StartsWith("clear")
            || text.StartsWith("close") || text.StartsWith("stop")) return "close";
        return null;
    }

    private void BeginClosing()
    {
        if (_canvasSlot == null || _canvasSlot.IsDestroyed)
        {
            DestroyCanvas();
            return;
        }
        _closing = true;
        _placing = false;
        _flickItem = null;
        ResetStick();
        foreach (var built in _builtItems)
        {
            if (built.Button != null && !built.Button.IsDestroyed)
                built.Button.Enabled.Value = false;
        }
        if (_center != null && !_center.Button.IsDestroyed)
            _center.Button.Enabled.Value = false;
        if (_dial != null && !_dial.Control.IsDestroyed)
            _dial.Control.Interactable.Value = false;
        if (_pad != null)
        {
            _pad.Dragging = false;
            if (!_pad.Surface.IsDestroyed)
                _pad.Surface.Enabled.Value = false;
            if (!_pad.BackButton.IsDestroyed)
                _pad.BackButton.Enabled.Value = false;
        }
    }

    private void DestroyVisual()
    {
        if (_menuRoot != null && !_menuRoot.IsDestroyed)
            _menuRoot.Destroy();
        _menuRoot = null!;
        _font = null!;
        _icons.Clear();
        DestroyCanvas();
    }

    // item whose dial is up, notified when it opens and closes -xlinka
    private ContextMenuItem? _dialFor;

    private void DialFor(ContextMenuItem? item)
    {
        if (ReferenceEquals(item, _dialFor))
            return;
        var was = _dialFor;
        _dialFor = item;
        was?.DialOpen?.Invoke(false);
        item?.DialOpen?.Invoke(true);
    }

    // destroys the ring, keeps the menu slot with its font and icons for the next open
    private void DestroyCanvas()
    {
        DialFor(null);
        if (_menuRoot != null && !_menuRoot.IsDestroyed)
            ClearCanvases();
        else if (_canvasSlot != null && !_canvasSlot.IsDestroyed)
            _canvasSlot.Destroy();
        _canvasSlot = null!;
        _builtItems.Clear();
        _center = null;
        _dial = null;
        _pad = null;
        _closing = false;
        _placing = false;
        _viewPinned = false;
    }

    // clears every ring under the menu slot, not just the current one, so opens never stack
    private void ClearCanvases()
    {
        foreach (var child in _menuRoot.Children.ToArray())
            child.Destroy();
    }

    private ContextMenuPage BuildRootPage(ContextMenuContext context)
    {
        var page = new ContextMenuPage("Menu");

        var rootItems = new List<(int priority, ContextMenuItem item)>();
        foreach (var root in CollectComponents<ContextMenuRootEntry>())
            rootItems.Add((root.Priority.Value, root.ToMenuItem()));

        foreach (var (_, item) in rootItems.OrderByDescending(x => x.priority))
            page.AddItem(item);

        // held objects hang under the user root, so sources on those are collected too
        // keyed ones collapse per ContextMenuOffer.SingleItemKey -xlinka
        var sources = CollectComponents<ContextMenuOffer>()
            .OrderByDescending(s => s.Priority.Value)
            .ToList();
        CollapseKeyedSources(sources);
        foreach (var source in sources)
        {
            try
            {
                source.PopulateContextMenu(page, context);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"ContextMenuSystem: {source.GetType().Name}.PopulateContextMenu threw: {ex.Message}");
            }
        }

        // group order round the ring. OrderBy is stable so each source keeps its item order
        var ordered = page.Items.OrderBy(item => (int)item.Group).ToList();
        page.Items.Clear();
        page.Items.AddRange(ordered);
        return page;
    }

    private static void CollapseKeyedSources(List<ContextMenuOffer> sources)
    {
        Dictionary<string, int>? counts = null;
        foreach (var source in sources)
        {
            var key = source.SingleItemKey;
            if (key == null)
                continue;
            counts ??= [];
            counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
        }
        if (counts == null)
            return;

        HashSet<string> kept = [];
        sources.RemoveAll(source =>
        {
            var key = source.SingleItemKey;
            if (key == null || counts[key] <= 1)
                return false;
            if (source.KeepFirstSingleItem && kept.Add(key))
                return false;
            return true;
        });
    }

    private IEnumerable<T> CollectComponents<T>() where T : Component
    {
        var results = new List<T>();
        var root = Slot.ActiveUserRoot?.Slot ?? Slot;
        CollectRecursive<T>(root, root, results);
        return results;
    }

    // a user root hung under this one by a seat in the avatar keeps its own menu out of this ring -xlinka
    private static void CollectRecursive<T>(Slot slot, Slot root, List<T> results) where T : Component
    {
        if (!slot.IsActive)
            return;
        if (OwnParts.IsOtherBody(slot, root))
            return;
        foreach (var comp in slot.Components)
            if (comp is T t) results.Add(t);
        foreach (var child in slot.Children)
            CollectRecursive<T>(child, root, results);
    }
}
