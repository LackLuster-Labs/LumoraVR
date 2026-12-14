// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components;

// request feeds on the User record rather than its protected body root
// only the owner writes streams and shared names deduplicate simultaneous requests - xlinka
public sealed class UserControllerFeed : UserComponent
{
    private const int TriggerAxis = 0, GripAxis = 1, GripForceAxis = 2, StickXAxis = 3, StickYAxis = 4, PadXAxis = 5, PadYAxis = 6, BatteryAxis = 7, AxisCount = 8;

    // the flags stream keeps this group out of StreamInterest's thinning, a graph reads these and distance means nothing
    private const string StreamGroupName = "Controller";

    // what a lost sample heals in, about four a second at the default tick. a change goes at once
    private const uint KeepAliveTicks = 16;
    private const double MoveSpacing = 1.0 / 30.0;
    private const float MoveStep = 1f / 256f;
    private const double ProfileSpacing = 1.0;
    private const double LookSpacing = 0.25;

    // twelve bits over -1 to 1 have no step at zero, the nearest is a quarter of a thousandth off
    private const float RestAxis = 0.0004f;

    public readonly Sync<bool> Right = new();
    public readonly Sync<string> Profile = new();

    private static readonly Predicate<UserComponent> IsLeft = c => c is UserControllerFeed { IsDestroyed: false } feed && !feed.Right.Value;
    private static readonly Predicate<UserComponent> IsRight = c => c is UserControllerFeed { IsDestroyed: false } feed && feed.Right.Value;

    private FloatArrayValueStream? _axes;
    private UShortValueStream? _flags;
    // the extra buttons go in a separate stream, a feed from a build without it reads them as never pressed
    // - xlinka
    private UShortValueStream? _extra;
    private ControllerSample _sent = ControllerSample.Rest;
    private double _nextMove;
    private double _nextProfile;
    private double _nextLook;
    private double _nextExtraLook;

    private string AxesName => Right.Value ? "Controller.Right.Axes" : "Controller.Left.Axes";
    private string FlagsName => Right.Value ? "Controller.Right.Flags" : "Controller.Left.Flags";
    private string ExtraName => Right.Value ? "Controller.Right.Extra" : "Controller.Left.Extra";

    public static UserControllerFeed? Find(User user, bool right)
        => user.GetComponent(right ? IsRight : IsLeft) as UserControllerFeed;

    public static UserControllerFeed For(User user, bool right) => Find(user, right) ?? Ask(user, right);

    private static UserControllerFeed Ask(User user, bool right)
    {
        var feed = user.AttachComponent<UserControllerFeed>();
        feed.Right.Value = right;
        return feed;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Profile.MarkOwnUserOnly();
    }

    public override void OnStart()
    {
        base.OnStart();
        // a guest hears nothing else about a user who left
        World.UserRemoved += OnUserRemoved;
        if (World.IsAuthority && !ReferenceEquals(Find(User, Right.Value), this))
            World.RunSynchronously(DropSecond);
    }

    public override void OnDestroy()
    {
        World.UserRemoved -= OnUserRemoved;
        base.OnDestroy();
    }

    private void DropSecond()
    {
        if (IsDestroyed)
            return;
        using (World.DataModelPermissions?.EnterSystemBypass())
            Destroy(sendDestroyingEvent: false);
    }

    private void OnUserRemoved(User user)
    {
        if (ReferenceEquals(user, User) && !IsDestroyed)
            PrepareDestruction();
    }

    public override void OnCommonUpdate()
    {
        if (!ReferenceEquals(World.LocalUser, User) || !ReferenceEquals(Find(User, Right.Value), this))
            return;

        // an unfocused world, or a headset off or in the runtimes menu, sends rest with nothing held
        var input = Engine.Current?.InputInterface;
        var now = input is { IsHeadsetFocused: true } ? ControllerSample.Of(World, Right.Value) : ControllerSample.Rest;
        // never there, nothing to send. a desktop user asked about costs no streams
        if (_axes == null && !now.Has(ControllerSample.Present))
            return;

        Open();
        Write(now, input);
    }

    private void Open()
    {
        _axes ??= User.GetStreamOrAdd<FloatArrayValueStream>(AxesName, s =>
        {
            s.Count = AxisCount;
            s.Encoding = ValueEncoding.Quantized;
            s.FullFrameBits = 12;
            s.FullFrameMin = -1f;
            s.FullFrameMax = 1f;
            s.SetUpdatePeriod(KeepAliveTicks, 0);
            s.Group = StreamGroupName;
        });
        _flags ??= User.GetStreamOrAdd<UShortValueStream>(FlagsName, s =>
        {
            s.SetUpdatePeriod(KeepAliveTicks, 0);
            s.Group = StreamGroupName;
        });
        _extra ??= User.GetStreamOrAdd<UShortValueStream>(ExtraName, s =>
        {
            s.SetUpdatePeriod(KeepAliveTicks, 0);
            s.Group = StreamGroupName;
        });
    }

    private void Write(in ControllerSample now, InputInterface? input)
    {
        var axes = _axes!;
        axes[TriggerAxis] = now.Trigger;
        axes[GripAxis] = now.Grip;
        axes[GripForceAxis] = now.GripForce;
        axes[StickXAxis] = now.Stick.x;
        axes[StickYAxis] = now.Stick.y;
        axes[PadXAxis] = now.Touchpad.x;
        axes[PadYAxis] = now.Touchpad.y;
        axes[BatteryAxis] = now.Battery;
        _flags!.Value = now.Flags;
        _extra!.Value = now.Extra;

        double time = World.Time.TotalTime;
        if (now.Flags != _sent.Flags || now.Extra != _sent.Extra || (time >= _nextMove && Moved(now, _sent)))
        {
            axes.ForceUpdate();
            _flags.ForceUpdate();
            _extra.ForceUpdate();
            _sent = now;
            _nextMove = time + MoveSpacing;
        }

        if (now.Has(ControllerSample.Present) && time >= _nextProfile)
        {
            _nextProfile = time + ProfileSpacing;
            string profile = ControllerSample.ProfileOf(input, Right.Value);
            if (Profile.Value != profile)
                Profile.Value = profile;
        }
    }

    private static bool Moved(in ControllerSample a, in ControllerSample b)
        => Far(a.Trigger, b.Trigger) || Far(a.Grip, b.Grip) || Far(a.GripForce, b.GripForce)
            || Far(a.Stick.x, b.Stick.x) || Far(a.Stick.y, b.Stick.y)
            || Far(a.Touchpad.x, b.Touchpad.x) || Far(a.Touchpad.y, b.Touchpad.y) || Far(a.Battery, b.Battery);

    private static bool Far(float a, float b) => System.Math.Abs(a - b) >= MoveStep;

    // last sample from the owner's machine for this hand, Rest until the first one
    public ControllerSample Sample
    {
        get
        {
            if (!HasStreams() || (_flags!.Value & ControllerSample.Present) == 0)
                return ControllerSample.Rest;
            var axes = _axes!;
            return new ControllerSample
            {
                Trigger = Axis(axes, TriggerAxis),
                Grip = Axis(axes, GripAxis),
                GripForce = Axis(axes, GripForceAxis),
                Stick = new Math.float2(Axis(axes, StickXAxis), Axis(axes, StickYAxis)),
                Touchpad = new Math.float2(Axis(axes, PadXAxis), Axis(axes, PadYAxis)),
                Battery = axes.Count > BatteryAxis ? axes[BatteryAxis] : -1f,
                Flags = _flags.Value,
                Extra = ExtraValue(),
            };
        }
    }

    private ushort ExtraValue()
    {
        if (_extra is { IsDestroyed: false } extra)
            return extra.Value;
        double time = World.Time.TotalTime;
        if (time < _nextExtraLook)
            return 0;
        _nextExtraLook = time + LookSpacing;
        string name = ExtraName;
        _extra = User.GetStream<UShortValueStream>(s => s.Name == name);
        return _extra?.Value ?? 0;
    }

    private static float Axis(FloatArrayValueStream axes, int axis)
    {
        float value = axes[axis];
        return System.Math.Abs(value) < RestAxis ? 0f : value;
    }

    private bool HasStreams()
    {
        if (_axes is { IsDestroyed: false } && _flags is { IsDestroyed: false })
            return true;
        double time = World.Time.TotalTime;
        if (time < _nextLook)
            return false;
        _nextLook = time + LookSpacing;
        string axes = AxesName, flags = FlagsName;
        _axes = User.GetStream<FloatArrayValueStream>(s => s.Name == axes);
        _flags = User.GetStream<UShortValueStream>(s => s.Name == flags);
        return _axes != null && _flags != null;
    }
}
