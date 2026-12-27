// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Touch;
using Lumora.Core.Components.UI.Feedback;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public class UserspaceDashboard : UIComponent
{
    // design canvas. wider than 16:9 gets more width, narrower keeps the full design width and gets more HEIGHT
    // narrowing the canvas to the window runs the tab bar, top bar and widget cards into each other on a near-square
    // phone, 768 wide on a Fold
    internal const int DesignWidth = 1280;
    internal const int DesignHeight = 720;
    private const int MaxCaptureSide = 2560;
    // 1 on a standalone headset, a ViewportTexture has no mipmaps so minification aliases like hell and text turns to noise -xlinka
    private static int SupersampleScale => Engine.IsStandaloneHeadset ? 1 : 2;
    internal static float PixelsPerUnit => SupersampleScale;
    private const float CanvasScale = 0.001f;
    private const float CaptureDistance = 1f;

    // SortingOffset = RenderQueue + SortingOrder, uncapped. world UI, lasers and context menus sit at ~4000-10000 -xlinka
    private const int DashSurfaceSortingOrder = UserspaceRenderBands.DashSurfaceSortingOrder;
    private static readonly float3 RigWorldPosition = new float3(0f, 1000f, 0f);

    private int _captureWidth = DesignWidth;
    private int _captureHeight = DesignHeight;

    public readonly Sync<bool> IsOpen;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Distance;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> VerticalOffset;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DisplayHeight;
    public readonly Sync<bool> FollowViewWhileOpen;
    public readonly Sync<bool> Freeform;
    public readonly AssetRef<FontSet> Font;
    public readonly AssetRef<FontSet> FontSemibold;
    public readonly AssetRef<FontSet> FontBold;
    public readonly AssetRef<FontSet> FontMono;

    private Slot? _renderRig;
    private Slot? _canvasSlot;
    private Slot? _surfaceSlot;
    private Dashboard? _dashboard;
    private RenderTextureProvider? _renderTexture;
    private CurvedPlaneMesh? _displayMesh;
    private CustomShaderMaterial? _displayMaterial;
    private MeshRenderer? _displayRenderer;
    private bool _externalDisplay;
    private FontProvider? _fontProvider;
    private FontProvider? _fontProviderSemibold;
    private FontProvider? _fontProviderBold;
    private FontProvider? _fontProviderMono;
    private Grabbable? _grabHandle;
    private bool _lastFreeform;

    // yaw about the eyes the headset dash was placed at, reset on next open. distance, height and size are per-user,
    // kept in EngineSettings -xlinka
    private float _turn;
    private const float MaxTurn = 80f * MathF.PI / 180f;
    // released dash eases from where it was dropped into place, in the anchor's frame
    private const float SettleSeconds = 0.25f;
    private float _settle = 1f;
    private float3 _settleOffset;
    private floatQ _settleTurn = floatQ.Identity;
    private float _settleSize = 1f;

    // pitch never followed. no head lock, the engines head sample is a frame behind the eye pose so a locked panel
    // swims like hell -xlinka
    private const float FollowPositionSpeed = 3f;
    private const float FollowRotationSpeed = 3f;
    private const float FollowActivationDistance = 0.75f;
    private const float FollowActivationAngle = 140f;
    private const float FollowDeactivationDistance = 0.1f;
    private const float FollowDeactivationAngle = 10f;
    // degrees up from level the panel leans about the eyes, see EngineSettings.DashTilt. the anchors stay level - xlinka
    private float _lean;
    private float _leanTarget;
    private bool _leanFollow;
    private const float LeanStart = 20f;
    private const float LeanSettle = 3f;
    private const float LeanDown = 40f;
    private const float LeanUp = 80f;
    // one hold of the by hand dash. it leans only once carried this many degrees up or down from where it was gripped
    private bool _carrySeen;
    private bool _carryLeaning;
    private float _carryFrom;
    private const float CarryLeanStart = 3f;
    // degrees off eye level, upright inside one band, facing the eyes past two, faded in between
    private const float LevelBand = 5f;
    private const float CarryLeanEase = 12f;
    // cos 80, the steepest the lean goes
    private const float SteepShare = 0.1736f;
    private float3 _anchorPosition;
    private floatQ _anchorRotation = floatQ.Identity;
    private float3 _anchorTargetPosition;
    private floatQ _anchorTargetRotation = floatQ.Identity;
    private bool _followActivated;
    private bool _anchorValid;
    private bool _wasOpen;
    // origin frame at the last placement, so switching to another one is detected
    private World? _originWorld;
    private UserRoot? _originRoot;
    private Slot? _originSlot;
    private float3 _originPosition;
    private floatQ _originRotation = floatQ.Identity;
    private float _originScale = 1f;
    private bool _originHeadset;
    private bool _originSeen;
    // rig reach for pointers with no beam like a fingertip, nothing measures an angle for them
    private const float DefaultRigReach = 0.5f;
    private const float MinRigReach = 0.01f;
    private const double SlowOpenMs = 50.0;
    private double _openMs;
    // last seen font atlas generation, new glyphs rasterize on demand and bump it
    // re-render the viewport on change or new text stays fucking blank under render-on-dirty -xlinka
    private int _lastFontGeneration = -1;
    private bool _built;
    private bool _defaultScreensBuilt;

    public Dashboard? Dashboard => _dashboard;

    public RenderTextureProvider? RenderTextureSource => _renderTexture;

    private QuickStand? _stand;

    // the simple menu in a headset has a panel of its own. this component still says open and closed for it and routes the
    // keys, but its surface, its capture and where it stands are all switched off - xlinka
    public bool OnStand => _stand is { IsDestroyed: false, Holds: true };
    public QuickStand? Stand => OnStand ? _stand : null;

    // what the menu is drawn on. lasers are restricted to this slot while the dash is open on desktop
    public Slot? SurfaceSlot => OnStand ? _stand!.Surface?.Slot : _surfaceSlot != null && !_surfaceSlot.IsDestroyed ? _surfaceSlot : null;

    // null until built
    public static UserspaceDashboard? LocalInstance { get; private set; }

    public UserspaceDashboard()
    {
        IsOpen = new Sync<bool>(this, false);
        // desktop is the monitor plane fitted to the window at any distance. headset placement is per-user, kept in
        // EngineSettings and set by moving the dash -xlinka
        Distance = new Sync<float>(this, 0.85f);
        VerticalOffset = new Sync<float>(this, 0.05f);
        DisplayHeight = new Sync<float>(this, 1.0f);
        FollowViewWhileOpen = new Sync<bool>(this, true);
        Freeform = new Sync<bool>(this, false);
        Font = new AssetRef<FontSet>(this);
        FontSemibold = new AssetRef<FontSet>(this);
        FontBold = new AssetRef<FontSet>(this);
        FontMono = new AssetRef<FontSet>(this);
    }

    public override void OnStart()
    {
        base.OnStart();
        LocalInstance = this;
        // closing the dash deactivates its slot but the camera has to keep running for focused world moves, window
        // feed
        // and streaming, so the director gets its own slot -xlinka
        var directorSlot = World?.RootSlot?.FindChildOrAdd("Camera Director") ?? Slot;
        if (directorSlot.GetComponent<CameraDirector>() == null)
            directorSlot.AttachComponent<CameraDirector>();
        if (directorSlot.GetComponent<SocialNotifications>() == null)
            directorSlot.AttachComponent<SocialNotifications>();
        if (directorSlot.GetComponent<MuteCue>() == null)
            directorSlot.AttachComponent<MuteCue>();
        _stand = (Slot.Parent ?? World!.RootSlot).AddSlot("Quick Menu").AttachComponent<QuickStand>();
        EnsureBuilt();
        ApplyOpenState();
        ScheduleRigParkAfterWarmup();
    }

    // park the rig before the canvas ever built and the first open shows the UI assembling piece by piece, layout
    // then glyphs, looks shit. warm it up once at startup then park while closed
    private bool _rigWarmed;

    private void ScheduleRigParkAfterWarmup()
    {
        void Check()
        {
            if (IsDestroyed) return;
            var canvas = _canvasSlot?.GetComponent<Canvas>();
            if (canvas?.RootChunk != null)
            {
                // wait so glyph atlas re-renders land before parking
                World?.RunInUpdates(120, () =>
                {
                    if (IsDestroyed) return;
                    _rigWarmed = true;
                    ApplyOpenState();
                });
            }
            else
            {
                World?.RunInUpdates(30, Check);
            }
        }
        World?.RunInUpdates(30, Check);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        EnsureBuilt();
        ApplyMode();
        ApplyOpenState();

        var input = Engine.Current?.InputInterface;
        if (input != null)
            input.IsDashboardOpen = IsOpen.Value;

        // one dash surface, curved world-space panel in VR, flat and fitted to the window on desktop
        // desktop cursor steers the laser over it so the laser dot is the only pointer
        bool open = IsOpen.Value;
        bool vr = input?.VR_Active ?? false;
        bool here = open && !OnStand;
        if (_surfaceSlot != null)
            _surfaceSlot.ActiveSelf.Value = here;

        if (_displayMesh != null)
            _displayMesh.Curvature.Value = vr ? 0.5f : 0f;

        // first visible frame forces a re-render, reactivating the parked rig doesnt dirty the canvas so the dash
        // stays bloody blank until a tab switch. does what a tab switch does, on open
        if (open && !_wasOpen)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            _dashboard?.ForceRebuild();
            double took = _openMs + System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            _openMs = 0.0;
            if (took > SlowOpenMs)
                Logging.Logger.Log($"UserspaceDashboard: opened in {took:0} ms");
        }
        _wasOpen = open;

        // offscreen UI only renders on change, the canvas flags a render after each mesh submit and we pulse the
        // viewport once for it
        // a static dash keeps its last frame at zero GPU cost, no 2x supersampled capture every frame -xlinka
        if (here)
        {
            var canvas = _canvasSlot?.GetComponent<Canvas>();
            if (canvas != null && canvas.ConsumeRenderRequested())
            {
                FrameLayout(canvas);
                _renderTexture?.Asset?.RequestRender();
            }

            // UVs can arrive before the bloody font atlas so render again after the generation changes
            // wait out the rebuild and leave the generation pending till that render can actually run - xlinka
            int fontGeneration = Font.Target?.Asset?.CacheGeneration ?? 0;
            if (fontGeneration != _lastFontGeneration && canvas != null && !canvas.IsRebuildInProgress)
            {
                _lastFontGeneration = fontGeneration;
                _renderTexture?.Asset?.RequestRender();
            }
        }

        // VR grip anywhere on the dash grabs it, a second hand stretches it. follow mode keeps the release spot in
        // front of the eyes, freeform stays put
        // grab is found by walking up from the lasers surface so it never has to win the laser over the canvas and
        // clicks are untouched. edit mode grips a widget instead -xlinka
        if (_grabHandle != null)
        {
            bool movable = here && !WidgetPanel.EditMode && Engine.Current?.InputInterface?.IsVRActive == true;
            if (_grabHandle.AllowGrab.Value != movable)
                _grabHandle.AllowGrab.Value = movable;
            if (_grabHandle.InteractionPriority.Value != -1)
                _grabHandle.InteractionPriority.Value = -1;
        }

        // not here, userspace updates before the session world so the head pose is a frame stale and the dash bobs
        // OnLateUpdate positions instead. closed it doesnt run so keep the freeform edge-tracker current here -xlinka
        if (!open)
            _lastFreeform = Freeform.Value;
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);

        // late update cos common update reads a stale head, userspace updates before the session world, and the dash
        // trails
        // pointer hit-testing is fine, at cast time surface and rig poses both come from this late phase -xlinka
        if (!IsOpen.Value || OnStand)
            return;

        var input = Engine.Current?.InputInterface;
        bool vr = input?.VR_Active ?? false;
        bool stepped = StepOrigin(out var shift, out var turn, out var grow);

        if (!vr)
        {
            PositionDesktopProjection(input);
            return;
        }

        if (stepped)
            CarryWithView(shift, turn, grow);
        if (!TryGetFocusedViewPose(out _, out _))
            return;

        // follow carries locomotion at once and only eases tracked head motion -xlinka
        // freeform leaves it where placed and snaps it in front once when freeform turns on so it stays in reach
        bool freeform = Freeform.Value;
        if (!freeform)
        {
            if (_lastFreeform)
            {
                _turn = 0f;
                ResetFollowAnchor();
            }
            else if (FollowViewWhileOpen.Value)
                FollowFocusedViewLazily(delta);
        }
        else if (!_lastFreeform)
        {
            PositionInFrontOfFocusedView();
        }
        _lastFreeform = freeform;
    }

    // head position + yaw about the user's own up. head roll never reaches the panel, pitch only through the lean the
    // tilt setting asks for, so a user on a wall or upside down still sees it upright - xlinka
    private static bool TryGetFocusedViewAnchor(out float3 position, out floatQ yaw) => TryGetFocusedViewAnchor(out position, out yaw, out _);

    private static bool TryGetFocusedViewAnchor(out float3 position, out floatQ yaw, out float lean)
    {
        if (!TryGetFocusedViewPose(out position, out var headRotation))
        {
            yaw = floatQ.Identity;
            lean = 0f;
            return false;
        }

        yaw = YawFor(headRotation);
        lean = LeanFor(headRotation);
        return true;
    }

    // looking straight up or down the look has nothing left on the floor to turn by, the top of the head still does.
    // only once it can lean, upright keeps the old yaw exactly - xlinka
    private static floatQ YawFor(in floatQ headRotation)
    {
        if (EngineSettings.DashTilt == EngineSettings.DashLean.Upright)
            return PanelPlacement.YawOf(headRotation);
        var person = PanelPlacement.PersonFrame();
        var look = person.Inverse * (headRotation * float3.Backward);
        var up = person.Inverse * (headRotation * float3.Up);
        var flat = new float3(look.x - MathF.Sign(look.y) * up.x, 0f, look.z - MathF.Sign(look.y) * up.z);
        return flat.LengthSquared > 1e-6f
            ? (person * floatQ.AxisAngleRad(float3.Up, MathF.Atan2(-flat.x, -flat.z))).Normalized
            : person;
    }

    private static float LeanFor(in floatQ headRotation)
    {
        switch (EngineSettings.DashTilt)
        {
            case EngineSettings.DashLean.FollowHead:
                var look = PanelPlacement.PersonFrame().Inverse * (headRotation * float3.Backward);
                float up = MathF.Asin(System.Math.Clamp(look.y / MathF.Max(look.Length, 1e-6f), -1f, 1f)) * (180f / MathF.PI);
                return System.Math.Clamp(up, -LeanDown, LeanUp);
            case EngineSettings.DashLean.ByHand:
                return EngineSettings.DashPitch;
            default:
                return 0f;
        }
    }

    // positive leans the view direction up, about the anchor's own right - xlinka
    private static floatQ Leaning(float degrees) => floatQ.AxisAngleRad(float3.Right, degrees * (MathF.PI / 180f));

    private static float AngleBetweenDegrees(floatQ a, floatQ b)
    {
        float dot = MathF.Min(1f, MathF.Abs(floatQ.Dot(a, b)));
        return 2f * MathF.Acos(dot) * (180f / MathF.PI);
    }

    private void FollowFocusedViewLazily(float delta)
    {
        if (!TryGetFocusedViewAnchor(out var headPosition, out var headYaw, out float lean))
        {
            PositionInFrontOfFocusedView();
            return;
        }

        if (!_anchorValid)
        {
            _anchorPosition = _anchorTargetPosition = headPosition;
            _anchorRotation = _anchorTargetRotation = headYaw;
            _lean = _leanTarget = lean;
            _anchorValid = true;
            _followActivated = false;
        }

        // the lean has its own lazy follow, a glance up shouldnt drag the menu after it but lying back should
        // leaning back moves the head too, so a new lean takes the place along with it - xlinka
        if (MathF.Abs(lean - _leanTarget) >= LeanStart)
            _leanFollow = _followActivated = true;
        if (MathF.Abs(lean - _lean) <= LeanSettle)
            _leanFollow = false;
        if (_leanFollow || _followActivated)
            _leanTarget = lean;

        // in the users own metres, divided by userspace scale, so step length matches at any avatar size
        float distance = (headPosition - _anchorPosition).Length / PanelPlacement.UserspaceScale();
        float angle = AngleBetweenDegrees(headYaw, _anchorRotation);
        if (distance >= FollowActivationDistance || angle >= FollowActivationAngle)
            _followActivated = true;
        if (distance <= FollowDeactivationDistance && angle <= FollowDeactivationAngle)
            _followActivated = false;
        if (_followActivated)
        {
            _anchorTargetPosition = headPosition;
            _anchorTargetRotation = headYaw;
        }

        float pt = MathF.Min(1f, delta * FollowPositionSpeed);
        float rt = MathF.Min(1f, delta * FollowRotationSpeed);
        _anchorPosition = float3.Lerp(_anchorPosition, _anchorTargetPosition, pt);
        _anchorRotation = floatQ.Slerp(_anchorRotation, _anchorTargetRotation, rt);
        _lean += (_leanTarget - _lean) * rt;

        if (_settle < 1f && _grabHandle is not { IsGrabbed: true })
            _settle = MathF.Min(1f, _settle + delta / SettleSeconds);
        PlaceRelativeToAnchor(_anchorPosition, _anchorRotation);
    }

    // placed off the anchor at the saved distance, height, turn and size, all in the user's own metres so it reads
    // the same at any size
    // faces the eyes. a held dash rides the hand
    // turned about the users up before the lean, leaning first then turning rolls it crooked off to the side -xlinka
    private void PlaceRelativeToAnchor(float3 anchorPosition, floatQ anchorRotation)
    {
        if (_grabHandle is { IsGrabbed: true })
            return;
        float scale = PanelPlacement.UserspaceScale();
        var offset = new float3(0f, EngineSettings.DashHeight, -EngineSettings.DashDistance);
        var settled = floatQ.Identity;
        float size = EngineSettings.DashSize;
        if (_settle < 1f)
        {
            float t = _settle * _settle * (3f - 2f * _settle);
            offset = float3.Lerp(_settleOffset, offset, t);
            settled = floatQ.Slerp(_settleTurn, settled, t);
            size = _settleSize + (size - _settleSize) * t;
        }
        var leaned = anchorRotation * floatQ.AxisAngleRad(float3.Up, _turn) * Leaning(_lean);
        Slot.GlobalPosition = anchorPosition + leaned * (offset * scale);
        Slot.GlobalRotation = leaned * settled;
        var local = float3.One * (size * scale);
        if (Slot.LocalScale.Value != local)
            Slot.LocalScale.Value = local;
    }

    // VR release. follow mode takes the release spot around the eyes and eases in, out of reach it clamps to the
    // nearest allowed spot. freeform keeps its room spot
    // size kept either way, all in the users own metres. closed while held means the later release is ignored. a hold
    // that moved nothing writes nothing -xlinka
    private void OnLetGo(IGrabbable _)
    {
        _carrySeen = false;
        if (IsDestroyed || Slot == null || !IsOpen.Value || Engine.Current?.InputInterface?.IsVRActive != true)
            return;
        float scale = PanelPlacement.UserspaceScale();
        float size = MathF.Abs(Slot.GlobalScale.y) / scale;
        bool sized = float.IsFinite(size) && size > 0f;
        if (sized)
            Keep(size, EngineSettings.DashSize, v => EngineSettings.DashSize = v);
        // by hand keeps the lean it was let go at, freeform too so the next open leans the same, never the roll. the
        // rest keep theirs and only take the place - xlinka
        bool byHand = EngineSettings.DashTilt == EngineSettings.DashLean.ByHand;
        if (Freeform.Value)
        {
            if (byHand)
                KeepHeldLean(PanelPlacement.PersonFrame());
            return;
        }
        if (!_anchorValid)
            return;
        if (byHand && KeepHeldLean(_anchorRotation))
            _lean = _leanTarget = EngineSettings.DashPitch;
        var level = _anchorRotation.Inverse * (Slot.GlobalPosition - _anchorPosition) * (1f / scale);
        if (!float.IsFinite(level.x) || !float.IsFinite(level.y) || !float.IsFinite(level.z))
            return;
        // near straight up or down the side the dash is on swings round with every tremble, its own facing says the
        // turn there
        var round = level;
        if (level.x * level.x + level.z * level.z < level.LengthSquared * SteepShare * SteepShare)
            round = _anchorRotation.Inverse * (Slot.GlobalRotation * float3.Backward);
        _turn = round.x * round.x + round.z * round.z > 1e-8f
            ? System.Math.Clamp(MathF.Atan2(-round.x, -round.z), -MaxTurn, MaxTurn) : 0f;
        var inverse = (_anchorRotation * floatQ.AxisAngleRad(float3.Up, _turn) * Leaning(_lean)).Inverse;
        var offset = inverse * (Slot.GlobalPosition - _anchorPosition) * (1f / scale);
        float distance = MathF.Sqrt(offset.x * offset.x + offset.z * offset.z);
        Keep(distance, EngineSettings.DashDistance, v => EngineSettings.DashDistance = v);
        Keep(offset.y, EngineSettings.DashHeight, v => EngineSettings.DashHeight = v);
        _settleOffset = offset;
        _settleTurn = (inverse * Slot.GlobalRotation).Normalized;
        _settleSize = sized ? size : EngineSettings.DashSize;
        _settle = 0f;
    }

    // pitch about the frame's level, roll about its own face never counts
    private bool KeepHeldLean(in floatQ level)
    {
        var facing = level.Inverse * (Slot.GlobalRotation * float3.Backward);
        float held = MathF.Asin(System.Math.Clamp(facing.y / MathF.Max(facing.Length, 1e-6f), -1f, 1f)) * (180f / MathF.PI);
        if (!float.IsFinite(held))
            return false;
        Keep(held, EngineSettings.DashPitch, v => EngineSettings.DashPitch = v);
        return true;
    }

    // by hand, a dash carried well above or below the eyes leans to face them. pitch only so it never ends up
    // crooked, only the hold changes it and head turns never reach it. the carrying pointer calls this straight
    // after placing its holder, a free turn is left to the wrist -xlinka
    internal void LeanWhileCarried(Grabber? by, float delta)
    {
        if (by == null || _grabHandle is not { IsGrabbed: true } handle || !ReferenceEquals(handle.Grabber, by)
            || !IsOpen.Value || OnStand || Freeform.Value || EngineSettings.DashTilt != EngineSettings.DashLean.ByHand
            || !TryGetFocusedViewPose(out var eyes, out _))
            return;
        var person = PanelPlacement.PersonFrame();
        var toDash = person.Inverse * (Slot.GlobalPosition - eyes);
        float flat = MathF.Sqrt(toDash.x * toDash.x + toDash.z * toDash.z);
        if (!(flat > 1e-4f))
            return;
        float up = MathF.Atan2(toDash.y, flat) * (180f / MathF.PI);
        if (!_carrySeen)
        {
            _carrySeen = true;
            _carryLeaning = false;
            _carryFrom = up;
        }
        if (MathF.Abs(up - _carryFrom) >= CarryLeanStart)
            _carryLeaning = true;
        if (!_carryLeaning)
            return;
        float fade = System.Math.Clamp((MathF.Abs(up) - LevelBand) / LevelBand, 0f, 1f);
        float lean = SettingsCatalog.DashPitch.Clamp(up * fade * fade * (3f - 2f * fade));
        var now = Slot.GlobalRotation;
        var wanted = PanelPlacement.YawOf(now) * Leaning(lean);
        Slot.GlobalRotation = floatQ.Slerp(now, wanted, 1f - MathF.Exp(-CarryLeanEase * MathF.Max(delta, 0f))).Normalized;
    }

    // every write saves the store and goes to the account, and a key left at its default stays out of both
    private static void Keep(float value, float kept, Action<float> write)
    {
        if (MathF.Abs(value - kept) > 1e-4f)
            write(value);
    }

    private void ResetFollowAnchor()
    {
        _settle = 1f;
        if (TryGetFocusedViewAnchor(out var headPosition, out var headYaw, out float lean))
        {
            _anchorPosition = _anchorTargetPosition = headPosition;
            _anchorRotation = _anchorTargetRotation = headYaw;
            _lean = _leanTarget = lean;
            _leanFollow = false;
            _anchorValid = true;
            _followActivated = false;
            PlaceRelativeToAnchor(_anchorPosition, _anchorRotation);
            return;
        }
        _anchorValid = false;
        PositionInFrontOfFocusedView();
    }

    // apply tracking-origin movement and user-scale changes immediately
    // smooth only motion inside that origin - xlinka
    private bool StepOrigin(out float3 shift, out floatQ turn, out float grow)
    {
        shift = float3.Zero;
        turn = floatQ.Identity;
        grow = 1f;
        if (!PanelPlacement.TryOriginFrame(out var world, out var root, out var frame, out var position, out var rotation))
            return false;
        // a root out where nothing stands gets rebuilt next frame, carrying the dash out to 1e33 and back leaves it
        // nowhere cos float cancellation eats the lot
        if (frame != null && !UserRoot.CanStand(position, rotation))
            return false;
        float scale = PanelPlacement.UserspaceScale();
        bool headset = Engine.Current?.InputInterface?.IsVRActive == true;
        bool stepped = _originSeen && (!ReferenceEquals(world, _originWorld) || !ReferenceEquals(root, _originRoot)
            || !ReferenceEquals(frame, _originSlot)
            || (!Freeform.Value && FollowViewWhileOpen.Value
                && (position != _originPosition || rotation != _originRotation || scale != _originScale)));
        if (stepped)
        {
            PanelPlacement.FrameShift(_originPosition, _originRotation, position, rotation, out _, out turn);
            // a monitor stands at size one, so going into or out of the headset is no change of size
            if (headset == _originHeadset)
                grow = scale / _originScale;
            shift = position - turn * (_originPosition * grow);
        }
        _originWorld = world;
        _originRoot = root;
        _originSlot = frame;
        _originPosition = position;
        _originRotation = rotation;
        _originScale = scale;
        _originHeadset = headset;
        _originSeen = true;
        return stepped;
    }

    // moves the dash and its follow state into the view's new frame, anchors stay level. a held dash rides the hand,
    // which already moved with the view
    private void CarryWithView(in float3 shift, in floatQ turn, float grow)
    {
        _anchorPosition = shift + turn * (_anchorPosition * grow);
        _anchorTargetPosition = shift + turn * (_anchorTargetPosition * grow);
        _anchorRotation = PanelPlacement.YawOf(turn * _anchorRotation);
        _anchorTargetRotation = PanelPlacement.YawOf(turn * _anchorTargetRotation);
        if (_grabHandle is { IsGrabbed: true })
            return;
        Slot.GlobalPosition = shift + turn * (Slot.GlobalPosition * grow);
        Slot.GlobalRotation = turn * Slot.GlobalRotation;
        if (grow != 1f)
            Slot.LocalScale.Value = Slot.LocalScale.Value * grow;
    }

    // the lens and window shape the pointer plane was last fitted to
    private float _fitFovY;
    private float _fitAspect;

    // lasers cast before this frame's late fit, so a lens that moved at the top of the frame would meet last frame's
    // plane and land the pointer off by tan(new/2)/tan(old/2) from the window middle. the surface asks before every
    // projection, it refits only when the published lens or shape moved since the last fit - xlinka
    internal void MatchDesktopLens()
    {
        if (!IsOpen.Value)
            return;
        var input = Engine.Current?.InputInterface;
        if (input == null || input.VR_Active)
            return;
        if (input.DesktopCameraFovY == _fitFovY && input.DesktopViewportAspect == _fitAspect)
            return;
        PositionDesktopProjection(input);
    }

    private void PositionDesktopProjection(InputInterface? input)
    {
        if (input == null || _displayMesh == null || !input.DesktopCameraPoseValid)
            return;

        // first person = live head, the exact view pose. DesktopCameraPosition trails a frame and jitters like shit
        // walking
        // camera override, third person or free cam, the view isnt the head so use the sampled pose -xlinka
        float3 camPos;
        floatQ camRot;
        if (!input.DesktopCameraHasOverride && TryGetFocusedViewPose(out var headPos, out var headRot))
        {
            camPos = headPos;
            camRot = headRot;
        }
        else
        {
            camPos = input.DesktopCameraPosition;
            camRot = input.DesktopCameraRotation;
        }

        var forward = camRot * new float3(0f, 0f, -1f);
        float distance = MathF.Max(Distance.Value, 0.2f);

        _fitFovY = input.DesktopCameraFovY;
        _fitAspect = input.DesktopViewportAspect;
        float viewportHeight = 2f * distance * MathF.Tan(_fitFovY * (MathF.PI / 180f) * 0.5f);

        // readable face is +Z, the camera looks down -Z so camRot already faces it at the viewer
        // lifted with the picture when a phone keyboard is up, so the pointer ray still hits what's drawn
        Slot.GlobalPosition = camPos + forward * distance + camRot * float3.Up * (viewportHeight * KeyboardLift.Share);
        Slot.GlobalRotation = camRot;

        float exactWidth = DisplayHeight.Value * input.DesktopViewportAspect;
        if (MathF.Abs(_displayMesh.Size.Value.x - exactWidth) > 0.0005f)
            _displayMesh.Size.Value = new float2(exactWidth, DisplayHeight.Value);

        var meshSize = _displayMesh.Size.Value;
        if (meshSize.y <= 0.001f)
            return;

        Slot.LocalScale.Value = float3.One * (viewportHeight / meshSize.y);

        // capture aspect follows the window or content letterboxes inside the surface
        SetAspect(input.DesktopViewportAspect);
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(LocalInstance, this))
            LocalInstance = null;

        var input = Engine.Current?.InputInterface;
        if (input != null)
            input.IsDashboardOpen = false;

        if (_renderRig != null && !_renderRig.IsDestroyed)
        {
            _renderRig.Destroy();
        }
        _renderRig = null;
        base.OnDestroy();
    }

    public void Open()
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        bool wasOpen = IsOpen.Value;
        IsOpen.Value = true;
        SetDashboardOpenFlag(true);
        EnsureBuilt();
        ApplyMode();
        ApplyOpenState();
        var input = Engine.Current?.InputInterface;
        if (OnStand)
        {
            var hand = OpeningHand(input!);
            _stand!.Open(hand);
            if (!wasOpen)
            {
                Haptics.Pulse(_stand.Hand != Chirality.None ? _stand.Hand : hand, TouchHaptics.Light);
                _openMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
            return;
        }
        // placed fresh in front of the view, so movement while the dash was closed isn't carried
        _originSeen = false;
        StepOrigin(out _, out _, out _);
        if (input?.VR_Active == true)
        {
            // straight ahead again at the distance and height it was last put at. a turn to the side lasts while it
            // is up -xlinka
            if (!wasOpen)
                _turn = 0f;
            ResetFollowAnchor();
            if (!wasOpen)
                Haptics.Pulse(OpeningHand(input), TouchHaptics.Light);
        }
        else
        {
            PositionInFrontOfFocusedView();
        }
        if (!wasOpen)
            _openMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    // the hand that has the menu button down, None for both, neither or an open nobody pressed for
    private static Chirality OpeningHand(InputInterface input)
    {
        var toggle = input.Actions?.Menu.ToggleDashboard;
        bool left = toggle != null && input.Actions!.HandHolds(toggle, Chirality.Left);
        bool right = toggle != null && input.Actions!.HandHolds(toggle, Chirality.Right);
        if (left == right)
            return Chirality.None;
        return left ? Chirality.Left : Chirality.Right;
    }

    public void Close()
    {
        IsOpen.Value = false;
        SetDashboardOpenFlag(false);
        // an unanswered dialog gets dropped on close, and the capture has to redraw without it or it flashes up next time
        bool asked = _dashboard?.CloseDialog() == true;
        Stand?.Close();
        if (!OnStand && (asked || _dashboard is { Simple: true }))
        {
            if (_parkIn == 0)
                World?.RunInUpdates(1, StepParking);
            _parkIn = ParkFrames;
        }
        ApplyOpenState();
        _dashboard?.FlushLayout();
        // the quick menu is where the dash opens next time, app windows wait minimised with what they had
        if (_dashboard is { Simple: true } dash)
        {
            dash.Workspace?.MinimizeAll();
            dash.Quick?.Reset();
        }
    }

    // frames the rig keeps running after close. the simple menu goes back to its first page and that has to be laid out and
    // captured, or the next open flashes the bloody old page for a frame or two - xlinka
    private const int ParkFrames = 12;
    private int _parkIn;

    private void StepParking()
    {
        if (IsDestroyed || IsOpen.Value || _parkIn <= 0)
        {
            _parkIn = 0;
            return;
        }
        var canvas = _canvasSlot?.GetComponent<Canvas>();
        if (canvas != null && canvas.ConsumeRenderRequested())
        {
            FrameLayout(canvas);
            _renderTexture?.Asset?.RequestRender();
        }
        if (--_parkIn > 0)
            World?.RunInUpdates(1, StepParking);
        else
            ApplyOpenState();
    }

    private static void SetDashboardOpenFlag(bool value)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null)
            input.IsDashboardOpen = value;
    }

    public void Toggle()
    {
        if (IsOpen.Value) Close();
        else Open();
    }

    // freeform places the panel and leaves it, locked keeps it pinned in front of the view, VR only
    public void SetFreeform(bool value) => Freeform.Value = value;

    public void ToggleFreeform() => Freeform.Value = !Freeform.Value;

    public void SetAspect(float aspect)
    {
        if (aspect <= 0.1f) return;
        // a phone lays the same design out on fewer units so each one is bigger on its small screen, it fills the
        // screen exactly so it steps finer. anywhere else compact is 1 and this is the design box - xlinka
        var input = Engine.Current?.InputInterface;
        float compact = HandheldScreen.Compact(input, DesignWidth, DesignHeight, size: SettledUiSize(input));
        int designW = DesignWidth;
        int designH = DesignHeight;
        int step = 64;
        if (compact != 1f)
        {
            designW = (int)MathF.Round(DesignWidth * compact);
            designH = (int)MathF.Round(DesignHeight * compact);
            if (compact < 1f)
                step = 16;
        }
        // quantized so near-16:9 windows hit the design size and resize jitter can't trigger full canvas rebuilds
        int w = designW;
        int h = designH;
        if (aspect >= (float)DesignWidth / DesignHeight)
            w = System.Math.Clamp((int)System.MathF.Round(designH * aspect / step) * step, designW, MaxCaptureSide);
        else
            h = System.Math.Clamp((int)System.MathF.Round(designW / aspect / step) * step, designH, MaxCaptureSide);
        var capture = CaptureSize(input, w, h, compact < 1f);
        // a thumb covers more than a cursor, a near miss on a phone still lands on the control it was meant for. set
        // before the size check, a display size change can move the density and leave the canvas as it was
        float touch = HandheldScreen.TouchTargetMm * HandheldScreen.UnitsPerMillimetre(input, h);
        if (_canvasSlot?.GetComponent<Canvas>() is { } canvas && canvas.TouchTarget != touch)
            canvas.TouchTarget = touch;
        if (w == _captureWidth && h == _captureHeight && capture == _capturePixels) return;

        bool sameLayout = w == _captureWidth && h == _captureHeight;
        _captureWidth = w;
        _captureHeight = h;
        _capturePixels = capture;
        _captureOnPhone = compact < 1f;
        if (_dashboard != null) _dashboard.Size.Value = new float2(w, h);
        // only the resolution changed, no relayout so no redraw comes by itself either
        if (sameLayout && _renderTexture != null)
        {
            _renderTexture.Size.Value = capture;
            _renderTexture.ApplyNow();
        }
        if (_displayMesh != null)
            _displayMesh.Size.Value = new float2(DisplayHeight.Value * ((float)w / h), DisplayHeight.Value);
    }

    // the canvas takes a few frames to lay out at a new size. frame it at that size straight away and the old layout loses its
    // sides or gets bare bands on every bloody step of a window drag, so the frame follows the layout that is really
    // drawn and the picture just stretches a few percent till then - xlinka
    private bool _captureOnPhone;

    private void FrameLayout(Canvas canvas)
    {
        if (_renderTexture == null)
            return;
        int w = (int)MathF.Round(canvas.DrawnSize.x), h = (int)MathF.Round(canvas.DrawnSize.y);
        if (w <= 0 || h <= 0)
            return;
        var pixels = w == _captureWidth && h == _captureHeight ? _capturePixels
            : CaptureSize(Engine.Current?.InputInterface, w, h, _captureOnPhone);
        float framed = h * CanvasScale;
        if (_renderTexture.Size.Value == pixels && _renderTexture.OrthographicSize.Value == framed)
            return;
        _renderTexture.Size.Value = pixels;
        _renderTexture.OrthographicSize.Value = framed;
        _renderTexture.ApplyNow();
    }

    // the UI size row sits on the dash it sizes, so a new size waits for the press to let go, or the dash would move
    // the slider out from under the drag - xlinka
    private float _uiSize = float.NaN;

    private float SettledUiSize(InputInterface? input)
    {
        float wanted = EngineSettings.UiSize;
        if (wanted != _uiSize && (float.IsNaN(_uiSize) || input?.Mouse?.LeftButton.Held != true))
            _uiSize = wanted;
        return _uiSize;
    }

    // the supersampled capture, on a phone at least a pixel for every screen pixel it is stretched over
    private int2 _capturePixels;

    private static int2 CaptureSize(InputInterface? input, int w, int h, bool phone)
    {
        float scale = SupersampleScale;
        if (phone && input != null && input.Display.Known && w > 0 && h > 0)
            scale = System.Math.Clamp(MathF.Max(input.Display.Window.x / (float)w, input.Display.Window.y / (float)h), scale, 4f);
        return scale == SupersampleScale ? new int2(w * SupersampleScale, h * SupersampleScale)
            : new int2((int)MathF.Ceiling(w * scale), (int)MathF.Ceiling(h * scale));
    }

    public bool FeedAxis(float2 axis)
    {
        var canvas = OnStand ? _dashboard?.FaceCanvas : _canvasSlot?.GetComponent<Canvas>();
        if (canvas == null) return false;
        // dash hover runs under a VR* source, the laser, and a fixed (Desktop,0) feed never matches it so the wheel
        // goes to whichever pointer is over the canvas -xlinka
        return canvas.ProcessAxisAnyPointer(in axis);
    }

    public DashboardScreen? KeyScreen
    {
        get
        {
            if (DashWindowPanel.TakesKeys)
                return DashWindowPanel.KeyFocus!.Screen;
            return IsOpen.Value ? _dashboard?.CurrentScreen : null;
        }
    }

    // a popped-out app's field takes keys even with the dash closed
    public bool PanelTakesKeys => DashWindowPanel.TakesKeys;

    public bool CurrentScreenTakesKeys => KeyScreen is IDashboardKeyInput;

    public bool FeedSearchChar(char c)
    {
        return KeyScreen is IDashboardKeyInput k && k.ConsumeChar(c);
    }

    public bool FeedSearchBackspace()
    {
        return KeyScreen is IDashboardKeyInput k && k.ConsumeBackspace();
    }

    public bool FeedEnter()
    {
        return KeyScreen is IDashboardKeyInput k && k.ConsumeEnter();
    }

    public bool FeedEscape()
    {
        if (KeyScreen is IDashboardKeyInput k && k.ConsumeEscape())
            return true;
        if (!IsOpen.Value || PanelTakesKeys || _dashboard == null)
            return false;
        return _dashboard.CloseDialog() || _dashboard is { Simple: true, Quick: { } menu } && menu.StepBack();
    }

    public bool FeedKey(DashboardKey key)
    {
        if (KeyScreen is IDashboardKeyInput k && k.ConsumeKey(key))
            return true;
        if (key == DashboardKey.DeleteWord)
            return FeedSearchBackspace();
        if (key == DashboardKey.Copy && KeyScreen is IDashboardKeyInput { HasFieldFocus: true, CopyText: { } copied })
        {
            Engine.Current?.InputInterface?.ClipboardText?.SetText(copied);
            return true;
        }
        // dash fields have no paste so the clipboard gets fed in as typing through the key path, the sign-in box took
        // neither Ctrl+V nor the Paste key
        // first line only so a copied password with a trailing line break isnt cut or submitted -xlinka
        if (key == DashboardKey.Paste && KeyScreen is IDashboardKeyInput { HasFieldFocus: true } field)
        {
            string text = Lumora.Core.Engine.Current?.InputInterface?.ClipboardText?.GetText() ?? string.Empty;
            int lineEnd = text.IndexOfAny(new[] { '\r', '\n' });
            if (lineEnd >= 0)
                text = text.Substring(0, lineEnd);
            foreach (char c in text)
            {
                if (!char.IsControl(c))
                    field.ConsumeChar(c);
            }
            return true;
        }
        return false;
    }

    public void ReleaseFieldFocus()
    {
        if (KeyScreen is IDashboardKeyInput k)
            k.ReleaseFieldFocus();
    }

    public void ClearSearch()
    {
        if (_dashboard?.CurrentScreen is FileBrowserScreen fb)
            fb.SetSearch(string.Empty);
    }

    // reach = beam distance to the surface, metres
    public void UpdateVrPointer(InteractionBeam laser, int pointerId, float2 normalized, bool pressed, float reach = 0f)
    {
        UpdateSurfacePointer(VrSource(laser), pointerId, normalized, pressed, reach);
    }

    // fingertip on the surface, uses Touch source ids
    public void UpdateTouchPointer(int pointerId, float2 normalized, bool pressed)
    {
        UpdateSurfacePointer(UIInteractionSource.Touch, pointerId, normalized, pressed, 0f);
    }

    public void ClearTouchPointer(int pointerId)
    {
        _canvasSlot?.GetComponent<Canvas>()?.ClearPointer(UIInteractionSource.Touch, pointerId, World?.LocalUser);
    }

    private void UpdateSurfacePointer(UIInteractionSource source, int pointerId, float2 normalized, bool pressed, float reach)
    {
        if (_canvasSlot == null) return;
        var canvas = _canvasSlot.GetComponent<Canvas>();
        if (canvas == null) return;

        float lx = (normalized.x - 0.5f) * _captureWidth;
        float ly = (0.5f - normalized.y) * _captureHeight;
        var worldPoint = _canvasSlot.LocalPointToGlobal(new float3(lx, ly, 0f));
        var forward = _canvasSlot.Forward;
        canvas.UpdatePointer(source, pointerId, worldPoint + forward * RigReach(reach), -forward, pressed, World?.LocalUser);
    }

    // reach as the same angle at the rig, hover hold and drag slop are angles at the pointers distance
    // rig scale differs from the surface so a fixed reach gives a fixed pixel count at any reach
    private float RigReach(float reach)
    {
        var surface = SurfaceSlot;
        if (reach <= 0f || !float.IsFinite(reach) || surface == null || _canvasSlot == null || _displayMesh == null || _captureHeight <= 0)
            return DefaultRigReach;
        float surfaceUnit = _displayMesh.Size.Value.y / _captureHeight * MathF.Abs(surface.GlobalScale.y);
        float rigUnit = MathF.Abs(_canvasSlot.GlobalScale.y);
        if (surfaceUnit <= 1e-9f || rigUnit <= 1e-9f)
            return DefaultRigReach;
        return MathF.Max(MinRigReach, reach * rigUnit / surfaceUnit);
    }

    public IGrabbable? TryGrabVrPointer(InteractionBeam laser, int pointerId)
        => _canvasSlot?.GetComponent<Canvas>()?.TryGrab(VrSource(laser), pointerId);

    public string? HoveredTip(InteractionBeam laser)
        => _canvasSlot?.GetComponent<Canvas>()?.HoveredTip(VrSource(laser), laser.PointerId);

    public bool TryReceiveVrPointer(InteractionBeam laser, int pointerId, IReadOnlyList<IGrabbable> items)
        => _canvasSlot?.GetComponent<Canvas>()?.TryReceive(items, VrSource(laser), pointerId) == true;

    // canvas point to surface pose, plus the world size of one canvas pixel there
    // inverse of the portal's u/v mapping taken flat, the curved VR surface is close enough for posing a widget just
    // lifted off it -xlinka
    public bool TryCanvasToSurface(in float2 canvasPoint, out float3 position, out floatQ rotation, out float metersPerPixel)
    {
        if (OnStand)
            return _stand!.TryPointOn(canvasPoint, out position, out rotation, out metersPerPixel);
        position = default;
        rotation = floatQ.Identity;
        metersPerPixel = 0f;
        var surface = SurfaceSlot;
        if (surface == null || _displayMesh == null || _displayMesh.IsDestroyed)
            return false;
        var size = _displayMesh.Size.Value;
        position = surface.LocalPointToGlobal(new float3(
            canvasPoint.x / _captureWidth * size.x,
            canvasPoint.y / _captureHeight * size.y,
            0f));
        rotation = surface.GlobalRotation;
        metersPerPixel = size.y / _captureHeight * surface.GlobalScale.y;
        return true;
    }

    public void ClearVrPointer(InteractionBeam laser, int pointerId)
    {
        var canvas = _canvasSlot?.GetComponent<Canvas>();
        canvas?.ClearPointer(VrSource(laser), pointerId, World?.LocalUser);
    }

    public bool ProcessVrAxis(InteractionBeam laser, int pointerId, float2 axis)
        => _canvasSlot?.GetComponent<Canvas>()?.HandleScroll(VrSource(laser), pointerId, axis) == true;

    public ScrollRect? ScrollUnderVrPointer(InteractionBeam laser, int pointerId)
        => _canvasSlot?.GetComponent<Canvas>()?.ScrollUnder(VrSource(laser), pointerId);

    // the stick belongs to the dash while a beam is on something of it that scrolls, same as the simple menu's
    // QuickStand.ScrollsUnder, or scrolling a list walks you off too - xlinka
    internal bool ScrollsUnder(InteractionBeam beam)
        => beam.CurrentPointerTarget is DashSurfacePortal portal && ReferenceEquals(portal.Slot, _surfaceSlot)
            && ScrollUnderVrPointer(beam, beam.PointerId) is { IsDestroyed: false } scroll
            && (scroll.ScrollRange.y > 1f || scroll.ScrollRange.x > 1f);

    private static UIInteractionSource VrSource(InteractionBeam laser)
    {
        return laser?.ControllerSide.Value == Chirality.Left
            ? UIInteractionSource.VRLeft
            : UIInteractionSource.VRRight;
    }

    private void EnsureBuilt()
    {
        EnsureFont();
        BuildRenderRig();
        BuildDisplaySurface();
        BuildDefaultScreens();
        EnsureGrabHandle();
    }

    // grab reparents this slot to the hand with surface + portal riding along, release restores it and OnLetGo takes
    // the
    // new place
    // second hand stretches it, the userspace pointer clamps to the dashs sizes. OnCommonUpdate gates AllowGrab to open+VR
    private void EnsureGrabHandle()
    {
        if (_grabHandle != null && !_grabHandle.IsDestroyed)
            return;
        _grabHandle = Slot.GetComponent<Grabbable>() ?? Slot.AttachComponent<Grabbable>();
        _grabHandle.AllowGrab.Value = false;
        _grabHandle.Scalable.Value = true;
        _grabHandle.Droppable.Value = false;
        _grabHandle.InteractionPriority.Value = -1;
        _grabHandle.OnLocalReleased += OnLetGo;
    }

    // Fira Code stays as fallback, missing font degrades to monospace and saves pointing at it keep rendering
    private static readonly Uri DefaultFontUri = DashTheme.FontRegular;
    private static readonly Uri FallbackFontUri = DashTheme.FontMono;

    private void EnsureFont()
    {
        // SyncRef.Target rejects a cross-world FontProvider so every import dialog makes its own provider from this
        // URL - xlinka
        ImportPanel.DefaultFontUrl ??= DefaultFontUri;

        if (Font.Target == null)
        {
            _fontProvider = EnsureFontProvider(_fontProvider, "UIFont", DefaultFontUri);
            Font.Target = _fontProvider;
        }
        if (FontSemibold.Target == null)
        {
            _fontProviderSemibold = EnsureFontProvider(_fontProviderSemibold, "UIFontSemibold", DashTheme.FontSemibold);
            FontSemibold.Target = _fontProviderSemibold;
        }
        if (FontBold.Target == null)
        {
            _fontProviderBold = EnsureFontProvider(_fontProviderBold, "UIFontBold", DashTheme.FontBold);
            FontBold.Target = _fontProviderBold;
        }
        if (FontMono.Target == null)
        {
            _fontProviderMono = EnsureFontProvider(_fontProviderMono, "UIFontMono", DashTheme.FontMono);
            FontMono.Target = _fontProviderMono;
        }
    }

    private FontProvider EnsureFontProvider(FontProvider? existing, string slotName, Uri url)
    {
        existing ??= Slot.FindChild(slotName, recursive: false)?.GetComponent<FontProvider>();
        if (existing != null && !existing.IsDestroyed)
            return existing;

        var provider = Slot.AddSlot(slotName).AttachComponent<FontProvider>();
        provider.URL.Value = url;
        provider.FallbackURLs.Add(FallbackFontUri);
        return provider;
    }

    private void BuildRenderRig()
    {
        if (_renderRig != null && !_renderRig.IsDestroyed) return;

        var parent = Slot.Parent ?? World.RootSlot;
        _renderRig = parent.AddSlot("DashRenderRig");
        _renderRig.Persistent.Value = false;
        _renderRig.GlobalPosition = RigWorldPosition;
        _renderRig.GlobalRotation = floatQ.Identity;

        var layerOverride = _renderRig.AttachComponent<RenderLayerOverride>();
        layerOverride.Layer.Value = RenderLayerOverride.HiddenLayer;

        _canvasSlot = _renderRig.AddSlot("DashCanvas");
        _canvasSlot.LocalScale.Value = float3.One * CanvasScale;

        _dashboard = _canvasSlot.AttachComponent<Dashboard>();
        _dashboard.Size.Value = new float2(_captureWidth, _captureHeight);
        _dashboard.Font.Target = Font.Target;
        _dashboard.FontSemibold.Target = FontSemibold.Target;
        _dashboard.FontBold.Target = FontBold.Target;
        _dashboard.FontMono.Target = FontMono.Target;

        _renderTexture = _renderRig.AttachComponent<RenderTextureProvider>();
        _capturePixels = new int2(_captureWidth * SupersampleScale, _captureHeight * SupersampleScale);
        _renderTexture.Size.Value = _capturePixels;
        // transparent clear, the UI blends over nothing and comes out premultiplied by its coverage which the
        // surface and desktop composites expect. as straight alpha it looks ghostly as fuck
        _renderTexture.ClearColor.Value = color.Transparent;
        _renderTexture.CullMask.Value = RenderLayerOverride.HiddenLayer;
        _renderTexture.OrthographicSize.Value = _captureHeight * CanvasScale;
        _renderTexture.CameraPosition.Value = RigWorldPosition + new float3(0f, 0f, CaptureDistance);
        _renderTexture.CameraRotation.Value = floatQ.Identity;
    }

    private void BuildDisplaySurface()
    {
        if (_built) return;
        if (_renderTexture == null) return;
        _built = true;

        float aspect = (float)_captureWidth / _captureHeight;
        float height = DisplayHeight.Value;

        _surfaceSlot = Slot.AddSlot("Surface");
        _surfaceSlot.ActiveSelf.Value = false;

        _displayMesh = _surfaceSlot.AttachComponent<CurvedPlaneMesh>();
        _displayMesh.Size.Value = new float2(height * aspect, height);
        _displayMesh.Curvature.Value = 0.5f;
        _displayMesh.Segments.Value = 24;

        // past the depth buffer so the dash stays over session-world geometry
        // the capture is drawn unlit in its own pass so room light never touches the dash, the room only shows
        // blurred and darkened behind the glass -xlinka
        _displayMaterial = DashGlass.AttachComposite(_surfaceSlot, _renderTexture, UserspaceRenderBands.SurfaceQueue);

        var renderer = _surfaceSlot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _displayMesh;
        renderer.Material.Target = _displayMaterial;
        renderer.SortingOrder.Value = DashSurfaceSortingOrder;
        _displayRenderer = renderer;
        ApplyDisplayVisibility();

        _surfaceSlot.AttachComponent<DashSurfacePortal>();
    }

    // only the renderer stops, DashSurfacePortal projects the laser onto this slots z=0 plane and divides by this
    // meshs Size so pose and size have to stay live or the cursor just dies -xlinka
    // drawn flat over the whole window, above every panel in the view however near it is
    public bool DrawnOverView => _externalDisplay;

    public void SetExternalDisplay(bool external)
    {
        if (_externalDisplay == external)
            return;
        _externalDisplay = external;
        ApplyDisplayVisibility();
    }

    private void ApplyDisplayVisibility()
    {
        if (_displayRenderer == null || _displayRenderer.IsDestroyed)
            return;
        bool draw = !_externalDisplay;
        if (_displayRenderer.Enabled.Value != draw)
            _displayRenderer.Enabled.Value = draw;
    }

    private void BuildDefaultScreens()
    {
        if (_defaultScreensBuilt || _dashboard == null) return;
        _defaultScreensBuilt = true;

        var dash = _dashboard!;
        // each app in its own ActionColour, the dock and its window title wear the same one
        var home = dash.AddScreen<HomeScreen>("Home", new color(0.94f, 0.81f, 0f, 1f));
        dash.AddScreen<WorldsScreen>("Dash.Screen.Worlds".AsLocale("Worlds").Resolve(), ActionColour.Of(ActionColour.Worlds), icon: "worlds");
        dash.AddScreen<GroupsScreen>("Dash.Screen.Groups".AsLocale("Groups").Resolve(), ActionColour.Of(ActionColour.Groups), icon: "groups");
        dash.AddScreen<PeopleScreen>("Dash.Screen.Friends".AsLocale("Friends").Resolve(), ActionColour.Of(ActionColour.Friends), icon: "friends");
        // opened from Edit profile on your own page, not the dock
        dash.AddScreen<ProfileScreen>(PeopleLocale.EditProfile.Resolve(), ActionColour.Of(ActionColour.Profile), showInNav: false, icon: "pencil");
        dash.AddScreen<InventoryScreen>("Dash.Screen.Inventory".AsLocale("Inventory").Resolve(), ActionColour.Of(ActionColour.Inventory),
            icon: "inventory");
        dash.AddScreen<MarketScreen>(MarketLocale.Title.Resolve(), ActionColour.Of(ActionColour.Market), icon: "market");
        dash.AddScreen<SessionScreen>("Dash.Screen.Session".AsLocale("Session").Resolve(), ActionColour.Of(ActionColour.Session), icon: "session");
        // only where the desktop can be reached, so not under Wine and not without a display server -xlinka
        if (Lumora.Core.Desktop.DesktopPlatform.IsSupported)
            dash.AddScreen<DesktopScreen>("Dash.Screen.Desktop".AsLocale("Desktop").Resolve(), ActionColour.Of(ActionColour.Desktop),
                icon: "desktop", dockGroup: 1);
        dash.AddScreen<FileBrowserScreen>("Dash.Screen.Files".AsLocale("Files").Resolve(), ActionColour.Of(ActionColour.Files),
            icon: "files", dockGroup: 1);
        dash.AddScreen<SettingsScreen>("Dash.Screen.Settings".AsLocale("Settings").Resolve(), ActionColour.Of(ActionColour.Settings),
            icon: "settings", dockGroup: 1);
        // opened from the workspace Debug card, not the dock
        dash.AddScreen<DebugScreen>("Dash.Screen.Debug".AsLocale("Debug").Resolve(), ActionColour.Of(ActionColour.Debug),
            showInNav: false, icon: "debug");
        // opened from the feedback rows in settings and the prompt after an unclean close, not the dock
        dash.AddScreen<FeedbackScreen>(FeedbackLocale.Section.Resolve(), ActionColour.Of(ActionColour.Bug), showInNav: false, icon: "chat");
        dash.AddScreen<ExitScreen>("Dash.Screen.Exit".AsLocale("Exit").Resolve(), ActionColour.Destroy, icon: "exit", dockGroup: 2);

        // app windows and detached panels are per-run, start on Home with all apps closed even with an old saved
        // workspace. home widget positions persist
        dash.RestoreLayout(persist: false);
        home.RestoreDesk(persist: true);
        dash.ShowModeButton();
        ApplyMode();
    }

    // which dash this person picked follows the account, so a change from any machine or page lands here next frame
    private void ApplyMode()
    {
        if (_dashboard == null)
            return;
        bool simple = EngineSettings.UiMode == EngineSettings.InterfaceMode.Simple;
        bool stands = simple && Engine.Current?.InputInterface?.VR_Active == true;
        if (!stands && OnStand)
            LeaveStand();
        _dashboard.SetSimple(simple);
        DashGlass.SetPlain(_displayMaterial, _dashboard.Simple);
        if (stands && !OnStand && _stand is { IsDestroyed: false })
            TakeStand();
    }

    internal void FollowMode()
    {
        if (IsOpen.Value || _dashboard == null)
            return;
        bool simple = EngineSettings.UiMode == EngineSettings.InterfaceMode.Simple;
        if (simple != _dashboard.Simple || (simple && Engine.Current?.InputInterface?.VR_Active == true) != OnStand)
            ApplyMode();
    }

    // headset on, or Simple picked in one. an open menu stays open and goes on with the page it was on
    private void TakeStand()
    {
        if (_grabHandle is { IsGrabbed: true, Grabber: { } grabber })
            grabber.Release(_grabHandle);
        _stand!.Take(_dashboard!);
        ApplyOpenState();
        if (IsOpen.Value)
            _stand.Open(Chirality.None);
    }

    private void LeaveStand()
    {
        _stand!.GiveBack();
        // the dash stood nowhere meanwhile, so it opens like new
        _originSeen = false;
        _anchorValid = false;
        _turn = 0f;
        _settle = 1f;
        ApplyOpenState();
        if (!IsOpen.Value)
            return;
        _wasOpen = false;
        if (Engine.Current?.InputInterface?.VR_Active == true)
            ResetFollowAnchor();
    }

    private void ApplyOpenState()
    {
        bool open = IsOpen.Value;
        Slot.ActiveSelf.Value = open;

        // rig lives beside this slot so closing the dash doesnt park it, deactivate it and pause the viewport
        // or a closed dash keeps rendering at full resolution for fuck all. stays on during startup warm-up
        bool runRig = open || !_rigWarmed || _parkIn > 0;
        if (_renderRig != null && !_renderRig.IsDestroyed)
            _renderRig.ActiveSelf.Value = runRig;
        // the dialogs behind every prompt live on the rig and have to keep ticking while the menu stands elsewhere, only
        // the picture stops - xlinka
        _renderTexture?.Asset?.SetRenderEnabled(runRig && !(open && OnStand));
    }

    private void PositionInFrontOfFocusedView()
    {
        if (!TryGetFocusedViewPose(out var headPosition, out var headRotation))
        {
            Slot.LocalPosition.Value = new float3(0f, 1.45f, -Distance.Value);
            Slot.LocalRotation.Value = floatQ.Identity;
            Slot.LocalScale.Value = float3.One;
            return;
        }

        // view forward is -Z which is float3.Backward. yes really, Forward is (0,0,+1) and puts the dash behind the
        // head -xlinka
        // headset dash goes at the users saved place and size in their metres. desktop gets fitted to the window right after
        if (Engine.Current?.InputInterface?.VR_Active == true)
        {
            float scale = PanelPlacement.UserspaceScale();
            var offset = new float3(0f, EngineSettings.DashHeight, -EngineSettings.DashDistance);
            Slot.GlobalPosition = headPosition + headRotation * (offset * scale);
            Slot.GlobalRotation = headRotation;
            Slot.LocalScale.Value = float3.One * (EngineSettings.DashSize * scale);
            return;
        }
        var localOffset = float3.Backward * Distance.Value + float3.Down * VerticalOffset.Value;
        Slot.GlobalPosition = headPosition + headRotation * localOffset;
        Slot.GlobalRotation = headRotation;
        Slot.LocalScale.Value = float3.One;
    }

    private static bool TryGetFocusedViewPose(out float3 headPosition, out floatQ headRotation)
    {
        var root = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        if (root?.HeadSlot != null)
        {
            headPosition = root.HeadPosition;
            headRotation = root.HeadRotation;
            return true;
        }

        headPosition = new float3(0f, 1.6f, 0f);
        headRotation = floatQ.Identity;
        return false;
    }

    private static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }
}
