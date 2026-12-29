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
    // sizes and places of the slices are in ContextMenuRing, where the icon and the words stand in one is in
    // ContextMenuFace - xlinka
    private const float PieceText = 12.6f;
    private const float PieceIcon = 13f;
    private const float PieceIconGap = 4f;
    private const float PiecePad = 9f;
    private const float PieceCorner = 7f;
    // a filled slice. the rim arc at rest is thinner than this, the arc rounds it as far as it goes
    private const float SliceCorner = 10f;
    // degrees kept free at either end of a rim arc and of a filled slice
    private const float RimInset = 3f;
    private const float FilledInset = 0.6f;
    private const float ShadowSoftness = 13f;
    private const float LineWidth = 1.1f;
    private const float LineInset = 12f;
    // most of the window the ring may take, the size setting stops there
    private const float ScreenShare = 0.96f;
    private const float SwitchWidth = 20f;
    private const float SwitchHeight = 10.5f;
    private const float SwitchKnob = 6f;
    private const float SwitchGap = 4f;
    private const float StateText = 12.2f;
    private const float StateHeight = 12.5f;
    // the round badge in the outer corner of a slice, an arrow for one that opens a page, a dot for one of a set. the
    // dot goes over the words when theres no icon
    private const float BadgeRadius = 7f;
    private const float BadgeIn = 20f;
    private const float BadgeArrow = 9f;
    private const float ChoiceRadius = 5.5f;
    private const float ChoiceDot = 2.9f;
    // pointer can go this far past the outermost control before the menu closes
    private const float EdgeMargin = 30f;
    private const float EdgeMin = 150f;
    private const float AnimationRate = 8f;
    private const float OpeningScale = 0.92f;
    private const float ClosingScale = 1.04f;
    // slices stagger in over this fraction of the open animation
    private const float Stagger = 0.35f;
    // a value runs along the rim of a plate as big as the ring, open at the bottom where back hangs
    private const float DialStart = 135f;
    private const float DialSweep = 270f;
    private const float DialGap = 90f;
    // a stick pushed this near straight down counts as aiming at back
    private const float DialGapAim = (360f - DialSweep) * 0.5f - 4f;
    // a press this near straight down picks neither end
    private const float DialGapDead = 25f;
    private const float DialTrack = 6f;
    private const float DialKnob = 10f;
    private const float DialCore = 3.4f;
    private const int DialTicks = 10;
    private const float DialTickIn = 14.5f;
    private const float DialWheelStep = 0.02f;
    // the slider presses from the hub to this far past the rim
    private const float DialPress = ContextMenuRing.Rim + 14f;
    // track along the bottom of a value's column
    private const float ValueBar = 40f;
    private const float ValueBarHeight = 3.5f;
    // pad for a two or four way item, see ContextMenuPad. square the dot gets dragged on while pressed, stays where
    // released
    // it sits on a round plate, way names between the square and the rim, item name above, value below, back outside -xlinka
    private const float PadHalf = 86f;
    private const float PadCorner = 18f;
    // middle to the dot at either end of an axis
    private const float PadTravel = 71f;
    private const float PadDot = 10.5f;
    // presses this far off the frame still take the dot, to the edge
    private const float PadGrab = 6f;
    // seconds the stick has to push down against the bottom edge before it goes back
    private const float PadBackHold = 0.6f;
    // full stick moves the dot this much of an axis per second, it stays where it stops
    private const float PadStickSpeed = 1.4f;
    private const float PadStickRest = 0.2f;
    private const float PadMark = 14f;
    // VR, how far past the summoning pointer the ring opens
    // a hand carrying something on its beam reads this to keep the load behind the ring -xlinka
    public const float OpenDistance = 0.09f;
    // millimetres to a canvas unit in a headset at user scale and size 1, a label on it is a degree tall at half a metre
    private const float HeadsetRingScale = 0.66f;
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
    private BuiltDial? _dial;
    // current pad, when the page is a pad
    private BuiltPad? _pad;

    private readonly ContextMenuItem _previousWindow = new() { Label = ContextMenuText.Previous.Resolve(), IconPath = "back", Colour = RingColour.Previous, OnPressed = _ => { } };
    private readonly ContextMenuItem _nextWindow = new() { Label = ContextMenuText.Next.Resolve(), IconPath = "forward", Colour = RingColour.Next, OnPressed = _ => { } };
    // every page the ring went into gets this outside at the bottom. the hub goes back too but nobody found it and a
    // stick flick could never reach it, so people got stuck in submenus -xlinka
    private readonly ContextMenuItem _back = new() { Label = ContextMenuText.Back.Resolve(), IconPath = "back", Colour = RingColour.Back, OnPressed = _ => { } };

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
    public void OpenConfirm(string title, string confirmLabel, float[] confirmColor, Action onConfirm, ContextMenuContext? context = null,
        int? colour = null, string? icon = null, bool destructive = false)
    {
        var page = new ContextMenuPage(title);
        page.AddItem(new ContextMenuItem
        {
            Label = confirmLabel,
            FillColor = confirmColor,
            Colour = colour,
            IconPath = icon,
            Destructive = destructive,
            OnPressed = _ => { Close(); onConfirm?.Invoke(); },
        });
        page.AddItem(new ContextMenuItem
        {
            Label = ContextMenuText.Cancel.Resolve(),
            IconPath = "close",
            Colour = RingColour.Cancel,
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
            OpenDial(item);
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
            // its Refresh updates the slice still under the pointer
            item.OnPressed?.Invoke(item);
        }
        else
        {
            var pressed = item.OnPressed;
            Close();
            pressed?.Invoke(item);
        }
    }

    private void OpenDial(ContextMenuItem item)
    {
        if (WindowOf(item) is int window and >= 0)
            _window = window;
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
        var pages = PagesOf(page, out _);
        for (int window = 0; window < pages.Count; window++)
        {
            if (pages[window].Contains(item))
                return window;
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

    // a state change remakes the ring since state decides whether the slice is a button
    private void RefreshItems()
    {
        if (!_shown || _closing || _canvasSlot == null || _canvasSlot.IsDestroyed)
            return;
        bool remake = false, words = false;
        foreach (var built in _builtItems)
        {
            var item = built.Item;
            if (item.Refresh == null)
                continue;
            bool enabled = item.IsEnabled;
            if (!item.Refresh(item))
                continue;
            if (item.IsEnabled != enabled || built.Marked != MarkedAs(item))
            {
                remake = true;
                continue;
            }
            (built.Rich, built.Content) = LabelText(item);
            if (built.Label != null)
            {
                var (rich, said) = SliceText(item);
                built.Label.RichText.Value = rich;
                words |= built.Label.Content.Value != said;
                built.Label.Content.Value = said;
            }
            Colour(built);
            if (built.Icon != null && item.IconAsset != null && !ReferenceEquals(built.Icon.Texture.Target, item.IconAsset))
                built.Icon.Texture.Target = item.IconAsset;
            else if (built.Icon != null && item.IconAsset == null && IconName(item) is { } name && name != built.IconName)
            {
                using var own = World.EnterLocalUserAllocation();
                built.IconName = name;
                built.Icon.Texture.Target = IconProvider(name);
            }
        }
        if (remake)
            RebuildVisual(pageChange: true);
        else if (words)
            PlaceFaces();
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
        PlaceOnceMeasured();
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
        bool pressed = built.Button is { IsDestroyed: false } button && button.Pushed.Value;
        float on = item.IsToggle ? Smoother(built.On) : 0f;
        float hover = Smoother(built.Hover);
        var look = built.Outer ? ContextMenuPaint.Piece(built.Hue, enabled, hover, pressed)
            : built.Paint is { } paint ? ContextMenuPaint.Painted(paint, item.Ink, enabled, on, hover, pressed)
            : ContextMenuPaint.Calm(built.Hue, enabled, on, hover, pressed);
        if (built.Paint == null && enabled && item.Ink is { } ink)
            look.Ink = look.Glyph = ink;

        var arc = built.Arc;
        arc.Tint.Value = Faded(look.Ground, appear);
        arc.OutlineColor.Value = Faded(look.Edge, appear);
        arc.OutlineThickness.Value = look.EdgeWidth;
        if (!built.Outer)
        {
            // the colour runs in from the rim until the slice is full
            float inset = Between(MathF.Min(RimInset, built.Width * 0.1f), FilledInset, look.Fill);
            float slide = (1f - appear) * -8f;
            arc.AngleStart.Value = built.Middle - built.Width * 0.5f + inset;
            arc.ArcLength.Value = built.Width - inset * 2f;
            arc.OuterRadius.Value = built.Rim + ContextMenuRing.Grow * look.Out + slide;
            arc.InnerRadius.Value = Between(built.Rim - ContextMenuRing.RimWidth, ContextMenuRing.Inner + 2.5f, look.Fill) + slide;
        }
        if (built.Icon != null)
            built.Icon.Tint.Value = Faded(built.OwnPicture ? color.White.WithAlpha(enabled ? 1f : 0.45f) : look.Glyph, appear);
        if (built.Backing != null)
            built.Backing.Color.Value = Faded(DashTheme.Panel, appear * (enabled ? 0.9f : 0.5f));
        if (built.Label != null)
            built.Label.Color.Value = Faded(look.Ink, appear);
        float shown = appear * (enabled ? 1f : 0.6f);
        if (built.Badge != null)
        {
            built.Badge.Tint.Value = built.Choice ? color.Transparent : Faded(color.Black.WithAlpha(0.22f), shown);
            built.Badge.OutlineColor.Value = Faded(built.Choice ? color.Lerp(look.Ink.WithAlpha(0.5f), look.Mark, on) : look.Mark.WithAlpha(0.85f), shown);
        }
        if (built.Dot != null)
            built.Dot.Tint.Value = Faded(look.Mark, shown * on);
        if (built.Branch != null)
            built.Branch.Tint.Value = Faded(look.Glyph, shown);
        if (built.Switch != null && built.Knob != null)
        {
            built.Switch.Color.Value = Faded(look.Mark, shown * on);
            built.Switch.OutlineColor.Value = Faded(color.Lerp(look.Ink.WithAlpha(0.55f), look.Mark, on), shown);
            built.Knob.DrawRect.Value = Inside(new float2(KnobX(on), 0f), new float2(SwitchKnob, SwitchKnob), new float2(SwitchWidth, SwitchHeight));
            built.Knob.Tint.Value = Faded(color.Lerp(look.Ink.WithAlpha(0.75f), ContextMenuPaint.InkOn(look.Mark), on), shown);
        }
        if (built.State != null)
        {
            built.State.Content.Value = ContextMenuText.Cached(built.On >= 0.5f ? ContextMenuText.On : ContextMenuText.Off);
            built.State.Color.Value = Faded(look.Ink.WithAlpha(look.Ink.a * Between(0.82f, 1f, MathF.Max(on, hover))), appear);
        }
        if (built.ValueFill != null && item.ReadValue != null)
        {
            float value = ContextMenuDial.Clamp01(item.ReadValue());
            float zero = ContextMenuDial.Clamp01(item.ZeroAt ?? 0f);
            float run = MathF.Max(ValueBarHeight / ValueBar, MathF.Abs(value - zero));
            built.ValueFill.DrawRect.Value = new Rect(System.Math.Clamp(MathF.Min(value, zero), 0f, 1f - run), 0f, run, 1f);
            built.ValueTrack!.Tint.Value = Faded(look.Ink.WithAlpha(0.16f), appear);
            built.ValueFill.Tint.Value = Faded(MathF.Abs(value - zero) > 0.001f ? look.Mark : color.Transparent, appear);
            int percent = (int)MathF.Round(value * 100f);
            if (built.Percent != percent && built.Label != null)
            {
                built.Percent = percent;
                built.Label.Content.Value = SliceText(item).Content;
            }
        }
        if (built.PadFrame != null && built.PadSpot != null && item.Pad?.Read != null)
        {
            var at = item.Pad.Clamp(item.Pad.Read());
            built.PadSpot.DrawRect.Value = Inside(at * ((PadMark - 5f) * 0.5f), new float2(5f, 5f), new float2(PadMark, PadMark));
            built.PadFrame.OutlineColor.Value = Faded(look.Ink.WithAlpha(0.55f), appear);
            built.PadSpot.Tint.Value = Faded(look.Mark, appear);
        }
    }

    private static float Between(float from, float to, float share) => from + (to - from) * share;

    private void UpdateCenter(BuiltItem? hovered, float shown, float delta)
    {
        var center = _center;
        if (center == null || center.Disc.IsDestroyed)
            return;
        bool own = hovered == null && !_closing && !center.Button.IsDestroyed;
        bool hubHover = own && center.Button.Hovered.Value;
        bool hubPress = hubHover && center.Button.Pushed.Value;
        center.Pointed = MoveTowards(center.Pointed, hovered != null || hubHover ? 1f : 0f, delta * AnimationRate * 1.5f);
        center.Shadow.Tint.Value = Faded(Shadow, shown);
        center.Ring.Tint.Value = Faded(ContextMenuPaint.Plate, shown);
        center.Ring.OutlineColor.Value = Faded(Hairline, shown);
        if (center.Lines != null)
            center.Lines.Tint.Value = Faded(Line, shown);
        center.Disc.Tint.Value = Faded(hubPress ? HubPressed : hubHover ? HubHover : HubRest, shown);
        center.Disc.OutlineColor.Value = Faded(color.Lerp(HubRim, DashTheme.Accent, Smoother(center.Pointed)), shown);
        // a dial has words of its own in there
        if (_dial != null)
            return;
        center.Label.Color.Value = Faded(DashTheme.Text, shown);

        string detail;
        if (hovered != null)
        {
            var item = hovered.Item;
            // a toggle's whole label repeats on or off, the slice says that already
            string? word = item.IsToggle && item.Word is { Length: > 0 } shorter ? shorter : null;
            center.Label.RichText.Value = word == null && hovered.Rich;
            center.Label.Content.Value = word ?? hovered.Content;
            if (ReferenceEquals(item, _previousWindow))
                detail = center.PreviousText;
            else if (ReferenceEquals(item, _nextWindow))
                detail = center.NextText;
            else if (ReferenceEquals(item, _back))
                detail = center.BackText;
            else if (!string.IsNullOrEmpty(item.Detail))
                detail = item.Detail;
            else if (!string.IsNullOrEmpty(item.Hint))
                detail = item.Hint;
            else if (item.IsToggle)
                detail = ContextMenuText.Cached(item.IsToggled ? ContextMenuText.On : item.IsChoice ? ContextMenuText.Select : ContextMenuText.Off);
            else if (item.IsValue)
                detail = PercentOf(item);
            else if (item.IsPad)
                detail = item.Pad!.Describe(item.Pad.Clamp(item.Pad.Read!()), brief: true);
            else
                detail = "";
        }
        else
        {
            center.Label.RichText.Value = false;
            center.Label.Content.Value = ContextMenuText.Cached(HasPageHistory ? ContextMenuText.Back : ContextMenuText.Close);
            detail = center.WindowText;
        }
        // a question stays up over its answers, any other page name makes room for the entry
        string title = hovered == null || center.Asks ? center.TitleText : "";
        center.Detail.Content.Value = detail;
        if (center.Words.Lay(_font is { IsDestroyed: false } ? _font.Asset : null, title, center.Label.Content.Value ?? "", center.Label.RichText.Value, detail ?? ""))
        {
            if (center.Title != null)
                PutHubText(center.Title, center.Words.TitleSpot);
            PutHubText(center.Label, center.Words.LabelSpot);
            PutHubText(center.Detail, center.Words.DetailSpot);
        }
        if (center.Title != null)
        {
            center.Title.Content.Value = center.Words.NoTitle ? "" : title;
            center.Title.Color.Value = Faded(HubDim, shown);
        }
        center.Detail.Color.Value = Faded(HubDim, shown);
        LayoutBall(center, hovered, shown, delta);
    }

    // eases after the stick and fades in as it leaves rest, takes the lit item's colour and fills once armed -xlinka
    private void LayoutBall(BuiltCenter center, BuiltItem? hovered, float shown, float delta)
    {
        if (center.Ball == null)
        {
            if (_closing || _ballShow <= 0f)
                return;
            BuildBall(center);
        }
        if (center.Ball!.IsDestroyed || center.BallCore.IsDestroyed)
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
    private static readonly color HubRest = Faded(DashTheme.Panel, 0.98f);
    // a bit brighter than the dashs dim text, the small lines have to read on a hovered hub too
    private static readonly color HubDim = color.Lerp(DashTheme.TextDim, DashTheme.Text, 0.2f);
    // the menu opens under the pointer, so this is the hub people see first. barely lighter than the ring
    private static readonly color HubHover = Faded(color.Lerp(DashTheme.Panel, DashTheme.Surface, 0.5f), 0.98f);
    private static readonly color HubPressed = DashTheme.SurfacePressed;
    private static readonly color HubRim = color.Lerp(DashTheme.Accent, DashTheme.Panel, 0.5f);
    // the blend is linear, this little white already reads as a thin grey line on the dark ring
    private static readonly color Line = new(1f, 1f, 1f, 0.026f);
    private static readonly color Hairline = new(1f, 1f, 1f, 0.022f);
    private static readonly color Shadow = new(0f, 0f, 0f, 0.55f);
    private static readonly color Faint = new(1f, 1f, 1f, 0.03f);
    private static readonly color Track = new(1f, 1f, 1f, 0.032f);
    private static readonly color Tick = new(1f, 1f, 1f, 0.1f);
    private static readonly color TickPassed = new(1f, 1f, 1f, 0.56f);

    // red for destroying, colours set by content stay as they are, ours come from RingColour and the rest get a steady one
    // from their name. the slices next to it never change that - xlinka
    private static void Colour(BuiltItem built)
    {
        var item = built.Item;
        built.Paint = PaintOf(item);
        built.Hue = HueOf(item);
        built.Accent = built.Paint ?? built.Hue.Tone;
    }

    private static color? PaintOf(ContextMenuItem item)
    {
        if (item.Paint is { } own)
            return own.WithAlpha(1f);
        if (item.Swatch && item.FillColor is { Length: >= 3 } fill)
            return new color(fill[0], fill[1], fill[2], 1f).ToLinear();
        return null;
    }

    private static ContextMenuPaint.Hue HueOf(ContextMenuItem item)
        => item.Destructive ? ContextMenuPaint.Red : ContextMenuPaint.Of(item.Colour ?? ActionColour.FromName(Stem(ContextMenuEntry.Plain(item.Label))));

    public color ColourOf(ContextMenuItem item) => PaintOf(item) ?? HueOf(item).Tone;

    // drops the part that changes, so "Hat: On" and "Hat: Off" or "Glow 40%" keep one colour
    private static string Stem(string name)
    {
        int colon = name.IndexOf(':');
        if (colon > 0)
            name = name[..colon];
        if (name.TrimEnd().EndsWith('%'))
        {
            int end = 0;
            while (!char.IsDigit(name[end]) && name[end] != '%')
                end++;
            if (end > 0)
                name = name[..end];
        }
        return name.Trim();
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

        // a drag that runs on past the edge still belongs to the pad or the dial
        if (_pad is { Dragging: true } || _dial is { Dragging: true })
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

    // a press on the dial turns it via TurnDial. with nothing holding it the stick does while its pushed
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

        dial.Turning = false;
        // canvas dropped the press without a release
        if (dial.Dragging && (dial.Band.IsDestroyed || !dial.Band.Pushed.Value))
            dial.Dragging = false;
        if (dial.Dragging)
            return;
        var side = CurrentContext?.Side;
        var actions = Engine.Current?.InputInterface?.Actions;
        if (side != null && actions != null && HasStick(side.Value))
        {
            var push = actions.Interaction(side.Value).Stick.Value;
            float magnitude = MathF.Sqrt(push.x * push.x + push.y * push.y);
            if (magnitude >= FlickEngageThreshold)
            {
                float angle = ContextMenuDial.AngleAt(push.x, push.y);
                // pushed from rest straight into the gap is aiming at the back piece there and turns nothing, let go to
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
                    if (dial.Stick.Point(angle, DialStart, DialSweep) is float value)
                    {
                        dial.Pointer.Yield();
                        SetDial(dial, value);
                    }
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
    }

    private void TurnDial(BuiltDial dial, UIInteractionContext context)
    {
        if (!ReferenceEquals(dial, _dial) || _closing || !dial.Item.IsEnabled || !dial.Item.IsValue)
            return;
        var point = context.PointIn(dial.Band.Slot);
        // no direction to speak of in the middle, and coming out on the other side is no swing through the gap
        if (point.Length < ContextMenuRing.Hub)
        {
            dial.Pointer.Centre();
            dial.Caught = false;
            return;
        }
        float angle = ContextMenuDial.AngleAt(point.x, point.y);
        if (!dial.Caught && MathF.Abs(ContextMenuRing.Between(DialGap, angle)) < DialGapDead)
            return;
        dial.Caught = true;
        if (dial.Pointer.Point(angle, DialStart, DialSweep) is not float value)
            return;
        dial.Stick.Yield();
        SetDial(dial, value);
    }

    private void SetDial(BuiltDial dial, float value)
    {
        var item = dial.Item;
        float current = ContextMenuDial.Clamp01(item.ReadValue!());
        value = ContextMenuDial.Clamp01(value);
        if (MathF.Abs(value - current) < 1e-4f)
            return;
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
        // a dial or pad owns the stick, its back piece takes its own gesture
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

    // the slice the stick points at. undo, redo, back and the pages take a small share of the directions they stand in, see
    // ContextMenuRing.Aim. off or empty places go to the nearest one so there is never a dead zone. pressable items only
    private ContextMenuItem? FindItemAtAngle(float angle)
    {
        ContextMenuItem? best = null;
        float bestDistance = float.MaxValue;
        foreach (var built in _builtItems)
        {
            var item = built.Item;
            if (!item.IsEnabled || built.Button == null)
                continue;
            float distance = MathF.Max(0f, MathF.Abs(ContextMenuRing.Between(item.AngleMiddle, angle)) - item.ArcLength * 0.5f);
            if (built.Outer && distance <= 0f)
                return item;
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
            _menuRoot.LocalScale.Value = float3.One * (DesktopScalePerMetre * EngineSettings.ContextMenuSizeVR * distance / parentScale);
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
    private const float DesktopScalePerMetre = 1.5f;

    // half the width and height of the largest ring a page can make, outer pieces and all, so one opened near the window edge
    // pulls in far enough to show whole
    private static float2 FitReach
    {
        get
        {
            float rim = ContextMenuRing.RimFor(EngineSettings.ContextMenuItems);
            return new float2(rim + ContextMenuRing.Grow, ContextMenuRing.Outermost(rim));
        }
    }

    // slope of the lens the window is drawn with now, a zoom and a camera that took the view included - xlinka
    private static float LensSlope(Input.InputInterface? input)
        => MathF.Tan(System.Math.Clamp(input?.DesktopCameraFovY ?? 75f, 1f, 179f) * 0.5f * (MathF.PI / 180f));

    // menu scale per metre of depth on a screen. the size setting at the stock lens, grown by the slope of a wider one
    // so the ring covers the same share of the window at any field of view. it follows the lens drawn now rather than
    // the field of view setting, so a zoom or a camera with its own lens never blows it up or shrinks it - xlinka
    private static float ScreenScalePerMetre(Input.InputInterface? input)
        => MathF.Min(DesktopScalePerMetre * EngineSettings.ContextMenuSize * LensSlope(input) / ReferenceSlope * HandheldGrowth(input), MostOnScreen(input));

    // largest scale where a full ring still fits the window, whatever the size setting, window shape or slice count
    private static float MostOnScreen(Input.InputInterface? input)
    {
        var reach = FitReach;
        float slope = LensSlope(input);
        return ScreenShare * MathF.Min(slope / reach.y, slope * (input?.DesktopViewportAspect ?? 16f / 9f) / reach.x) / CanvasScale;
    }

    // a phone grows the ring as much as it grows the dash, MostOnScreen keeps the largest page on the window - xlinka
    private static float HandheldGrowth(Input.InputInterface? input)
    {
        float compact = Input.HandheldScreen.Compact(input, UserspaceDashboard.DesignWidth, UserspaceDashboard.DesignHeight, layoutFloor: false);
        return compact >= 1f ? 1f : 1f / compact;
    }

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
        var reach = FitReach * (CanvasScale * ScreenScalePerMetre(input));
        float limitX = MathF.Max(1f - reach.x / tanX, 0f);
        float limitY = MathF.Max(1f - reach.y / tanY, 0f);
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
            Keep(_font);
        }
        _icons.Clear();
    }

    private sealed class BuiltItem
    {
        public ContextMenuItem Item = null!;
        // a piece outside the ring, not a slice of it
        public bool Outer;
        public float Middle;
        public float Width;
        public float Rim;
        public ArcSegment Arc = null!;
        public ArcButton? Button;
        public ContextMenuFace.Part Face = null!;
        public Text? Label;
        public Image? Icon;
        public string? IconName;
        // the icon is a picture from content, never tint it
        public bool OwnPicture;
        public RoundedPanel? Backing;
        // the arrow of an entry that opens a page, or the ring and dot of one of a set
        public ArcSegment? Badge;
        public ArcSegment? Dot;
        public Image? Branch;
        public bool Choice;
        public RoundedPanel? Switch;
        public Image? Knob;
        public Text? State;
        public Image? ValueTrack;
        public Image? ValueFill;
        public int Percent;
        public RoundedPanel? PadFrame;
        public Image? PadSpot;
        // what it got built with, if the item changes kind the ring has to be rebuilt
        public Marks Marked;
        // eases to 1 while the toggle is on, the slice lights and the knob slides with it
        public float On;
        public color? Paint;
        public ContextMenuPaint.Hue Hue;
        public color Accent;
        public bool Hovered;
        public float Hover;
        public bool Rich;
        public string Content = "";
    }

    [Flags]
    private enum Marks
    {
        None = 0,
        Icon = 1,
        Backing = 2,
        Opens = 4,
        Switch = 8,
        Choice = 16,
        Value = 32,
        Pad = 64,
        Words = 128,
    }

    private Marks MarkedAs(ContextMenuItem item)
    {
        var marks = HasIcon(item) ? Marks.Icon : Marks.None;
        if (WantsBacking(item))
            marks |= Marks.Backing;
        if (item.IsToggle)
            marks |= item.IsChoice ? Marks.Choice : Marks.Switch;
        else if (LeadsOn(item))
            marks |= Marks.Opens;
        if (item.IsValue)
            marks |= Marks.Value;
        if (item.IsPad)
            marks |= Marks.Pad;
        if (item.Label.Length > 0)
            marks |= Marks.Words;
        return marks;
    }

    private sealed class BuiltCenter
    {
        public ArcSegment Shadow = null!;
        public ArcSegment Ring = null!;
        public DashedRim? Lines;
        public ArcSegment Disc = null!;
        public ArcButton Button = null!;
        public Text? Title;
        public Text Label = null!;
        public Text Detail = null!;
        public readonly ContextMenuHub Words = new();
        // 1 while anything is under the pointer
        public float Pointed;
        // the page is a question and its name the question itself
        public bool Asks;
        public ArcSegment? Ball;
        public ArcSegment BallCore = null!;
        public RectTransform BallRect = null!;
        // furthest the ball goes from the middle, short of the slices -xlinka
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
        public ArcButton Band = null!;
        public ArcSegment Fill = null!;
        public ArcSegment Track = null!;
        // the part turned up
        public ArcSegment Turned = null!;
        public readonly ArcSegment[] Ticks = new ArcSegment[DialTicks + 1];
        public RoundedPanel Hand = null!;
        public ArcSegment Knob = null!;
        public ArcSegment Core = null!;
        public ArcSegment? Default;
        public Text Title = null!;
        public Text Value = null!;
        public Text Small = null!;
        public Text Low = null!;
        public Text High = null!;
        public readonly ContextMenuDial.Follower Pointer = new();
        public readonly ContextMenuDial.Follower Stick = new();
        // eases after the value
        public float Shown;
        public float Grip;
        public bool Dragging;
        // the drag has been outside the gap
        public bool Caught;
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
        public ArcSegment Shadow = null!;
        public ArcSegment Plate = null!;
        public Text Title = null!;
        public Text Value = null!;
        public float2 Shown;
        public float Grip;
        public bool Dragging;
        public bool Steering;
        // seconds the stick has pushed down against the bottom edge
        public float BackHold;
        public ArcSegment BackProgress = null!;
    }

    private sealed class Arrangement
    {
        public List<ContextMenuItem> Slices = null!;
        // outside the ring, left to right
        public readonly List<ContextMenuItem> Top = new();
        public readonly List<ContextMenuItem> Bottom = new();
        public float Rim;
        public float Edge = EdgeMin;
        public int Window;
        public int Windows = 1;
    }

    private List<List<ContextMenuItem>> PagesOf(ContextMenuPage page, out List<ContextMenuItem> history)
    {
        history = new List<ContextMenuItem>();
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
        return ContextMenuRing.Pages(primary, System.Math.Max(1, EngineSettings.ContextMenuItems), keepGroups: page.IsRoot);
    }

    private Arrangement Arrange(ContextMenuPage page, int window)
    {
        var result = new Arrangement();
        var pages = PagesOf(page, out var history);
        result.Windows = pages.Count;
        result.Window = window = System.Math.Clamp(window, 0, pages.Count - 1);
        result.Slices = pages[window];
        result.Top.AddRange(history);
        if (pages.Count > 1)
            result.Bottom.Add(_previousWindow);
        if (WantsBack(page))
            result.Bottom.Add(_back);
        if (pages.Count > 1)
            result.Bottom.Add(_nextWindow);
        result.Rim = ContextMenuRing.RimFor(result.Slices.Count);
        result.Edge = MathF.Max(EdgeMin, (result.Top.Count + result.Bottom.Count > 0
            ? ContextMenuRing.Outermost(result.Rim) : result.Rim + ContextMenuRing.Grow) + EdgeMargin);
        _back.Label = ContextMenuText.Cached(ContextMenuText.Back);
        _previousWindow.Label = ContextMenuText.Cached(ContextMenuText.Previous);
        _nextWindow.Label = ContextMenuText.Cached(ContextMenuText.Next);
        return result;
    }

    // the first ring is laid out before its font is in and a chinese one before its letters are, once they come everything
    // gets placed again by real widths
    private void PlaceOnceMeasured()
    {
        if (!_guessed || RingFont is not { } font || font.CacheGeneration == _laidLetters)
            return;
        _guessed = false;
        _laidLetters = font.CacheGeneration;
        PlaceFaces();
        foreach (bool top in new[] { true, false })
            PlacePieces(_builtItems.FindAll(built => built.Outer && built.Middle > 180f == top), top);
    }

    // a width had a letter missing, and how many letters the font knew then
    private bool _guessed;
    private int _laidLetters;

    private float WordsWide(string words)
    {
        var run = ContextMenuFace.Measure(RingFont, words);
        _guessed |= !run.Whole;
        return run.One;
    }

    private Lumora.Core.Assets.FontSet? RingFont
        => _font is { IsDestroyed: false } && _font.Asset is { IsValid: true } font ? font : null;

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
        _guessed = false;
        _laidLetters = RingFont?.CacheGeneration ?? -1;
        _flickItem = null;
        ResetStick();
        _closing = false;
        ClearCanvases();
        _canvasSlot = _menuRoot.AddSlot("Canvas");
        _openLerp = 0f;
        _openRate = pageChange ? AnimationRate * 1.5f : AnimationRate;
        var page = CurrentPage;
        var dialed = page?.Dial;
        _canvasSlot.LocalScale.Value = float3.One * (CanvasScale * OpeningScale);
        DialFor(dialed);
        Arrangement? layout = null;
        if (page != null && dialed == null)
        {
            foreach (var item in page.Items)
                item.Refresh?.Invoke(item);
            layout = Arrange(page, _window);
            _window = layout.Window;
            _windowCount = layout.Windows;
        }
        else
        {
            _window = 0;
            _windowCount = 1;
        }
        _edgeRadius = dialed != null ? ContextMenuRing.Outermost(ContextMenuRing.Rim) + EdgeMargin : layout?.Edge ?? EdgeMin;

        // centred root rect, everything is laid out around its middle
        // it reaches as far as the pointer can go before the menu closes
        var rootRect = _canvasSlot.AttachComponent<RectTransform>();
        rootRect.OffsetMin.Value = new float2(-_edgeRadius, -_edgeRadius);
        rootRect.OffsetMax.Value = new float2(_edgeRadius, _edgeRadius);
        var canvas = _canvasSlot.AttachComponent<Canvas>();
        canvas.FollowTextScale = true;
        // only the owner's pointers reach it, the overlay below only applies on the owner's machine
        canvas.Exclusive.Target = World.LocalUser;
        // SortingOrder wins the transparent sort, Overlay skips the depth test, or world geometry clips into the menu
        // other viewers, ring stands in the world, depth tested -xlinka
        canvas.SortingOrder.Value = 10000;
        canvas.Overlay.Value = true;
        // reading side only. the owner's overlay draws both sides whatever this says, but depth tested with no culling
        // has no shipped ui shader, so on everyone else's machine every slice, rim and icon needed a shader written and
        // compiled there while the words drew with a shipped one. the words only read from the front anyway - xlinka
        canvas.Culling.Value = Lumora.Core.Assets.Culling.Back;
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

        int slices = layout.Slices.Count;
        BuildCenter(layout.Rim, slices);
        bool stacked = !page!.IsRoot && layout.Top.Count + layout.Bottom.Count == 0;
        for (int i = 0; i < slices; i++)
            BuildSlice(layout.Slices[i], ContextMenuRing.Middle(i, slices, stacked), ContextMenuRing.Width(slices), layout.Rim);
        LayFaces();
        BuildPieces(layout.Top, top: true, slices, layout.Rim);
        BuildPieces(layout.Bottom, top: false, slices, layout.Rim);
        // all the arcs, then all the panels, then the pictures, then the words, so shapes and words take a draw each and not one
        // per slice. theres twelve draw priorities on an overlay and everything past those gets sorted however godot likes - xlinka
        foreach (var built in _builtItems)
            BuildMarks(built);
        foreach (var built in _builtItems)
            BuildIcon(built);
        foreach (var built in _builtItems)
            BuildWords(built);
        BuildHubWords();
        PlaceFaces(lay: false);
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

    private void BuildCenter(float rim, int slices)
    {
        var center = _canvasSlot.AddSlot("Center");
        float lines = rim - LineInset;
        CenterRect(center.AttachComponent<RectTransform>(), float2.Zero, new float2(lines * 2f, lines * 2f));
        // only its soft edge shows, on both sides of the ring
        var shadow = center.AttachComponent<ArcSegment>();
        shadow.ArcLength.Value = 360f;
        shadow.InnerRadius.Value = ContextMenuRing.Inner;
        shadow.OuterRadius.Value = rim;
        shadow.OutlineThickness.Value = 0f;
        shadow.EdgeSoftness.Value = ShadowSoftness;
        var ring = center.AttachComponent<ArcSegment>();
        ring.ArcLength.Value = 360f;
        ring.InnerRadius.Value = ContextMenuRing.Inner;
        ring.OuterRadius.Value = rim;
        ring.OutlineThickness.Value = 1f;
        _center = new BuiltCenter { Shadow = shadow, Ring = ring };
        // dashes round a circle as tall as the ring is wide, one between every two slices. two slices have empty ring between
        // them and one has nothing to be kept apart from
        if (slices > 2)
        {
            float tall = lines - ContextMenuRing.Inner - LineInset;
            var dashes = _center.Lines = center.AttachComponent<DashedRim>();
            dashes.CornerRadius.Value = lines;
            dashes.Thickness.Value = tall;
            dashes.Dash.Value = LineWidth;
            dashes.Gap.Value = MathF.PI * 2f * (lines - tall * 0.5f) / slices - LineWidth;
        }
        var disc = _center.Disc = center.AttachComponent<ArcSegment>();
        disc.ArcLength.Value = 360f;
        disc.InnerRadius.Value = 0f;
        disc.OuterRadius.Value = ContextMenuRing.Hub;
        disc.OutlineThickness.Value = 1.3f;
        var button = _center.Button = center.AttachComponent<ArcButton>();
        button.PressArea = new ArcButton.Area(0f, 360f, 0f, HubReach);
        button.Clicked += (_, _) => PopPage();
        _center.BallTravel = ContextMenuRing.Inner - BallRadius - 2f;
    }

    // hub and slices meet halfway in the gap between them
    private const float HubReach = (ContextMenuRing.Hub + ContextMenuRing.Inner) * 0.5f;

    private void BuildHubWords()
    {
        // in the middle slot, so they and the stick ball get one of the first of the few draw priorities a menu has
        var center = _center!;
        var middle = center.Disc.Slot;
        // once per layout, not per frame
        center.TitleText = HubTitle(CurrentPage);
        center.Asks = !HasPageHistory && CurrentPage?.IsRoot != true;
        // hovering back names the page it goes to
        center.BackText = _pageStack.Count > 0 ? HubTitle(_pageStack.Peek()) : "";
        if (_windowCount > 1)
        {
            center.WindowText = ContextMenuText.Page(_window + 1, _windowCount);
            center.PreviousText = ContextMenuText.Page((_window + _windowCount - 1) % _windowCount + 1, _windowCount);
            center.NextText = ContextMenuText.Page((_window + 1) % _windowCount + 1, _windowCount);
        }
        if (center.TitleText.Length > 0)
        {
            center.Title = AddMenuText(middle, "Page", float2.Zero, new float2(80f, 14f), 11f, 10f);
            center.Title.RichText.Value = false;
        }
        center.Label = AddMenuText(middle, "Action", float2.Zero, new float2(100f, 20f), 15f, 12f);
        center.Detail = AddMenuText(middle, "State", float2.Zero, new float2(90f, 28f), 11f, 10f);
        center.Detail.RichText.Value = false;
    }

    // made the first time a stick leaves rest, most rings never see one
    private void BuildBall(BuiltCenter center)
    {
        using var own = World.EnterLocalUserAllocation();
        // the stick ball sits over the hub words and never takes the laser -xlinka
        var ball = center.Disc.Slot.AddSlot("Ball");
        center.BallRect = ball.AttachComponent<RectTransform>();
        CenterRect(center.BallRect, float2.Zero, new float2(BallRadius * 4f, BallRadius * 4f));
        center.Ball = ball.AttachComponent<ArcSegment>();
        center.Ball.AngleStart.Value = 0f;
        center.Ball.ArcLength.Value = 360f;
        center.Ball.InnerRadius.Value = 0f;
        center.Ball.OuterRadius.Value = BallRadius;
        center.Ball.OutlineThickness.Value = 1.5f;
        center.Ball.EdgeSoftness.Value = 0.6f;
        center.Ball.HitTarget.Value = false;
        center.Ball.Tint.Value = color.Transparent;
        center.Ball.OutlineColor.Value = color.Transparent;
        center.BallCore = DecorativeArc(ball, "Core", 0f, 2.5f);
        center.BallCore.HitTarget.Value = false;
    }

    private static string HubTitle(ContextMenuPage? page)
        => page is { IsRoot: false, Title: { Length: > 0 } named } ? named.ToUpperInvariant() : "";

    private static bool Actionable(ContextMenuItem item)
        => item.IsEnabled && (item.OnPressed != null || item.SubPage != null || item.OnButton != null || item.IsValue || item.IsPad);

    private static bool LeadsOn(ContextMenuItem item) => item.SubPage != null || item.OpensPage;

    private void BuildSlice(ContextMenuItem item, float middle, float width, float rim)
    {
        item.AngleStart = middle - width * 0.5f;
        item.ArcLength = width;
        item.RadiusStart = ContextMenuRing.Inner;
        item.Thickness = rim - ContextMenuRing.Inner;
        var built = AddArc(item, SliceCorner);
        built.Middle = middle;
        built.Width = width;
        built.Rim = rim;
        // the whole slice presses, from halfway to the hub to a bit past the rim. what stands outside is drawn later and wins
        if (built.Button != null)
            built.Button.PressArea = new ArcButton.Area(item.AngleStart, width, HubReach, rim + ContextMenuRing.PieceGap * 1.5f);
    }

    private BuiltItem AddArc(ContextMenuItem item, float corner)
    {
        var slot = _canvasSlot.AddSlot(item.Label);
        Fill(slot.AttachComponent<RectTransform>());
        var arc = slot.AttachComponent<ArcSegment>();
        arc.CornerRadius.Value = corner;
        ArcButton? button = null;
        if (Actionable(item))
        {
            button = slot.AttachComponent<ArcButton>();
            button.Clicked += (pressed, context) => Select(item, pressed, context);
        }
        var (rich, content) = LabelText(item);
        var built = new BuiltItem
        {
            Item = item,
            Arc = arc,
            Button = button,
            Marked = MarkedAs(item),
            Choice = item.IsToggle && item.IsChoice,
            On = item.IsToggle && item.IsToggled ? 1f : 0f,
            Rich = rich,
            Content = content,
        };
        Colour(built);
        _builtItems.Add(built);
        return built;
    }

    private void LayFaces()
    {
        var parts = new List<ContextMenuFace.Part>(_builtItems.Count);
        float rim = 0f;
        foreach (var built in _builtItems)
        {
            if (built.Outer)
                continue;
            var item = built.Item;
            var (_, said) = SliceText(item);
            said = ContextMenuEntry.Plain(said);
            int newline = said.IndexOf('\n');
            var face = new ContextMenuFace.Part
            {
                Middle = built.Middle,
                IconSize = (built.Marked & Marks.Icon) != 0 ? ContextMenuFace.IconSize
                    : built.Choice ? ChoiceRadius * 2f + 1.5f : 0f,
                Words = newline < 0 ? said : said[..newline],
                Small = newline < 0 ? "" : said[(newline + 1)..],
                Personal = item.Personal,
            };
            if ((built.Marked & Marks.Switch) != 0)
                (face.ExtraWidth, face.ExtraHeight) = (SwitchWidth + SwitchGap + StateWidth(), StateHeight);
            else if ((built.Marked & Marks.Value) != 0)
                (face.ExtraWidth, face.ExtraHeight) = (ValueBar, ValueBarHeight);
            else if ((built.Marked & Marks.Pad) != 0)
                (face.ExtraWidth, face.ExtraHeight) = (PadMark, PadMark);
            if ((built.Marked & Marks.Opens) != 0 || built.Choice && (built.Marked & Marks.Icon) != 0)
            {
                (face.BadgeAt, face.BadgeElse) = ContextMenuRing.Corners(built.Middle, built.Width, built.Rim - BadgeIn);
                face.BadgeRadius = built.Choice ? ChoiceRadius : BadgeRadius;
            }
            built.Face = face;
            parts.Add(face);
            rim = built.Rim;
        }
        if (parts.Count > 0)
            _guessed |= !ContextMenuFace.Lay(parts, RingFont, parts.Count, rim);
    }

    // the wider of on and off, so the switch stays put when its pressed
    private float StateWidth()
        => MathF.Max(WordsWide(ContextMenuText.Cached(ContextMenuText.On)), WordsWide(ContextMenuText.Cached(ContextMenuText.Off))) * StateText;

    private void PlaceFaces(bool lay = true)
    {
        if (lay)
            LayFaces();
        foreach (var built in _builtItems)
        {
            if (built.Outer)
                continue;
            var face = built.Face;
            if (built.Badge != null)
                CenterRect(built.Badge.RectTransform!, face.BadgeRadius > 0f ? face.BadgeAt : face.IconAt, new float2(BadgeArrow, BadgeArrow));
            if (built.Icon != null)
                CenterRect(built.Icon.RectTransform!, face.IconAt, new float2(ContextMenuFace.IconSize, ContextMenuFace.IconSize));
            if (built.Backing != null)
                CenterRect(built.Backing.RectTransform!, face.IconAt, new float2(ContextMenuFace.IconSize + 5f, ContextMenuFace.IconSize + 5f));
            if (built.Label != null)
            {
                CenterRect(built.Label.RectTransform!, face.WordsAt, face.WordsBox);
                built.Label.Size.Value = built.Label.AutoSizeFloor.Value = face.Size;
                built.Label.Ellipsis.Value = face.Cut;
            }
            if (built.Switch != null)
            {
                float left = face.ExtraAt.x - face.ExtraWidth * 0.5f;
                CenterRect(built.Switch.RectTransform!, new float2(left + SwitchWidth * 0.5f, face.ExtraAt.y), new float2(SwitchWidth, SwitchHeight));
                float words = face.ExtraWidth - SwitchWidth - SwitchGap + 2f;
                CenterRect(built.State!.RectTransform!, new float2(left + SwitchWidth + SwitchGap + words * 0.5f, face.ExtraAt.y), new float2(words, StateText * 1.5f));
            }
            if (built.ValueTrack != null)
                CenterRect(built.ValueTrack.RectTransform!, face.ExtraAt, new float2(ValueBar, ValueBarHeight));
            if (built.PadFrame != null)
                CenterRect(built.PadFrame.RectTransform!, face.ExtraAt, new float2(PadMark, PadMark));
        }
    }

    private void BuildMarks(BuiltItem built)
    {
        var marks = built.Marked;
        if (built.Outer)
            return;
        if ((marks & (Marks.Opens | Marks.Choice)) != 0)
        {
            var slot = _canvasSlot.AddSlot(built.Choice ? "Chosen" : "Opens");
            slot.AttachComponent<RectTransform>();
            built.Badge = Disc(slot, built.Choice ? ChoiceRadius : BadgeRadius);
            built.Badge.OutlineThickness.Value = 1f;
            if (built.Choice)
            {
                built.Dot = Disc(slot, ChoiceDot);
            }
            else
            {
                built.Branch = slot.AttachComponent<Image>();
                built.Branch.Texture.Target = IconProvider("forward");
                built.Branch.HitTarget.Value = false;
            }
        }
        // on and off have to read by word and shape, the colour only helps
        if ((marks & Marks.Switch) != 0)
        {
            built.Switch = Panel(_canvasSlot, "State", SwitchHeight * 0.5f, 1.1f);
            built.Knob = Patch(built.Switch.Slot, SwitchKnob * 0.5f);
        }
        if ((marks & Marks.Value) != 0)
        {
            var bar = _canvasSlot.AddSlot("Value");
            bar.AttachComponent<RectTransform>();
            built.ValueTrack = Patch(bar, ValueBarHeight * 0.5f);
            built.ValueFill = Patch(bar, ValueBarHeight * 0.5f);
        }
        if ((marks & Marks.Pad) != 0)
        {
            built.PadFrame = Panel(_canvasSlot, "Pad", 4f, 1.3f);
            built.PadFrame.Color.Value = color.Transparent;
            built.PadSpot = Patch(built.PadFrame.Slot, 2.5f);
        }
        if ((marks & Marks.Backing) != 0)
            built.Backing = Panel(_canvasSlot, "Behind", 7f, 0f);
    }

    // a second shape on the same slot, DrawRect moves it about in there
    private static Image Patch(Slot slot, float corner)
    {
        var patch = slot.AttachComponent<Image>();
        patch.CornerRadius.Value = corner;
        patch.HitTarget.Value = false;
        return patch;
    }

    // box of size, at from the middle of a whole, as a share of it
    private static Rect Inside(in float2 at, in float2 size, in float2 whole)
        => new(0.5f + (at.x - size.x * 0.5f) / whole.x, 0.5f + (at.y - size.y * 0.5f) / whole.y, size.x / whole.x, size.y / whole.y);

    private static ArcSegment Disc(Slot slot, float radius)
    {
        var disc = slot.AttachComponent<ArcSegment>();
        disc.ArcLength.Value = 360f;
        disc.InnerRadius.Value = 0f;
        disc.OuterRadius.Value = radius;
        disc.OutlineThickness.Value = 0f;
        disc.EdgeSoftness.Value = 0.5f;
        disc.HitTarget.Value = false;
        return disc;
    }

    private void BuildIcon(BuiltItem built)
    {
        if (built.Outer || (built.Marked & Marks.Icon) == 0)
            return;
        built.OwnPicture = SharedPicture(built.Item) != null;
        built.Icon = AddIcon(_canvasSlot, built.Item, built.Face.IconAt, ContextMenuFace.IconSize);
        built.IconName = IconName(built.Item);
    }

    private void BuildWords(BuiltItem built)
    {
        if (built.Outer)
            return;
        var (rich, words) = SliceText(built.Item);
        if (words.Length > 0)
        {
            built.Label = AddMenuText(_canvasSlot, "Label", built.Face.WordsAt, built.Face.WordsBox, built.Face.Size, built.Face.Size);
            built.Label.RichText.Value = rich;
            built.Label.Content.Value = words;
        }
        if ((built.Marked & Marks.Switch) != 0)
        {
            built.State = AddMenuText(_canvasSlot, "Says", float2.Zero, float2.One, StateText, StateText * 0.9f);
            built.State.RichText.Value = false;
            built.State.WordWrap.Value = false;
            built.State.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        }
    }

    private static RoundedPanel Panel(Slot parent, string name, float corner, float outline)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var panel = slot.AttachComponent<RoundedPanel>();
        panel.CornerRadius.Value = corner;
        panel.OutlineThickness.Value = outline;
        return panel;
    }

    // icons from content are often white and vanish on a light slice, absolute pain, so those get a dark backing
    private bool WantsBacking(ContextMenuItem item)
        => PaintOf(item) is { } paint && SharedPicture(item) != null && ContextMenuPaint.Luminance(paint) > 0.4f;

    // on is 0 at the left to 1 at the right
    private static float KnobX(float on) => (on * 2f - 1f) * (SwitchWidth * 0.5f - SwitchKnob * 0.5f - 2.2f);

    private void BuildPieces(List<ContextMenuItem> items, bool top, int slices, float rim)
    {
        if (items.Count == 0)
            return;
        var pieces = new List<BuiltItem>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var (start, length) = ContextMenuRing.Aim(i, items.Count, top, slices);
            pieces.Add(BuildPiece(items[i], start, length, rim));
        }
        PlacePieces(pieces, top);
    }

    private BuiltItem BuildPiece(ContextMenuItem item, float aimStart, float aimLength, float rim)
    {
        item.AngleStart = aimStart;
        item.ArcLength = aimLength;
        item.RadiusStart = rim + ContextMenuRing.PieceGap;
        item.Thickness = ContextMenuRing.PieceHeight;
        var built = AddArc(item, PieceCorner);
        built.Outer = true;
        built.Rim = rim;
        built.Arc.InnerRadius.Value = item.RadiusStart;
        built.Arc.OuterRadius.Value = item.RadiusEnd;
        // both are children of the arc, thats what lets them lean along it
        built.Icon = HasIcon(item) ? AddIcon(built.Arc.Slot, item, float2.Zero, PieceIcon) : null;
        built.IconName = IconName(item);
        var (rich, words) = SliceText(item);
        built.Label = AddMenuText(built.Arc.Slot, "Label", float2.Zero, float2.One, PieceText, PieceText * 0.95f);
        built.Label.WordWrap.Value = false;
        built.Label.RichText.Value = rich;
        built.Label.Content.Value = words;
        return built;
    }

    // left to right in a row round the top or the bottom, as wide as their words. undo and redo get the same width
    private void PlacePieces(List<BuiltItem> pieces, bool top)
    {
        if (pieces.Count == 0)
            return;
        var runs = new float[pieces.Count];
        float widest = 0f, all = ContextMenuRing.PieceSplit * (pieces.Count - 1);
        for (int i = 0; i < pieces.Count; i++)
        {
            var built = pieces[i];
            runs[i] = WordsWide(ContextMenuEntry.Plain(built.Label!.Content.Value)) * PieceText;
            float lead = built.Icon != null ? PieceIcon + PieceIconGap : 0f;
            built.Width = ContextMenuRing.PieceWidth(PiecePad * 2f + lead + runs[i], built.Rim);
            widest = MathF.Max(widest, built.Width);
        }
        foreach (var built in pieces)
        {
            if (pieces.Count == 2)
                built.Width = widest;
            all += built.Width;
        }
        // reading left to right goes clockwise over the top and the other way under the bottom
        float way = top ? 1f : -1f;
        float at = -all * 0.5f;
        for (int i = 0; i < pieces.Count; i++)
        {
            var built = pieces[i];
            built.Middle = (top ? 270f : 90f) + way * (at + built.Width * 0.5f);
            at += built.Width + ContextMenuRing.PieceSplit;
            built.Arc.AngleStart.Value = built.Middle - built.Width * 0.5f;
            built.Arc.ArcLength.Value = built.Width;
            float inner = built.Arc.InnerRadius.Value, outer = built.Arc.OuterRadius.Value;
            if (built.Button != null)
                built.Button.PressArea = new ArcButton.Area(built.Middle - (built.Width + ContextMenuRing.PieceSplit) * 0.5f,
                    built.Width + ContextMenuRing.PieceSplit, inner - ContextMenuRing.PieceGap * 0.5f, outer + ContextMenuRing.PieceGap * 0.5f);
            float middle = (inner + outer) * 0.5f;
            float lead = built.Icon != null ? PieceIcon + PieceIconGap : 0f;
            // the next page has its arrow after the word
            bool after = ReferenceEquals(built.Item, _nextWindow);
            // icon and word share one straight line, which sticks out of a round piece at both ends, so it goes a bit nearer the hub
            float half = (lead + runs[i]) * 0.5f;
            var outwards = ContextMenuRing.Direction(built.Middle);
            var centre = outwards * (middle - half * half / (4f * middle));
            // letters sit a bit below the middle of their line
            var letters = centre + outwards * (PieceText * 0.07f * way);
            var right = ContextMenuRing.Direction(built.Middle + way * 90f);
            float roll = ContextMenuRing.Between(built.Middle, top ? 270f : 90f) * (MathF.PI / 360f);
            var turn = new floatQ(0f, 0f, MathF.Sin(roll), MathF.Cos(roll));
            if (built.Icon != null)
                Lean(built.Icon, centre + right * ((half - PieceIcon * 0.5f) * (after ? 1f : -1f)), new float2(PieceIcon, PieceIcon));
            Lean(built.Label!, letters + right * (lead * (after ? -0.5f : 0.5f)), new float2(runs[i] + 6f, ContextMenuRing.PieceHeight));

            void Lean(Graphic what, float2 spot, float2 size)
            {
                CenterRect(what.RectTransform!, spot, size);
                what.Slot.LocalRotation.Value = turn;
            }
        }
    }

    private void BuildDial(ContextMenuItem item)
    {
        const float rim = ContextMenuRing.Rim;
        BuildCenter(rim, slices: 0);
        var dial = new BuiltDial { Item = item, Shown = item.ReadValue != null ? ContextMenuDial.Clamp01(item.ReadValue()) : 0f };

        // everything that goes round the middle is an arc on one slot, in the order its drawn
        var slot = _canvasSlot.AddSlot("Dial");
        Fill(slot.AttachComponent<RectTransform>());
        dial.Fill = Band(slot, ContextMenuRing.Inner + 3.5f, rim - DialTrack - 2.3f, 7f);
        dial.Track = Band(slot, rim - DialTrack, rim, DialTrack * 0.5f);
        dial.Turned = Band(slot, rim - DialTrack, rim, DialTrack * 0.5f);
        for (int i = 0; i <= DialTicks; i++)
        {
            float outer = rim - DialTickIn, tall = i % (DialTicks / 2) == 0 ? 12f : 7f;
            var tick = dial.Ticks[i] = Band(slot, outer - tall, outer, 0.7f);
            float wide = 1.5f / outer * (180f / MathF.PI);
            tick.ArcLength.Value = wide;
            tick.AngleStart.Value = DialStart + DialSweep * i / DialTicks - wide * 0.5f;
        }
        var band = dial.Band = slot.AttachComponent<ArcButton>();
        band.PressArea = new ArcButton.Area(0f, 360f, HubReach, DialPress);
        band.KeepPressUntilRelease.Value = true;
        band.Pressed += context =>
        {
            dial.Dragging = true;
            dial.Caught = false;
            dial.Pointer.Centre();
            TurnDial(dial, context);
        };
        band.Dragged += context => TurnDial(dial, context);
        band.Released += _ => dial.Dragging = false;
        band.Scrolled = turned =>
        {
            if (!ReferenceEquals(dial, _dial) || !item.IsEnabled || !item.IsValue)
                return false;
            dial.Stick.Yield();
            SetDial(dial, item.ReadValue!() + turned * DialWheelStep);
            return true;
        };

        // under the slot with the arcs so it can lean
        var hand = slot.AddSlot("Hand");
        hand.AttachComponent<RectTransform>();
        dial.Hand = hand.AttachComponent<RoundedPanel>();
        dial.Hand.CornerRadius.Value = 1.1f;
        dial.Hand.OutlineThickness.Value = 0f;
        var knob = _canvasSlot.AddSlot("Knob");
        knob.AttachComponent<RectTransform>();
        dial.Knob = Disc(knob, DialKnob);
        dial.Knob.OutlineThickness.Value = 2.6f;
        dial.Core = Disc(knob, DialCore);
        if (item.DefaultValue is float fallback)
        {
            var mark = _canvasSlot.AddSlot("Default");
            CenterRect(mark.AttachComponent<RectTransform>(), ContextMenuRing.Direction(DialStart + DialSweep * ContextMenuDial.Clamp01(fallback)) * (rim + 7f), new float2(6f, 6f));
            dial.Default = Disc(mark, 2.7f);
        }
        BuildBack(rim);

        var middle = _center!.Disc.Slot;
        dial.Title = AddMenuText(middle, "Page", float2.Zero, new float2(88f, 15f), 11.8f, 9f);
        dial.Value = AddMenuText(middle, "Value", float2.Zero, new float2(110f, 28f), 22f, 12f);
        dial.Small = AddMenuText(middle, "Percent", new float2(0f, -23f), new float2(80f, 15f), 11.8f, 10f);
        var (low, high) = item.Ends ?? (item.ZeroAt > 0f ? "-100" : "0", "100");
        dial.Low = End("Low", low, DialStart - 13f);
        dial.High = End("High", high, DialStart + DialSweep + 13f);
        foreach (var text in new[] { dial.Title, dial.Value, dial.Small, dial.Low, dial.High })
        {
            text.RichText.Value = false;
            text.WordWrap.Value = false;
        }
        _dial = dial;

        Text End(string name, string words, float angle)
        {
            var text = AddMenuText(_canvasSlot, name, ContextMenuRing.Direction(angle) * (rim - 20.5f), new float2(44f, 16f), ContextMenuFace.Least, 9f);
            text.Content.Value = words;
            return text;
        }
    }

    private static ArcSegment Band(Slot slot, float inner, float outer, float corner)
    {
        var arc = slot.AttachComponent<ArcSegment>();
        arc.InnerRadius.Value = inner;
        arc.OuterRadius.Value = outer;
        arc.CornerRadius.Value = corner;
        arc.OutlineThickness.Value = 0f;
        arc.HitTarget.Value = false;
        return arc;
    }

    // a dial and a pad carry the same back piece as a ring, straight down
    private void BuildBack(float rim)
    {
        _back.Label = ContextMenuText.Cached(ContextMenuText.Back);
        PlacePieces(new List<BuiltItem> { BuildPiece(_back, DialGap - DialGapAim, DialGapAim * 2f, rim) }, top: false);
    }

    private void LayoutDial(float delta, float shown)
    {
        var dial = _dial;
        if (dial == null || dial.Band.IsDestroyed || dial.Item.ReadValue == null)
            return;
        const float rim = ContextMenuRing.Rim;
        var item = dial.Item;
        float value = ContextMenuDial.Clamp01(item.ReadValue());
        float behind = value - dial.Shown;
        dial.Shown = MathF.Abs(behind) < 0.0005f ? value : dial.Shown + behind * (1f - MathF.Exp(-delta * 30f));
        bool held = !_closing && (dial.Dragging || dial.Turning);
        bool near = !_closing && dial.Band.Hovered.Value;
        dial.Grip = MoveTowards(dial.Grip, held ? 1f : near ? 0.3f : 0f, delta * AnimationRate * 1.5f);
        float grip = Smoother(dial.Grip);
        var hue = HueOf(item);
        var paint = PaintOf(item);
        var tone = paint ?? hue.Tone;

        float zero = ContextMenuDial.Clamp01(item.ZeroAt ?? 0f);
        float at = DialStart + DialSweep * dial.Shown;
        float from = DialStart + DialSweep * MathF.Min(zero, dial.Shown), turned = DialSweep * MathF.Abs(dial.Shown - zero);
        // the round ends stand outside what they measure
        const float cap = DialTrack * 0.5f / (rim - DialTrack * 0.5f) * (180f / MathF.PI);
        dial.Track.AngleStart.Value = DialStart - cap;
        dial.Track.ArcLength.Value = DialSweep + cap * 2f;
        dial.Track.Tint.Value = Faded(Track, shown);
        dial.Turned.AngleStart.Value = from - cap;
        dial.Turned.ArcLength.Value = turned + cap * 2f;
        dial.Turned.Tint.Value = Faded(tone, shown);
        dial.Fill.AngleStart.Value = from;
        dial.Fill.ArcLength.Value = turned;
        // too thin a sliver is only a smudge beside the hand
        float filled = System.Math.Clamp((turned - 3f) / 5f, 0f, 1f);
        dial.Fill.Tint.Value = Faded(color.Lerp(DashTheme.Panel, paint ?? hue.Hover, 0.46f + 0.3f * grip), shown * filled);
        for (int i = 0; i <= DialTicks; i++)
        {
            float t = i / (float)DialTicks;
            bool passed = t >= MathF.Min(zero, dial.Shown) - 0.001f && t <= MathF.Max(zero, dial.Shown) + 0.001f;
            dial.Ticks[i].Tint.Value = Faded(passed ? TickPassed : Tick, shown);
        }

        const float handFrom = ContextMenuRing.Inner + 7.5f, handTo = rim - DialTrack;
        CenterRect(dial.Hand.RectTransform!, ContextMenuRing.Direction(at) * ((handFrom + handTo) * 0.5f), new float2(handTo - handFrom, 2.3f));
        float roll = at * (MathF.PI / -360f);
        dial.Hand.Slot.LocalRotation.Value = new floatQ(0f, 0f, MathF.Sin(roll), MathF.Cos(roll));
        dial.Hand.Color.Value = Faded(color.White.WithAlpha(0.85f), shown);
        CenterRect(dial.Knob.RectTransform!, ContextMenuRing.Direction(at) * (rim - DialTrack * 0.5f), new float2(DialKnob * 3f, DialKnob * 3f));
        dial.Knob.OuterRadius.Value = DialKnob + 1.6f * grip;
        dial.Knob.Tint.Value = Faded(DashTheme.Text, shown);
        dial.Knob.OutlineColor.Value = Faded(tone, shown);
        dial.Core.OuterRadius.Value = DialCore + 0.6f * grip;
        dial.Core.Tint.Value = Faded(tone, shown);
        if (dial.Default != null)
            dial.Default.Tint.Value = Faded(DashTheme.TextDim, shown);

        // the real value is the big one, a value without a unit only has its percent
        string percent = PercentOf(item);
        bool unit = !string.IsNullOrEmpty(item.Reading);
        dial.Title.Content.Value = item.Word is { Length: > 0 } word ? word : ContextMenuEntry.Plain(item.Label);
        dial.Value.Content.Value = unit ? item.Reading! : percent;
        dial.Small.Content.Value = unit ? percent : "";
        CenterRect(dial.Title.RectTransform!, new float2(0f, unit ? 23f : 16f), new float2(88f, 15f));
        CenterRect(dial.Value.RectTransform!, new float2(0f, unit ? 0f : -7f), new float2(110f, 28f));
        dial.Title.Color.Value = dial.Small.Color.Value = dial.Low.Color.Value = dial.High.Color.Value = Faded(HubDim, shown);
        dial.Value.Color.Value = Faded(DashTheme.Text, shown);
    }

    private void BuildPad(ContextMenuItem item)
    {
        var spec = item.Pad!;
        var pad = new BuiltPad { Item = item, Spec = spec };
        pad.Shown = spec.Clamp(spec.Read!());

        var plate = _canvasSlot.AddSlot("Plate");
        Fill(plate.AttachComponent<RectTransform>());
        pad.Shadow = Disc(plate, ContextMenuRing.Rim);
        pad.Shadow.EdgeSoftness.Value = ShadowSoftness;
        pad.Plate = Disc(plate, ContextMenuRing.Rim);
        pad.Plate.OutlineThickness.Value = ContextMenuRing.RimWidth;
        pad.Plate.EdgeSoftness.Value = 0.75f;
        var square = _canvasSlot.AddSlot("Pad");
        CenterRect(square.AttachComponent<RectTransform>(), float2.Zero, new float2(PadHalf * 2f, PadHalf * 2f));
        pad.Ground = square.AttachComponent<RoundedPanel>();
        pad.Ground.CornerRadius.Value = PadCorner;
        pad.Ground.OutlineThickness.Value = 1f;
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
        CenterRect(pad.DotRect, pad.Shown * PadTravel, new float2(40f, 40f));
        pad.Dot = dot.AttachComponent<ArcSegment>();
        pad.Dot.AngleStart.Value = 0f;
        pad.Dot.ArcLength.Value = 360f;
        pad.Dot.InnerRadius.Value = 0f;
        pad.Dot.OuterRadius.Value = PadDot;
        pad.Dot.OutlineThickness.Value = 2f;
        pad.Dot.EdgeSoftness.Value = 0.6f;
        pad.Core = DecorativeArc(dot, "Core", 0f, PadCore);

        // up/down above and below the square, right/left beside it, reading outward
        for (int way = 0; way < 4; way++)
        {
            var words = way < spec.Labels.Length ? spec.Labels[way]?.Trim() : null;
            if (string.IsNullOrEmpty(words))
                continue;
            var (at, size, align) = way switch
            {
                0 => (new float2(0f, PadHalf + 11f), new float2(inner, 16f), TextHorizontalAlignment.Center),
                1 => (new float2(PadHalf + 37f, 0f), new float2(58f, 30f), TextHorizontalAlignment.Left),
                2 => (new float2(0f, -(PadHalf + 11f)), new float2(inner, 16f), TextHorizontalAlignment.Center),
                _ => (new float2(-(PadHalf + 37f), 0f), new float2(58f, 30f), TextHorizontalAlignment.Right),
            };
            var text = AddMenuText(_canvasSlot, spec.WayName(way), at, size, ContextMenuFace.Least, 10f);
            text.RichText.Value = false;
            text.HorizontalAlignment.Value = align;
            text.Content.Value = words;
            pad.Ways[way] = text;
        }

        pad.Title = AddMenuText(_canvasSlot, "Page", new float2(0f, PadHalf + 39f), new float2(140f, 16f), 12.2f, 9f);
        pad.Title.RichText.Value = false;
        pad.Title.Content.Value = ContextMenuEntry.Plain(item.Label).ToUpperInvariant();
        pad.Value = AddMenuText(_canvasSlot, "Value", new float2(0f, -(PadHalf + 37f)), new float2(156f, 18f), 13f, 10f);
        pad.Value.RichText.Value = false;

        BuildBack(ContextMenuRing.Rim);
        var back = _builtItems[^1];
        // fills while the stick counts down to going back
        pad.BackProgress = DecorativeArc(_canvasSlot, "Hold", back.Arc.InnerRadius.Value + 2f, back.Arc.InnerRadius.Value + 4.5f, 0f);
        pad.BackProgress.HitTarget.Value = false;
        pad.BackProgress.CornerRadius.Value = 1.2f;

        _pad = pad;
    }

    private const float PadCore = 4.5f;

    private static RoundedPanel PadLine(Slot parent, string name, float2 at, float2 size, out RectTransform rect)
    {
        var slot = parent.AddSlot(name);
        rect = slot.AttachComponent<RectTransform>();
        CenterRect(rect, at, size);
        var line = slot.AttachComponent<RoundedPanel>();
        line.CornerRadius.Value = 0.5f;
        line.OutlineThickness.Value = 0f;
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
        var back = _builtItems.Find(built => ReferenceEquals(built.Item, _back));
        bool movesX = spec.Max.x > spec.Min.x;
        bool movesY = spec.Max.y > spec.Min.y;

        var hue = PaintOf(pad.Item) ?? HueOf(pad.Item).Tone;
        pad.Shadow.Tint.Value = Faded(Shadow, shown);
        pad.Plate.Tint.Value = Faded(ContextMenuPaint.Plate, shown);
        pad.Plate.OutlineColor.Value = Faded(hue.WithAlpha(0.88f), shown);
        pad.Ground.Color.Value = Faded(PadGround, shown);
        pad.Ground.OutlineColor.Value = Faded(color.Lerp(Hairline, hue.WithAlpha(0.6f), grip), shown);
        pad.Across.Color.Value = Faded(movesX ? Hairline : Faint, shown);
        pad.Upright.Color.Value = Faded(movesY ? Hairline : Faint, shown);

        float inner = PadHalf * 2f - 18f;
        var at = drawn * PadTravel;
        CenterRect(pad.GuideXRect, new float2(at.x, 0f), new float2(1f, inner));
        CenterRect(pad.GuideYRect, new float2(0f, at.y), new float2(inner, 1f));
        var guide = Faded(hue, shown * (0.22f + 0.33f * grip));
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
            bar.Color.Value = Faded(reach > 0.001f ? hue : Faded(DashTheme.TextMuted, 0.35f), shown);
        }

        CenterRect(pad.DotRect, at, new float2(40f, 40f));
        pad.Dot.OuterRadius.Value = PadDot + grip * 2.5f;
        pad.Dot.Tint.Value = Faded(DashTheme.Text, shown);
        pad.Dot.OutlineColor.Value = Faded(hue, shown);
        pad.Core.OuterRadius.Value = PadCore + grip * 2f;
        pad.Core.Tint.Value = Faded(HueOf(pad.Item).Hover, shown);

        for (int way = 0; way < 4; way++)
        {
            if (pad.Ways[way] is { } words)
                words.Color.Value = Faded(ContextMenuPad.Way(value, way) >= 0.5f ? DashTheme.Text : HubDim, shown);
        }
        pad.Title.Color.Value = Faded(HubDim, shown);
        float holding = MathF.Min(1f, pad.BackHold / PadBackHold);
        bool backLit = back is { Hovered: true } || holding > 0f;
        pad.Value.Content.Value = backLit ? ContextMenuText.Cached(ContextMenuText.Back) : spec.Describe(value, brief: false);
        pad.Value.Color.Value = Faded(backLit ? ContextMenuPaint.Of(RingColour.Back).Tone : DashTheme.Text, shown);
        float run = (back?.Width ?? 0f) * 0.8f * holding;
        pad.BackProgress.AngleStart.Value = DialGap - run * 0.5f;
        pad.BackProgress.ArcLength.Value = run;
        pad.BackProgress.Tint.Value = Faded(color.White, shown * (holding > 0f ? 0.9f : 0f));
    }

    // a well in the plate, so the square reads as the place for the dot
    private static readonly color PadGround = DashTheme.Field;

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
        return icon;
    }

    private static string? IconName(ContextMenuItem item)
    {
        if (!string.IsNullOrEmpty(item.IconPath))
            return item.IconPath;
        return item.Personal ? null : IconFor(item.Label);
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

    private static void PutHubText(Text text, in ContextMenuHub.Spot spot)
    {
        CenterRect(text.Slot.GetComponent<RectTransform>()!, new float2(0f, spot.Y), new float2(spot.Width, spot.Height));
        text.Size.Value = spot.Size;
        text.AutoSizeFloor.Value = spot.Smallest;
        text.Ellipsis.Value = spot.Cut;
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

    private static string PercentOf(ContextMenuItem item) => ContextMenuDial.Percent(item.ReadValue!(), item.ZeroAt ?? 0f);

    // what the slice says. a value has its number on a second line
    private static (bool Rich, string Content) SliceText(ContextMenuItem item)
    {
        var (rich, said) = item.Word is { Length: > 0 } word ? (false, word) : LabelText(item);
        string? number = !item.IsValue ? null : item.Reading ?? PercentOf(item);
        if (string.IsNullOrEmpty(number) || said.Contains('\n') || !rich && said.Contains('<'))
            return (rich, said);
        return (true, LabelMarkup(said + "\n" + number));
    }

    private static string LabelMarkup(string label)
    {
        int newline = label.IndexOf('\n');
        if (newline < 0)
            return label;
        return label[..newline] + "\n<size=96%>" + label[(newline + 1)..] + "</size>";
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
        Keep(provider);
        return provider;
    }

    // what a ring draws with stays in memory while the menu slot is there. let go of it on close and the next ring comes up
    // bare until its all been read again, looks like shit - xlinka
    private static void Keep(Lumora.Core.Assets.IAssetProvider provider) => provider.ReferenceSet(new Kept { Target = provider });

    private sealed class Kept : Lumora.Core.Assets.IAssetRef
    {
        public Lumora.Core.Assets.IAssetProvider Target { get; set; } = null!;

        public void AssetUpdated()
        {
        }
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
        if (_dial != null)
        {
            _dial.Dragging = false;
            if (!_dial.Band.IsDestroyed)
                _dial.Band.Enabled.Value = false;
        }
        if (_pad != null)
        {
            _pad.Dragging = false;
            if (!_pad.Surface.IsDestroyed)
                _pad.Surface.Enabled.Value = false;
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
        var page = new ContextMenuPage("Menu") { IsRoot = true };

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
