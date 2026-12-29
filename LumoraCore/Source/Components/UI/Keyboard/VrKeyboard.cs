// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.UI;

// no focus-changed event so it polls each common update, hidden too, and CanRunUpdates drops the active-slot gate
// update order runs the poll ahead of UserspacePointer at -1000 so a laser wakes the frame the panel appears -xlinka
[ComponentCategory("UI")]
[DefaultUpdateOrder(-1100)]
[UserspaceOnly]
public sealed class VrKeyboard : Component, Helio.UI.IKeepsTextFocus
{
    // metres per canvas unit at the user's own scale
    private const float PanelScale = VrKeyboardLayout.PanelScale;

    // keep a useful placement between fields but redock on the next show if the user walked away, turned from it or got
    // so close it would sit in their face. metres at the focused user's scale, from the eyes along the whole view, tilt
    // included
    private const float ReachDistance = 1f;
    private const float ReachAngleDegrees = 70f;
    private const float NearestDistance = 0.4f;
    // face is aimed from this far out along the view so the panel tips back toward the eyes a little
    private const float FaceAimFrom = 0.2f;
    // share of the way back toward the eyes when it lands on a panel standing nearer than where it would go
    private const float InFrontOfPanel = 0.05f;
    // late updates after a show that keep re-docking, the dash places itself in its own late update after ours so on
    // its open frame the surface is still at its bloody old spot
    private const int DockSettleFrames = 2;

    // keys are poked through the userspace hand's CanvasTouchSource like any panel, the keyboard is tuned on its
    // default press/release/hover/punch-through depths

    // over the dash, the userspace panels and every other overlay by priority via Canvas.TopOverlay, under the lifted
    // hands and laser cursor bands so the keyboard covers what it types into and the pointer still shows on top of
    // the keys -xlinka
    private const int KeyboardSortingOrder = UserspaceRenderBands.KeyboardSortingOrder;

    // held caps brighter than the one-shot accent so the shift states can't be confused
    private static readonly color ShiftHeldFill = color.Lerp(DashTheme.Accent, DashTheme.Text, 0.25f);
    // key with nothing to do like Paste with no clipboard
    private static readonly color KeyDisabledFill = DashTheme.Field;

    public readonly Sync<bool> ShiftActive;
    // sticky, shift survives the next character
    public readonly Sync<bool> ShiftHeld;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Distance;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DropBelowGaze;
    // seconds = hold before repeat starts, then the gap between repeats. defaults match the usual OS repeat
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> RepeatDelay;
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> RepeatInterval;
    // seconds after a shift tap where a second tap counts as a DOUBLE tap and locks caps
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> ShiftHoldWindow;
    // seconds the panel stays up after its field loses focus. a blur+refocus inside this like Enter to the next field
    // or a
    // tap bouncing focus keeps it up, no hide/reshow
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> HideGrace;
    // letters only, unlike a double tapped shift which holds every key shifted
    public readonly Sync<bool> CapsLock;

    private readonly SyncRef<Text> _preview;
    private readonly SyncRef<VrKey> _shiftKey;
    private readonly SyncRef<VrKey> _pasteKey;

    // per-peer handles refilled by TakeUpLayout from this slots layout, not synced, userspace is local only
    private readonly List<VrKey> _keys = new();
    private Canvas? _canvas;
    private Grabbable? _grab;
    private bool _built;
    private bool _builtInLayout;
    private VrKey? _enterKey;
    private bool? _enterSends;
    // both shift keys light up, not just the first one found
    private readonly List<KeyLook> _shiftLooks = new();
    private KeyLook _capsLook;
    private KeyLook _pasteLook;
    // set once a field has held focus since the panel came up, or a keyboard opened by hand with nothing focused
    // hides on its first update
    private bool _typingSession;
    // World time focus was lost, NaN while held. the hide waits HideGrace from here
    private double _focusLostAt = double.NaN;
    private bool _placed;
    private bool _userPlaced;
    private int _dockFrames;
    // last placed by a field with a spot of its own, the next field without one goes back to the keyboard's spot
    private bool _fieldPlaced;
    private TextInput? _lastField;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextInput, IKeyboardPlacement> Placements = new();
    // World time of the last shift tap, for the double-tap window
    private double _lastShiftTap = double.NegativeInfinity;

    public static VrKeyboard? LocalInstance { get; private set; }

    // UserspacePointer reads this to keep a laser alive for the keyboard, same as the dash
    public static bool LocalShown => LocalInstance is { IsDestroyed: false } keyboard && keyboard.IsShown;

    // up for a field of the simple menus own panel. holds through the short gap between two fields
    private bool _typesOnMenu;
    internal bool TypesOnMenu => _typesOnMenu && IsShown;

    public bool IsShown => Slot != null && !Slot.IsDestroyed && Slot.ActiveSelf.Value;

    // keys do nothing while grabbed, a grab is a move not a press
    public bool IsGrabbed => _grab is { IsDestroyed: false, IsGrabbed: true };

    public static bool WantsKeys => TextInput.Focused is { IsDestroyed: false } || DashFieldFocused();

    // a field with a spot of its own for the panel, null hands it back to the keyboard's rule
    public static void PlaceFor(TextInput field, IKeyboardPlacement? placement)
    {
        if (field == null)
            return;
        if (placement == null)
            Placements.Remove(field);
        else
            Placements.AddOrUpdate(field, placement);
    }

    // the focus poll has to run while the panel is off
    protected override bool CanRunUpdates => !IsDestroyed && Slot != null && !Slot.IsDestroyed;

    public VrKeyboard()
    {
        ShiftActive = new Sync<bool>(this, false);
        ShiftHeld = new Sync<bool>(this, false);
        Distance = new Sync<float >(this, 0.7f);
        DropBelowGaze = new Sync<float>(this, 0.2f);
        RepeatDelay = new Sync<float>(this, 0.45f);
        RepeatInterval = new Sync<float>(this, 0.05f);
        ShiftHoldWindow = new Sync<float>(this, 0.5f);
        HideGrace = new Sync<float>(this, 0.3f);
        _preview = new SyncRef<Text>(this);
        _shiftKey = new SyncRef<VrKey>(this);
        _pasteKey = new SyncRef<VrKey>(this);
        CapsLock = new Sync<bool>(this, false);
    }

    public override void OnStart()
    {
        base.OnStart();
        LocalInstance = this;
        try
        {
            TakeUpLayout();
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"VrKeyboard: could not take up the layout on '{Slot?.Name.Value}': {ex.Message}");
            FavouriteKeyboard.Broken(this, ex.Message);
            return;
        }
        RefreshShiftVisuals();
        RefreshPasteKey();
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(LocalInstance, this))
            LocalInstance = null;
        if (_grab != null)
        {
            _grab.OnLocalGrabbed -= OnGrabbed;
            _grab.OnLocalReleased -= OnReleased;
        }
        _keys.Clear();
        base.OnDestroy();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        var focused = TextInput.Focused;

        if (WantsKeys)
        {
            _typesOnMenu = TypesOnStand(focused);
            _typingSession = true;
            _focusLostAt = double.NaN;
            if (!IsShown && Engine.Current?.InputInterface?.IsVRActive == true)
                Show();
        }
        else if (_typingSession && IsShown)
        {
            // not straight away, a blur+refocus inside the grace like Enter to the next field or a bounced tap keeps
            // the
            // panel up instead of blinking it
            double now = World?.Time?.TotalTime ?? 0.0;
            if (double.IsNaN(_focusLostAt))
                _focusLostAt = now;
            else if (now - _focusLostAt >= HideGrace.Value)
                Hide();
        }
        else if (_typingSession)
        {
            _typingSession = false;
            _focusLostAt = double.NaN;
        }

        // another field while the panel is up, its own spot if it has one, back to the keyboard's spot after a field
        // that had one, otherwise it stays put as before
        if (IsShown && focused is { IsDestroyed: false } && !ReferenceEquals(focused, _lastField))
        {
            _lastField = focused;
            if (!IsGrabbed)
            {
                if (PlaceForField(focused))
                    _dockFrames = DockSettleFrames;
                else if (_fieldPlaced)
                {
                    Dock();
                    _dockFrames = DockSettleFrames;
                }
            }
        }

        if (IsShown)
            UpdatePreview(focused);
    }

    private static bool DashFieldFocused()
    {
        // a popped-out app with a focused field counts, dash open or not
        if (DashWindowPanel.TakesKeys)
            return true;
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsDashboardOpen)
            return false;
        var dash = UserspaceDashboard.LocalInstance;
        if (dash == null || dash.IsDestroyed || !dash.IsOpen.Value)
            return false;
        return dash.Dashboard?.CurrentScreen is IDashboardKeyInput keys && keys.HasFieldFocus;
    }

    // SHOW / HIDE

    public void Show()
    {
        if (Slot == null || Slot.IsDestroyed)
            return;

        // showing for an already-focused field starts a typing session, so the poll hides the panel when focus goes
        if (WantsKeys)
        {
            _typingSession = true;
            _focusLostAt = double.NaN;
        }

        Slot.ActiveSelf.Value = true;
        // keep a reachable placement, a keyboard left behind reopens near the user even if it was placed by hand. a
        // field with a spot of its own puts it there instead
        var field = TextInput.Focused;
        _lastField = field;
        if (!IsGrabbed)
        {
            if (PlaceForField(field))
                _dockFrames = DockSettleFrames;
            else if (_fieldPlaced || !_placed || !IsWithinReach() || TypesOnStand(field) && (!_userPlaced || HiddenByMenu()))
            {
                Dock();
                _dockFrames = DockSettleFrames;
            }
        }
        // the clipboard service is wired at startup, but a platform that hands one over late can arrive after the
        // panel was built
        RefreshPasteKey();
        // reports why the favourite keyboard isn't the one up or came up missing parts
        FavouriteKeyboard.Shown();
    }

    // has to end the typing session, a focused field gates the hardware keyboard via InputInterface.TextFocusHeld -xlinka
    public void Hide()
    {
        PokeCanvas()?.ReleaseAllPointers();
        if (Slot != null && !Slot.IsDestroyed)
            Slot.ActiveSelf.Value = false;
        _typingSession = false;
        _focusLostAt = double.NaN;
        _dockFrames = 0;
        BlurFocused();
        UserspaceDashboard.LocalInstance?.ReleaseFieldFocus();
    }

    // GRAB -xlinka

    private void OnGrabbed(IGrabbable item)
    {
        _userPlaced = true;
        _dockFrames = 0;
        _fieldPlaced = false;
        if (TextInput.Focused is { IsDestroyed: false } field && Placements.TryGetValue(field, out var placement))
            placement.KeyboardMoved(field);
        // grab releases any held key so repeat stops, nothing more gets typed and hands stay disarmed for poking
        // until
        // each tip leaves the panel
        Touch.CanvasTouchSource.DisarmAll(World);
        PokeCanvas()?.ReleaseAllPointers();
    }

    private void OnReleased(IGrabbable item)
    {
        Touch.CanvasTouchSource.DisarmAll(World);
        PokeCanvas()?.ReleaseAllPointers();
    }

    private static void BlurFocused()
    {
        var focused = TextInput.Focused;
        if (focused is { IsDestroyed: false })
        {
            using (HoldWorldOf(focused))
                focused.Unfocus();
        }
    }

    // session sync takes the world on its own thread, an unheld keystroke throws and leaves the bloody key repeating
    // the hold waits out a sync pass. a field in this space, the dashs, re-enters as a no-op -xlinka
    private static WorldHold HoldWorldOf(TextInput field) => new(field.World?.HookManager);

    private readonly struct WorldHold : IDisposable
    {
        private readonly HookManager? _hooks;

        public WorldHold(HookManager? hooks)
        {
            _hooks = hooks;
            hooks?.DataModelLock(System.Threading.Thread.CurrentThread);
        }

        public void Dispose() => _hooks?.DataModelUnlock();
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (_dockFrames <= 0 || !IsShown || IsGrabbed)
            return;
        _dockFrames--;
        if (!(_fieldPlaced && PlaceForField(TextInput.Focused)))
            Dock();
    }

    // true when the focused field put the panel somewhere of its own
    private bool PlaceForField(TextInput? field)
    {
        if (field == null || field.IsDestroyed || Slot == null || Slot.IsDestroyed || !Placements.TryGetValue(field, out var placement))
            return false;
        var head = HeadSlot();
        if (head == null)
            return false;
        bool reachable = _placed && IsWithinReach();
        ApplyDefaultScale(head);
        if (!placement.TryPlaceKeyboard(field, head, PanelSize(), reachable, out var centre, out var rotation))
            return false;
        Slot.GlobalPosition = centre;
        Slot.GlobalRotation = rotation;
        _placed = true;
        _fieldPlaced = true;
        return true;
    }

    // dock in front of nearer panels so the keyboard cannot land behind the laser target - xlinka
    private void Dock()
    {
        if (Slot == null || Slot.IsDestroyed)
            return;
        _placed = true;
        _fieldPlaced = false;

        var head = HeadSlot();
        if (head != null && TypesOnStand(TextInput.Focused))
        {
            ApplyDefaultScale(head);
            if (UserspaceDashboard.LocalInstance!.Stand!.TryKeyboardSpot(PanelSize().y, out var centre, out var turn))
            {
                Slot.GlobalPosition = centre;
                Slot.GlobalRotation = turn;
                return;
            }
        }
        if (head == null)
        {
            Slot.LocalPosition.Value = new float3(0f, 1.4f, -Distance.Value);
            Slot.LocalRotation.Value = floatQ.Identity;
            Slot.LocalScale.Value = float3.One * PanelScale;
            return;
        }

        float scale = ViewScale(head);
        var up = ViewUp(head);
        var view = head.GlobalRotation;
        var gaze = (view * float3.Backward).Normalized; // view forward is -Z
        var target = head.GlobalPosition + gaze * (System.Math.Clamp(Distance.Value, 0.35f, ReachDistance) * scale)
            + view * float3.Down * (System.Math.Clamp(DropBelowGaze.Value, 0f, 0.45f) * scale);
        var from = head.GlobalPosition + gaze * (FaceAimFrom * scale);
        var aim = target - from;
        float length = aim.Length;
        var direction = length > 1e-5f ? aim / length : gaze;

        var position = target;
        var facing = -direction;
        if (Engine.Current?.InputInterface?.IsVRActive == true && NearerPanel(from, direction, length * 1.1f, out var hit, out var normal))
        {
            position = hit - direction * (length * InFrontOfPanel);
            facing = normal;
        }

        Slot.GlobalPosition = position;
        // readable +Z face turned back along the aim. never floatQ.LookRotation here, it hands back the fucking
        // inverse rotation
        // yes really, and the panel goes edge-on at oblique angles -xlinka
        Slot.GlobalRotation = LaserCarry.FacingRotation(facing, up);
        ApplyDefaultScale(head);
    }

    private float2 PanelSize()
    {
        var scale = Slot.GlobalScale;
        return new float2(VrKeyboardLayout.PanelWidth * MathF.Abs(scale.x), VrKeyboardLayout.PanelHeight * MathF.Abs(scale.y));
    }

    // the field is on the simple menus own panel, or its one the dash feeds its keys to and that panel shows it
    private static bool TypesOnStand(TextInput? field)
        => UserspaceDashboard.LocalInstance?.Stand is { IsUp: true } && !DashWindowPanel.TakesKeys
            && (field is { IsDestroyed: false } ? QuickStand.Of(field.Slot) != null : DashFieldFocused());

    private bool HiddenByMenu()
        => UserspaceDashboard.LocalInstance?.Stand?.Hides(Slot.GlobalPosition, Slot.GlobalRotation, PanelSize()) == true;

    // first of the typed-into app and the open dash the aim line crosses from its readable side within reach, normal
    // toward the viewer
    private static bool NearerPanel(float3 from, float3 direction, float reach, out float3 hit, out float3 normal)
    {
        hit = default;
        normal = default;
        float best = reach;
        bool found = false;

        var panel = DashWindowPanel.TakesKeys ? DashWindowPanel.KeyFocus?.Surface : null;
        if (panel?.Slot is { IsDestroyed: false } panelSlot)
        {
            var half = new float2(panel.Size.x, panel.Size.y) * (PanelSurface.UnitMeters * 0.5f);
            found |= CrossesPlane(panelSlot, half, from, direction, ref best, ref hit, ref normal);
        }

        var dash = UserspaceDashboard.LocalInstance;
        // the dash is taken as an endless plane, the simple menus panel only counts where it is
        float2? bounds = dash?.Stand is { Surface: { } panelOfMenu } ? panelOfMenu.Size * (PanelSurface.UnitMeters * 0.5f) : null;
        if (dash is { IsDestroyed: false } && dash.IsOpen.Value && dash.SurfaceSlot is { } surface)
            found |= CrossesPlane(surface, bounds, from, direction, ref best, ref hit, ref normal);
        return found;
    }

    private static bool CrossesPlane(Slot plane, float2? halfSize, float3 from, float3 direction, ref float best, ref float3 hit,
        ref float3 normal)
    {
        var facing = (plane.GlobalRotation * float3.Forward).Normalized;
        float along = float3.Dot(direction, facing);
        if (along >= -1e-4f)
            return false;
        float t = float3.Dot(plane.GlobalPosition - from, facing) / along;
        if (t <= 0f || t >= best)
            return false;
        var point = from + direction * t;
        if (halfSize is { } half)
        {
            var local = plane.GlobalPointToLocal(point);
            if (MathF.Abs(local.x) > half.x || MathF.Abs(local.y) > half.y)
                return false;
        }
        best = t;
        hit = point;
        normal = facing;
        return true;
    }

    private void ApplyDefaultScale(Slot head)
    {
        if (!_userPlaced)
            Slot.GlobalScale = float3.One * (PanelScale * ViewScale(head));
    }

    private bool IsWithinReach()
    {
        var head = HeadSlot();
        // no head to measure against, leave the panel where it is
        if (head == null || Slot == null || Slot.IsDestroyed)
            return true;

        return IsWithinReach(Slot.GlobalPosition, head);
    }

    private static bool IsWithinReach(float3 position, Slot head)
    {
        var offset = (position - head.GlobalPosition) / ViewScale(head);
        float distance = offset.Length;
        if (distance > ReachDistance || distance < NearestDistance)
            return false;
        var gaze = (head.GlobalRotation * float3.Backward).Normalized;
        return float3.Dot(offset / distance, gaze) >= MathF.Cos(ReachAngleDegrees * (MathF.PI / 180f));
    }

    private Slot? HeadSlot()
    {
        // focused world's head wins, the userspace proxy can lag a teleport or avatar scale change. proxy is the
        // fallback while worlds switch
        var head = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root?.HeadSlot;
        if (head == null || head.IsDestroyed)
            head = World?.LocalUser?.Root?.HeadSlot;
        return head != null && !head.IsDestroyed ? head : null;
    }

    private static float3 ViewUp(Slot head) => head.ActiveUserRoot?.Slot.Up ?? float3.Up;

    private static float ViewScale(Slot head)
    {
        var scale = head.ActiveUserRoot?.Slot.GlobalScale ?? float3.One;
        return MathF.Max(0.001f, (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f);
    }

    // POKE -xlinka

    private Canvas? PokeCanvas()
    {
        if (_canvas != null && !_canvas.IsDestroyed)
            return _canvas;
        _canvas = Slot != null && !Slot.IsDestroyed ? Slot.GetComponent<Canvas>() : null;
        return _canvas;
    }

    // KEY DISPATCH

    public void HandleKey(VrKey key)
    {
        if (key == null || key.IsDestroyed || IsDestroyed || IsGrabbed)
            return;

        switch (key.Role.Value)
        {
            case VrKeyRole.Shift:
                CycleShift();
                return;
            case VrKeyRole.CapsLock:
                CapsLock.Value = !CapsLock.Value;
                RefreshShiftVisuals();
                return;
            case VrKeyRole.Close:
                Hide();
                return;
            case VrKeyRole.Escape:
                // cancel the edit uncommitted, the focus poll hides the panel next update
                // no field focused means the dashboard gets the cancel or Escape is dead on every dash screen
                if (TextInput.Focused is { IsDestroyed: false } focused)
                {
                    using (HoldWorldOf(focused))
                        focused.Cancel();
                }
                else
                    UserspaceDashboard.LocalInstance?.FeedEscape();
                return;
        }

        var input = TextInput.Focused;
        if (input == null || input.IsDestroyed)
        {
            // no text caret owner, so the dashboard takes it. its feed routes to the current screen and falls back to
            // the file browser search, same as the desktop key handler
            FeedDashboard(key);
            return;
        }

        using var hold = HoldWorldOf(input);
        switch (key.Role.Value)
        {
            case VrKeyRole.Character:
                input.TypeString(key.ActiveGlyph(ShiftFor(key)));
                ConsumeOneShotShift();
                break;
            case VrKeyRole.Space:
                input.TypeString(" ");
                break;
            case VrKeyRole.Backspace:
                input.PressBackspace();
                break;
            case VrKeyRole.Enter:
                // a one-shot shift makes it shift+enter, caps lock never does, same as a real keyboard -xlinka
                input.PressEnter(ShiftActive.Value && !ShiftHeld.Value);
                ConsumeOneShotShift();
                break;
            case VrKeyRole.Tab:
                input.PressTab();
                break;
            case VrKeyRole.ArrowLeft:
                input.MoveCaretBy(-1);
                break;
            case VrKeyRole.ArrowRight:
                input.MoveCaretBy(1);
                break;
            case VrKeyRole.ArrowUp:
                input.MoveCaretLine(up: true);
                break;
            case VrKeyRole.ArrowDown:
                input.MoveCaretLine(up: false);
                break;
            case VrKeyRole.Copy:
                input.CopySelection();
                break;
            case VrKeyRole.Paste:
                input.PasteClipboard();
                break;
        }
    }

    private void FeedDashboard(VrKey key)
    {
        var dash = UserspaceDashboard.LocalInstance;
        if (dash == null || dash.IsDestroyed)
            return;

        switch (key.Role.Value)
        {
            case VrKeyRole.Character:
                string glyph = key.ActiveGlyph(ShiftFor(key));
                if (!string.IsNullOrEmpty(glyph))
                    dash.FeedSearchChar(glyph[0]);
                ConsumeOneShotShift();
                break;
            case VrKeyRole.Space:
                dash.FeedSearchChar(' ');
                break;
            case VrKeyRole.Backspace:
                dash.FeedSearchBackspace();
                break;
            case VrKeyRole.Enter:
                dash.FeedEnter();
                break;
            case VrKeyRole.Tab:
                dash.FeedKey(DashboardKey.Tab);
                break;
            case VrKeyRole.ArrowLeft:
                dash.FeedKey(DashboardKey.Left);
                break;
            case VrKeyRole.ArrowRight:
                dash.FeedKey(DashboardKey.Right);
                break;
            case VrKeyRole.ArrowUp:
                dash.FeedKey(DashboardKey.Up);
                break;
            case VrKeyRole.ArrowDown:
                dash.FeedKey(DashboardKey.Down);
                break;
            case VrKeyRole.Copy:
                dash.FeedKey(DashboardKey.Copy);
                break;
            case VrKeyRole.Paste:
                dash.FeedKey(DashboardKey.Paste);
                break;
        }
    }

    // SHIFT STATE
    // off -> one-shot -> held -> off. one-shot clears after the next character key, held stays on. two QUICK taps
    // lock caps, a third drops it -xlinka

    public void CycleShift()
    {
        double now = World?.Time?.TotalTime ?? 0.0;
        double sinceLast = now - _lastShiftTap;

        if (ShiftHeld.Value)
        {
            ShiftHeld.Value = false;
            ShiftActive.Value = false;
        }
        else if (ShiftActive.Value)
        {
            // caps lock only on a real double tap. a late second tap finds shift already armed so cancel the one-shot
            // instead -xlinka
            if (sinceLast <= ShiftHoldWindow.Value)
                ShiftHeld.Value = true;
            else
                ShiftActive.Value = false;
        }
        else
        {
            ShiftActive.Value = true;
        }

        _lastShiftTap = now;
        RefreshShiftVisuals();
    }

    private void ConsumeOneShotShift()
    {
        if (!ShiftActive.Value || ShiftHeld.Value)
            return;
        ShiftActive.Value = false;
        RefreshShiftVisuals();
    }

    // one pass over the keys, no driver per key. fifty drivers on a panel that re-meshes its whole row on a text
    // change buys fuck all -xlinka
    private void RefreshShiftVisuals()
    {
        for (int i = 0; i < _keys.Count; i++)
        {
            var key = _keys[i];
            if (key != null && !key.IsDestroyed)
                key.ApplyShiftState(ShiftFor(key));
        }

        // off = the keys own fill, the two states paint through its colour driver cos a Helio button drives its own
        // backing and a direct write just gets reverted next pass
        color? shiftFill = ShiftHeld.Value ? ShiftHeldFill : ShiftActive.Value ? InspectorUI.AccentColor : null;
        for (int i = 0; i < _shiftLooks.Count; i++)
            _shiftLooks[i].Show(shiftFill);
        _capsLook.Show(CapsLock.Value ? ShiftHeldFill : null);
    }

    // shift with caps on gives lowercase letters, same as a real keyboard
    private bool ShiftFor(VrKey key) => ShiftActive.Value ^ (CapsLock.Value && key.IsLetter);

    private void RefreshPasteKey()
    {
        var key = _pasteKey.Target;
        if (key == null || key.IsDestroyed || key.Slot == null)
            return;

        bool available = TextInput.ClipboardAvailable;

        var button = key.Slot.GetComponent<Button>();
        if (button != null && !button.IsDestroyed)
            button.Interactable.Value = available;

        _pasteLook.Show(available ? null : KeyDisabledFill);

        var label = key.Label.Target;
        if (label != null && !label.IsDestroyed)
            label.Color.Value = available ? _pasteLook.Label : InspectorUI.MutedColor;
    }

    // PREVIEW

    private void UpdatePreview(TextInput? input)
    {
        if (_builtInLayout && _enterKey is { IsDestroyed: false } enter)
        {
            bool sends = input is { IsDestroyed: false } && input.Multiline.Value && input.SubmitOnEnter.Value;
            if (_enterSends != sends)
            {
                _enterSends = sends;
                var label = sends ? "Keyboard.Key.Send".AsLocale("Send") : "Keyboard.Key.Enter".AsLocale("Enter");
                LocaleTextRegistry.Bind(enter.Label.Target, in label);
            }
        }
        var preview = _preview.Target;
        if (preview == null || preview.IsDestroyed)
            return;

        string next = string.Empty;
        if (input != null && !input.IsDestroyed)
        {
            string value = input.Text.Value ?? string.Empty;
            // masked fields stay masked on the preview strip
            if (input.Mask.Value && value.Length > 0)
                value = new string('•', value.Length);
            int caret = System.Math.Clamp(input.CaretIndex, 0, value.Length);
            int start = System.Math.Max(0, caret - 60);
            int end = System.Math.Min(value.Length, start + 120);
            start = System.Math.Max(0, end - 120);
            if (start > 0)
                start = TextElements.Floor(value, start);
            if (end < value.Length)
                end = TextElements.Next(value, end - 1);
            next = (start > 0 ? "..." : string.Empty) + value[start..end].Insert(caret - start, "|")
                + (end < value.Length ? "..." : string.Empty);
        }

        // only on change, writing every frame re-tessellates the strip's chunk every frame
        if (preview.Content.Value != next)
            preview.Content.Value = next;
    }

    // LAYOUT -xlinka

    private void TakeUpLayout()
    {
        if (_built || Slot == null || Slot.IsDestroyed)
            return;
        _built = true;

        var design = Slot.GetComponent<KeyboardDesign>();
        _builtInLayout = design == null;
        design ??= VrKeyboardLayout.Build(Slot);
        if (Slot.GetComponent<RectTransform>() == null)
            VrKeyboardLayout.Size(Slot.AttachComponent<RectTransform>());

        // overlay + reserved band, world geometry cutting into the keyboard makes it unusable and depth test alone
        // clips
        // it against whatever youre standing near
        var canvas = Slot.GetOrAttachComponent<Canvas>();
        canvas.FollowTextScale = true;
        canvas.Overlay.Value = true;
        canvas.TopOverlay = true;
        canvas.SortingOrder.Value = KeyboardSortingOrder;
        // a layout that already drew, like a favourite loaded under userspace, has to re-mesh into the keyboards band
        canvas.MarkDirty();
        _canvas = canvas;

        _grab = Slot.GetOrAttachComponent<Grabbable>();
        _grab.AllowGrab.Value = true;
        _grab.Scalable.Value = true;
        _grab.Droppable.Value = false;
        _grab.KeepMomentum.Value = false;
        _grab.OnLocalGrabbed += OnGrabbed;
        _grab.OnLocalReleased += OnReleased;

        _keys.Clear();
        _shiftLooks.Clear();
        VrKey? capsKey = null;
        foreach (var key in Slot.GetComponentsInChildren<VrKey>())
        {
            if (key.IsDestroyed)
                continue;
            key.Keyboard.Target = this;
            if (key.Slot.GetComponent<Button>() is { } button)
            {
                button.KeepPressUntilRelease.Value = key.Repeats;
                button.SetAction(key.OnPressed);
            }
            _keys.Add(key);
            if (key.Role.Value == VrKeyRole.Enter && _enterKey == null)
                _enterKey = key;
            if (key.Role.Value == VrKeyRole.Shift)
            {
                _shiftKey.Target ??= key;
                _shiftLooks.Add(KeyLook.Of(key));
            }
            else if (key.Role.Value == VrKeyRole.CapsLock)
                capsKey ??= key;
            else if (key.Role.Value == VrKeyRole.Paste && _pasteKey.Target == null)
                _pasteKey.Target = key;
        }
        _preview.Target = design.Preview.Target!;
        _capsLook = KeyLook.Of(capsKey);
        _pasteLook = KeyLook.Of(_pasteKey.Target);
    }

    private readonly struct KeyLook
    {
        private readonly StateTint? _driver;
        private readonly color _normal, _highlight, _pressed, _disabled;
        public readonly color Label;

        private KeyLook(StateTint? driver, in color label)
        {
            _driver = driver;
            Label = label;
            _normal = driver?.RestColor.Value ?? default;
            _highlight = driver?.HoverColor.Value ?? default;
            _pressed = driver?.PushedColor.Value ?? default;
            _disabled = driver?.DisabledColor.Value ?? default;
        }

        public static KeyLook Of(VrKey? key)
        {
            if (key?.Slot == null || key.IsDestroyed)
                return new KeyLook(null, InspectorUI.TextColor);
            StateTint? found = null;
            foreach (var driver in key.Slot.GetComponents<StateTint>())
            {
                if (driver.Target.Target != null)
                {
                    found = driver;
                    break;
                }
            }
            return new KeyLook(found, key.Label.Target is { IsDestroyed: false } label ? label.Color.Value : InspectorUI.TextColor);
        }

        // null restores the key's own fill, otherwise shades are derived from state
        public void Show(color? state)
        {
            if (_driver == null || _driver.IsDestroyed)
                return;
            if (state is { } fill)
            {
                _driver.SetColors(fill);
                return;
            }
            Set(_driver.RestColor, _normal);
            Set(_driver.HoverColor, _highlight);
            Set(_driver.PushedColor, _pressed);
            Set(_driver.DisabledColor, _disabled);
        }

        private static void Set(Sync<color> field, in color value)
        {
            if (field.Value != value)
                field.Value = value;
        }
    }
}
