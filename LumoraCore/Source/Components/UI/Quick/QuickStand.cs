// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the simple menus own panel in a headset, small on a hand and big in front. the dash says when it is open and lends it the
// menu, this only knows where it stands and when there is something to show
// ahead of the pointers so the hand that carries it is put to sleep in the same frame - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
[DefaultUpdateOrder(-1050)]
public sealed class QuickStand : Component
{
    private enum Spot
    {
        None,
        Hand,
        Front,
    }

    // a dialog on the small menu keeps this much of it free on each side or it goes in front
    private const float DialogRim = 8f;
    private const float WideRim = 16f;
    // seconds a hand may go without tracking before the menu leaves the hands, and be back before it returns
    private const float LostAfter = 3f;
    private const float BackAfter = 0.5f;
    // seen this lately counts as there on an open, a hand drops out for a blink all the time
    private const float JustNow = 0.5f;
    private const float EaseSeconds = 0.25f;
    // the dashs own limits, turning to talk to somebody leaves it where it is
    private const float FollowsFromMetres = 0.75f;
    private const float FollowsFromDegrees = 140f;
    // updates a put away menu still gets to draw its first page for the next time
    private const int ParkUpdates = 240;
    private const int ParkTail = 12;

    private Dashboard? _dash;
    private Slot? _panel;
    private PanelSurface? _surface;
    private PanelPlacement? _placement;
    private Grabbable? _grab;
    private bool _open;
    private bool _pictured;
    private bool _leaving;
    private bool _grabbedBig;
    private int _park;
    private Spot _spot;
    private Chirality _side = Chirality.Left;
    private float _standsAt;
    private float _standsSize;
    private float _smallSize = float.NaN;
    private readonly float[] _gone = new float[2];
    private readonly float[] _here = new float[2];
    private readonly bool[] _there = new bool[2];

    public static QuickStand? LocalInstance { get; private set; }

    public Dashboard? Dash => _dash;
    public PanelSurface? Surface => _surface is { IsDestroyed: false } surface ? surface : null;
    public PanelPlacement? Placement => _placement;
    public Slot? PanelSlot => _panel;
    // the menu lives on this panel now, open or not
    public bool Holds { get; private set; }
    public bool IsUp => Holds && _open && Surface is { Seen: true };
    // the hand it rides, None while it stands in front
    public Chirality Hand => _open && _spot == Spot.Hand ? _side : Chirality.None;

    // from anywhere on its canvas
    public static QuickStand? Of(Slot? slot)
        => LocalInstance is { IsDestroyed: false, Surface: { } surface } stand && ReferenceEquals(PanelSurface.Of(slot), surface) ? stand : null;

    // the stick belongs to this panel while its beam is on something of it that scrolls
    internal bool ScrollsUnder(InteractionBeam beam)
        => IsUp && beam.CurrentPointerTarget is PanelSurfacePortal portal && ReferenceEquals(portal.Slot, Surface!.Slot)
            && portal.ScrollUnderLaser(beam, beam.PointerId) is { IsDestroyed: false } scroll
            && (scroll.ScrollRange.y > 1f || scroll.ScrollRange.x > 1f);

    public override void OnAwake()
    {
        base.OnAwake();
        LocalInstance = this;
    }

    internal void Take(Dashboard dash)
    {
        if (Holds)
            return;
        EnsureBuilt(dash);
        _gone[0] = _gone[1] = LostAfter;
        LookAtHands(0f);
        CountHands();
        Holds = true;
        _pictured = false;
        _dash = dash;
        dash.MoveFace(_surface);
        dash.FaceRefit += Refit;
        Refit();
        Park();
    }

    internal void GiveBack()
    {
        if (!Holds)
            return;
        Put();
        Holds = false;
        if (_dash != null)
        {
            _dash.FaceRefit -= Refit;
            _dash.MoveFace(null);
        }
        _park = 0;
        _panel!.ActiveSelf.Value = false;
    }

    // side = the hand whose menu button was pressed, None keeps the one used last
    internal void Open(Chirality side)
    {
        if (!Holds || _panel == null)
            return;
        if (side != Chirality.None && side != _side && !_open)
            _side = side;
        bool again = _open;
        _open = true;
        _park = 0;
        if (!again)
        {
            CountHands();
            _placement!.StopAnimation();
            _leaving = false;
            _spot = Spot.None;
            _surface!.Hold = false;
            _surface.SetSeen(false);
            _panel.ActiveSelf.Value = true;
        }
        Refit();
        Stand(fresh: again && _spot == Spot.Front);
        ShowWhenReady(appear: !again);
    }

    internal void Close()
    {
        if (!_open)
            return;
        _open = false;
        _pictured = false;
        ClaimHand();
        LetGo();
        if (_surface is not { Seen: true } surface)
        {
            Park();
            return;
        }
        // the menu goes back to its first page right away, that must not show on the way out
        surface.Hold = true;
        _leaving = true;
        _placement!.Vanish(Park);
    }

    // gone in this frame, whatever it was doing
    private void Put()
    {
        _open = false;
        _pictured = false;
        ClaimHand();
        LetGo();
        _placement?.StopAnimation();
        Park();
    }

    private void Park()
    {
        _leaving = false;
        _spot = Spot.None;
        if (_surface == null || _panel == null)
            return;
        _surface.SetSeen(false);
        _surface.Hold = false;
        _panel.ActiveSelf.Value = true;
        _park = ParkUpdates;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        // the dash only updates while it is open. a headset put on or a menu picked while it is closed has to land here, or
        // the first open in a headset has the whole menu to lay out
        UserspaceDashboard.LocalInstance?.FollowMode();
        if (!Holds || _panel == null || _surface == null)
            return;
        LookAtHands(World.Time.WallDelta);
        if (!_open)
        {
            StepPark();
            return;
        }
        Refit();
        Stand();
        ShowWhenReady(appear: true);
        bool movable = _spot == Spot.Front;
        if (_grab!.AllowGrab.Value != movable)
            _grab.AllowGrab.Value = movable;
    }

    private void StepPark()
    {
        if (_park <= 0 || _leaving)
            return;
        Refit();
        // a few more once it is drawn, pictures on the page still land
        if (_pictured && _park > ParkTail && _surface!.Canvas is { IsRebuildInProgress: false })
            _park = ParkTail;
        if (--_park == 0)
            _panel!.ActiveSelf.Value = false;
    }

    public override void OnDestroy()
    {
        ClaimHand(nobody: true);
        if (_grab != null)
        {
            _grab.OnLocalGrabbed -= OnGrabbed;
            _grab.OnLocalReleased -= OnReleased;
        }
        if (ReferenceEquals(LocalInstance, this))
            LocalInstance = null;
        base.OnDestroy();
    }

    private void EnsureBuilt(Dashboard dash)
    {
        if (_surface is { IsDestroyed: false })
            return;
        _panel = Slot.AddSlot("Panel");
        _panel.Persistent.Value = false;
        _grab = _panel.AttachComponent<Grabbable>();
        _grab.AllowGrab.Value = false;
        _grab.Scalable.Value = true;
        _grab.Droppable.Value = false;
        // below the canvas so a press on a control stays a press, a grab walks up here from the surface hit
        _grab.InteractionPriority.Value = -1;
        _grab.OnLocalGrabbed += OnGrabbed;
        _grab.OnLocalReleased += OnReleased;

        _placement = _panel.AttachComponent<PanelPlacement>();
        _placement.InTheirMetres = true;
        _placement.FollowsFromMetres = FollowsFromMetres;
        _placement.FollowsFromDegrees = FollowsFromDegrees;

        _surface = PanelSurface.Create(_panel, new float2(QuickMenu.SmallWidth, QuickMenu.SmallHeight), plain: true, bend: MenuPose.Bend);
        _surface.SetSeen(false);
        _surface.WatchFont(dash.Font.Target);
        _surface.WatchFont(dash.FontSemibold.Target);
        _surface.WatchFont(dash.FontBold.Target);
        _surface.WatchFont(dash.FontMono.Target);
        _surface.Covers = point => _dash?.Quick?.Covers(point) != false;
        _surface.Resized += OnResized;
    }

    // SIZE

    private bool BigOpen => _dash?.Quick is { BigOpen: true };

    private void Refit()
    {
        if (!Holds || _surface == null || _dash == null)
            return;
        bool big = BigOpen;
        var menu = big ? new float2(QuickMenu.BigWidth, QuickMenu.BigHeight) : new float2(QuickMenu.SmallWidth, QuickMenu.SmallHeight);
        var dialog = _dash.DialogRoom();
        bool fits = dialog.x <= menu.x - DialogRim * 2f && dialog.y <= menu.y - DialogRim * 2f;
        var size = fits ? menu : new float2(MathF.Max(menu.x, dialog.x + WideRim * 2f), MathF.Max(menu.y, dialog.y + WideRim * 2f));
        if (size != _surface.NextSize || !_pictured && !_surface.Changing)
            _surface.ResizeWhenDrawn(size, bent: big, PixelsFor(big, OnHandAt(size)));
    }

    private void OnResized()
    {
        _pictured = true;
        if (!_open)
            return;
        Stand();
    }

    // what is drawn decides, the menu may already be laying out its other size
    private bool OnHandAt(in float2 size)
        => size.x <= QuickMenu.SmallWidth + 0.5f && size.y <= QuickMenu.SmallHeight + 0.5f
            && EngineSettings.SmallMenuPlace == EngineSettings.MenuPlace.OnHand && _there[0] && _there[1] && !TypesHere;

    private float PixelsFor(bool big, bool onHand)
    {
        float unit = onHand ? MenuPose.HandUnit * SmallSize() : MenuPose.FrontUnit * FrontSize(big);
        float height = EngineSettings.MenuHeight, distance = EngineSettings.MenuDistance;
        return MenuPose.PixelsPerUnit(onHand, unit, MathF.Sqrt(distance * distance + height * height), UserspaceDashboard.PixelsPerUnit);
    }

    private float FrontSize(bool big) => big ? EngineSettings.MenuSize : SmallSize();

    // its size row is a slider on that same menu, so a new size waits for the trigger to let go or the slider walks off from
    // under the beam that drags it - xlinka
    private float SmallSize()
    {
        float wanted = EngineSettings.SmallMenuSize;
        if (wanted != _smallSize)
        {
            var actions = Engine.Current?.InputInterface?.Actions;
            if (float.IsNaN(_smallSize) || actions?.Interaction(Chirality.Left).Primary.Held != true && actions?.Interaction(Chirality.Right).Primary.Held != true)
                _smallSize = wanted;
        }
        return _smallSize;
    }

    // the freeform switch, it stays in the room where it was put
    private static bool StaysPut => UserspaceDashboard.LocalInstance is { Freeform.Value: true };

    // PLACE

    // fresh = called for while it already stands in front, so back to where the eyes are now
    private void Stand(bool fresh = false)
    {
        if (_surface == null || _placement == null || !_pictured || _grab is { IsGrabbed: true })
            return;
        bool big = _surface.Bend > 0f;
        var spot = !big && OnHandAt(_surface.Size) ? Spot.Hand : Spot.Front;
        float size = spot == Spot.Hand ? SmallSize() : FrontSize(big);
        bool stays = spot == Spot.Front && StaysPut;
        // anything that moves it folded into one number, so nothing is placed again while nothing changed
        float at = spot == Spot.Hand ? (int)_side : EngineSettings.MenuDistance * 7f + EngineSettings.MenuHeight * 131f + EngineSettings.MenuTurn * 1031f
            + (big ? 8191f : 0f) + (stays ? 16381f : 0f);
        if (!fresh && spot == _spot && at == _standsAt && size == _standsSize)
            return;
        bool moves = spot != _spot;
        _spot = spot;
        _standsAt = at;
        _standsSize = size;
        _surface.SetPixels(PixelsFor(big, spot == Spot.Hand));
        if (spot == Spot.Hand)
        {
            float scale = MenuPose.HandUnit / PanelSurface.UnitMeters * size;
            MenuPose.OnHand(_side, _surface.Size.y * PanelSurface.UnitMeters * scale, out var position, out var rotation);
            _placement.Place(PanelAnchor.Wrist, _side, position, rotation, scale);
        }
        else
        {
            float scale = MenuPose.FrontUnit / PanelSurface.UnitMeters * size;
            MenuPose.InFront(EngineSettings.MenuDistance, EngineSettings.MenuHeight, EngineSettings.MenuTurn, Depth(big, scale), out var position, out var rotation);
            _placement.Place(PanelAnchor.Follow, _side, position, rotation, scale, moves || fresh ? 0f : EaseSeconds);
            if (stays)
                _placement.Pin();
        }
        if (moves && _surface.Seen)
            _placement.Appear();
        ClaimHand();
    }

    private float Depth(bool big, float scale)
        => big ? CurvedPlaneRay.Depth(_surface!.Size.x * PanelSurface.UnitMeters, MenuPose.Bend) * scale : 0f;

    private void ShowWhenReady(bool appear)
    {
        if (!_open || _surface is not { Seen: false, Changing: false } || !_pictured || _spot == Spot.None)
            return;
        _surface.SetSeen(true);
        if (appear)
            _placement!.Appear();
        ClaimHand();
    }

    private void ClaimHand(bool nobody = false)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null)
            input.MenuHand = nobody ? Chirality.None : Hand;
    }

    // HANDS

    private static bool Tracked(Chirality side)
        => UserspacePointer.ForSide(side)?.Slot?.GetComponent<TrackedDeviceDriver>() is { IsTracking.Value: true };

    // for an open, without waiting for one that comes or goes
    private void CountHands()
    {
        _there[0] = _gone[0] < JustNow;
        _there[1] = _gone[1] < JustNow;
    }

    private void LookAtHands(float delta)
    {
        for (int i = 0; i < 2; i++)
        {
            bool tracked = Tracked(i == 0 ? Chirality.Left : Chirality.Right);
            _gone[i] = tracked ? 0f : _gone[i] + delta;
            _here[i] = tracked ? _here[i] + delta : 0f;
            _there[i] = _there[i] ? _gone[i] < LostAfter : _here[i] > BackAfter;
        }
    }

    // GRAB

    private void LetGo()
    {
        if (_grab is { IsGrabbed: true, Grabber: { } grabber })
            grabber.Release(_grab);
        if (_grab != null)
            _grab.AllowGrab.Value = false;
    }

    private void OnGrabbed(IGrabbable item)
    {
        _surface?.Canvas?.ReleaseAllPointers();
        _placement!.Held = true;
        _grabbedBig = BigOpen;
    }

    // keeps where it was put and how big, then eases to facing the eyes from there
    private void OnReleased(IGrabbable item)
    {
        if (_placement == null || _surface == null || _panel == null)
            return;
        _placement.Held = false;
        if (!_open || !_placement.TryAnchorPose(out var anchor, out var turn))
            return;
        bool big = _surface.Bend > 0f;
        // swapped for the other one while it was held, what it was let go at says nothing about that one
        if (big != _grabbedBig || BigOpen != big)
        {
            _spot = Spot.None;
            return;
        }
        float metre = PanelPlacement.UserspaceScale();
        float scale = MathF.Abs(_panel.GlobalScale.y) / metre;
        if (!float.IsFinite(scale) || scale <= 0f)
            return;
        var middle = _panel.GlobalPosition - _panel.GlobalRotation * float3.Forward * (Depth(big, scale) * metre);
        var offset = turn.Inverse * (middle - anchor) * (1f / metre);
        if (!float.IsFinite(offset.x) || !float.IsFinite(offset.y) || !float.IsFinite(offset.z))
            return;
        float size = scale * PanelSurface.UnitMeters / MenuPose.FrontUnit;
        if (big)
            Keep(size, EngineSettings.MenuSize, v => EngineSettings.MenuSize = v);
        else
            Keep(size, EngineSettings.SmallMenuSize, v => EngineSettings.SmallMenuSize = v);
        if (StaysPut)
        {
            _standsSize = FrontSize(big);
            _surface.SetPixels(PixelsFor(big, onHand: false));
            return;
        }
        float distance = MathF.Sqrt(offset.x * offset.x + offset.z * offset.z);
        Keep(distance, EngineSettings.MenuDistance, v => EngineSettings.MenuDistance = v);
        Keep(offset.y, EngineSettings.MenuHeight, v => EngineSettings.MenuHeight = v);
        Keep(distance > 1e-4f ? MathF.Atan2(-offset.x, -offset.z) * (180f / MathF.PI) : 0f, EngineSettings.MenuTurn, v => EngineSettings.MenuTurn = v);
        _standsSize = float.NaN;
        Stand();
    }

    // every write saves the store and goes to the account, and a key left at its default stays out of both
    private static void Keep(float value, float kept, Action<float> write)
    {
        if (MathF.Abs(value - kept) > 1e-3f)
            write(value);
    }

    // KEYBOARD

    // share of the menu that stays in sight above the keys
    private const float KeysUnder = 0.62f;
    private const float KeysFurthest = 0.54f;
    private const float KeysNearest = 0.3f;

    private static bool TypesHere => VrKeyboard.LocalInstance is { IsDestroyed: false, TypesOnMenu: true };

    // under the upper half of the menu and nearer than it. it always stands in front while somebody types on it, a hand that
    // holds it up has no room for keys under it and cant type with it either. height = the keyboards, metres - xlinka
    internal bool TryKeyboardSpot(float height, out float3 centre, out floatQ rotation)
    {
        centre = default;
        rotation = floatQ.Identity;
        if (!IsUp || Surface is not { } surface || !PanelPlacement.TryHeadFrame(out var eyes, out var level))
            return false;
        // still on the hand in the frame the keys come up
        Stand();
        float metre = PanelPlacement.UserspaceScale();
        var inverse = level.Inverse;
        float3 Seen(float share) => inverse * (surface.Slot.LocalPointToGlobal(new float3(0f, share * surface.Size.y * PanelSurface.UnitMeters, 0f)) - eyes) * (1f / metre);
        static float Climb(in float3 at) => MathF.Atan2(at.y, MathF.Sqrt(at.x * at.x + at.z * at.z));
        var middle = Seen(0f);
        float top = Climb(Seen(0.5f)), bottom = Climb(Seen(-0.5f));
        float distance = System.Math.Clamp(middle.Length * 0.8f, KeysNearest, KeysFurthest);
        float up = top - (top - bottom) * KeysUnder - MathF.Atan2(height * 0.5f, distance * metre);
        float yaw = MathF.Atan2(-middle.x, -middle.z);
        var view = level * new float3(-MathF.Sin(yaw) * MathF.Cos(up), MathF.Sin(up), -MathF.Cos(yaw) * MathF.Cos(up));
        centre = eyes + view * (distance * metre);
        rotation = LaserCarry.FacingRotation(-view, level * float3.Up);
        return true;
    }

    // true when the menu is between the eyes and any corner of a keyboard standing there, or it stands in the menu
    internal bool Hides(in float3 centre, in floatQ rotation, in float2 size)
    {
        if (!IsUp || Surface is not { } surface || !PanelPlacement.TryHeadFrame(out var eyes, out _))
            return false;
        var half = surface.Size * (PanelSurface.UnitMeters * 0.5f);
        var from = surface.Slot.GlobalPointToLocal(eyes);
        for (int i = 0; i < 9; i++)
        {
            var key = centre + rotation * new float3((i % 3 - 1) * size.x * 0.5f, (i / 3 - 1) * size.y * 0.5f, 0f);
            var to = surface.Slot.GlobalPointToLocal(key) - from;
            if (from.z <= 0f || to.z >= 0f)
                continue;
            float t = -from.z / to.z;
            var at = from + to * t;
            if (t <= 1.02f && MathF.Abs(at.x) <= half.x && MathF.Abs(at.y) <= half.y)
                return true;
        }
        return false;
    }

    // canvas units from the middle, position and turn of the picture there and how big a unit is
    internal bool TryPointOn(in float2 point, out float3 position, out floatQ rotation, out float metersPerUnit)
    {
        position = default;
        rotation = floatQ.Identity;
        metersPerUnit = 0f;
        if (Surface is not { } surface)
            return false;
        var size = surface.Size * PanelSurface.UnitMeters;
        position = surface.Slot.LocalPointToGlobal(CurvedPlaneRay.PointAt(size, surface.Bend, point * PanelSurface.UnitMeters));
        rotation = surface.Slot.GlobalRotation;
        metersPerUnit = PanelSurface.UnitMeters * MathF.Abs(surface.Slot.GlobalScale.y);
        return true;
    }
}
