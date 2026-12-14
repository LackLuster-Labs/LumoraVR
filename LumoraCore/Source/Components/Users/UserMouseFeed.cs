// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components;

// suppress input while the world is backgrounded, the dashboard is open or the window lacks focus
// share window-relative pointer coordinates and motion only while inside the window
// press counts and cumulative motion preserve input across dropped samples and different frame rates - xlinka
public sealed class UserMouseFeed : UserComponent
{
    private const ushort Present = 1 << 0;
    private const int HeldShift = 1;
    private const ushort OverWindow = 1 << 4;
    private const int PressShift = 5;
    private const int ButtonCount = 3;

    private const int PixelsX = 0, PixelsY = 1, LookX = 2, LookY = 3, ScrollUp = 4, ScrollRight = 5, LaneCount = 6;

    // a lane is a whole count of its quantum mod 2^24, which a float holds exactly. half the wrap is the most one
    // sample may carry, half a million pixels, 256 of look, 8192 notches
    private const int CountMask = (1 << 24) - 1;
    private const int HalfWrap = 1 << 23;
    private static readonly double[] Quantum = { 1.0 / 16.0, 1.0 / 16.0, 1.0 / 32768.0, 1.0 / 32768.0, 1.0 / 1024.0, 1.0 / 1024.0 };

    private const string StreamGroupName = "Mouse";
    private const string ButtonsName = "Mouse.Buttons";
    private const string MotionName = "Mouse.Motion";
    private const string PointerName = "Mouse.Pointer";

    // no period of the streams own, so a feed whose user is away goes quiet. a change goes again HealDelay later
    // and once more a beat after that, and while present everything goes once a beat. a lost sample heals and a late
    // joiner hears within a beat -xlinka
    private const double MotionSpacing = 1.0 / 30.0;
    private const double PointerSpacing = 1.0 / 15.0;
    private const float PointerStep = 1f / 4096f;
    private const double HealDelay = 0.12;
    private const double BeatSpacing = 1.0;
    private const int QuietResends = 2;
    private const double LookSpacing = 0.25;

    private static readonly Predicate<UserComponent> IsFeed = c => c is UserMouseFeed { IsDestroyed: false };

    private UShortValueStream? _buttons;
    private FloatArrayValueStream? _motion;
    private FloatArrayValueStream? _pointer;
    private double _nextLook;

    // on the owner's machine
    private readonly double[] _total = new double[LaneCount];
    private readonly int[] _sentCounts = new int[LaneCount];
    private int _presses;
    private bool _wasOver;
    private ushort _sentFlags;
    private float2 _sentAt;
    private double _nextMotion;
    private double _nextPointer;
    private double _nextResend;
    private double _healButtons = double.MaxValue;
    private int _resends;

    // on every other machine once its read, what this frame saw arrive
    private bool _reading;
    private ulong _frame = ulong.MaxValue;
    private bool _haveFlags;
    private bool _haveCounts;
    private ushort _flags;
    private readonly int[] _seenCounts = new int[LaneCount];
    private readonly float[] _step = new float[LaneCount];
    private float2 _at = new(-1f, -1f);
    private int _down;
    private int _up;

    public static UserMouseFeed? Find(User user) => user.GetComponent(IsFeed) as UserMouseFeed;

    public static UserMouseFeed For(User user) => Find(user) ?? user.AttachComponent<UserMouseFeed>();

    public override void OnStart()
    {
        base.OnStart();
        World.UserRemoved += OnUserRemoved;
        if (World.IsAuthority && !ReferenceEquals(Find(User), this))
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
        if (!ReferenceEquals(Find(User), this))
            return;
        if (ReferenceEquals(World.LocalUser, User))
            Send();
        else if (_reading)
            Catch();
    }

    private void Send()
    {
        var input = Engine.Current?.InputInterface;
        var mouse = World.Focus == World.WorldFocus.Focused && input is { IsDashboardOpen: false, IsWindowFocused: true } ? input.Mouse : null;
        // never present, nothing to send. a user asked about while away costs no streams
        if (_buttons == null && mouse == null)
            return;
        if (_buttons == null)
            Open();

        float2 at = default;
        ushort flags = (ushort)(_presses << PressShift);
        if (mouse != null)
            flags = Sample(mouse, input!.Display, out at);
        else
            _wasOver = false;
        bool over = (flags & OverWindow) != 0;
        bool entered = over && (_sentFlags & OverWindow) == 0;
        double time = World.Time.TotalTime;
        bool changed = false;

        // the buttons heal by themselves as well, a release lost while the mouse moves would stay held until it stopped
        if (flags != _sentFlags)
        {
            _buttons!.Value = flags;
            _buttons.ForceUpdate();
            _sentFlags = flags;
            _healButtons = time + HealDelay;
            changed = true;
        }
        else if (time >= _healButtons)
        {
            _buttons!.ForceUpdate();
            _healButtons = double.MaxValue;
        }
        if (time >= _nextMotion && Counted())
        {
            _motion!.ForceUpdate();
            _nextMotion = time + MotionSpacing;
            changed = true;
        }
        if (over && (entered || (time >= _nextPointer && (Far(at.x, _sentAt.x) || Far(at.y, _sentAt.y)))))
        {
            _sentAt = at;
            _pointer![0] = at.x;
            _pointer[1] = at.y;
            _pointer.ForceUpdate();
            _nextPointer = time + PointerSpacing;
            changed = true;
        }

        if (changed)
        {
            _resends = 0;
            _nextResend = time + HealDelay;
        }
        else if (time >= _nextResend && ((flags & Present) != 0 || _resends < QuietResends))
        {
            _buttons!.ForceUpdate();
            _motion!.ForceUpdate();
            _pointer!.ForceUpdate();
            _resends++;
            _nextResend = time + BeatSpacing;
        }
    }

    private ushort Sample(Mouse mouse, DisplayMetrics display, out float2 at)
    {
        ushort flags = Present;
        Press(mouse.LeftButton, 0, ref flags);
        Press(mouse.RightButton, 1, ref flags);
        Press(mouse.MiddleButton, 2, ref flags);

        // the same sum Mouse Position does, so inWindow agrees on both machines
        at = default;
        var desktop = mouse.DesktopPosition.Value;
        if (display.Known)
        {
            at = new float2((desktop.x - display.WindowPosition.x) / display.Window.x, (desktop.y - display.WindowPosition.y) / display.Window.y);
            if (at.x >= 0f && at.x < 1f && at.y >= 0f && at.y < 1f)
                flags |= OverWindow;
        }
        // a step over the edge would say where off the window the pointer was
        bool over = (flags & OverWindow) != 0;
        if (over && _wasOver)
        {
            var pixels = mouse.DesktopPosition.Delta;
            Add(PixelsX, pixels.x);
            Add(PixelsY, pixels.y);
        }
        _wasOver = over;
        var look = mouse.DirectDelta.Value;
        Add(LookX, look.x);
        Add(LookY, look.y);
        Add(ScrollUp, mouse.ScrollWheelDelta.Value);
        Add(ScrollRight, mouse.HorizontalScrollDelta.Value);
        return (ushort)(flags | (_presses << PressShift));
    }

    private void Press(Digital button, int index, ref ushort flags)
    {
        int shift = 2 * index;
        if (button.Pressed)
            _presses = (_presses & ~(3 << shift)) | ((((_presses >> shift) + 1) & 3) << shift);
        if (button.Held)
            flags |= (ushort)(1 << (HeldShift + index));
    }

    private void Add(int lane, float amount)
    {
        if (float.IsFinite(amount))
            _total[lane] += amount;
    }

    // the lanes as whole counts, true when one moved since it was last sent
    private bool Counted()
    {
        bool moved = false;
        for (int i = 0; i < LaneCount; i++)
        {
            int count = (int)((long)System.Math.Floor(_total[i] / Quantum[i]) & CountMask);
            if (count == _sentCounts[i])
                continue;
            _sentCounts[i] = count;
            _motion![i] = count;
            moved = true;
        }
        return moved;
    }

    private static bool Far(float a, float b) => System.Math.Abs(a - b) >= PointerStep;

    private void Open()
    {
        _buttons = User.GetStreamOrAdd<UShortValueStream>(ButtonsName, s => s.Group = StreamGroupName);
        _motion = User.GetStreamOrAdd<FloatArrayValueStream>(MotionName, s =>
        {
            s.Count = LaneCount;
            s.Group = StreamGroupName;
        });
        _pointer = User.GetStreamOrAdd<FloatArrayValueStream>(PointerName, s =>
        {
            s.Count = 2;
            s.Encoding = ValueEncoding.Quantized;
            s.FullFrameBits = 16;
            s.FullFrameMin = 0f;
            s.FullFrameMax = 1f;
            s.Group = StreamGroupName;
        });
        // a dropped feed's streams carry on from the counts already in them, or every machine would see one huge jump
        for (int i = 0; i < LaneCount; i++)
        {
            _total[i] = (int)_motion[i] * Quantum[i];
            _sentCounts[i] = -1;
        }
        _presses = (_buttons.Value >> PressShift) & 0x3F;
        _sentFlags = ushort.MaxValue;
        _sentAt = new float2(-1f, -1f);
    }

    private bool HasStreams()
    {
        if (_buttons is { IsDestroyed: false } && _motion is { IsDestroyed: false } && _pointer is { IsDestroyed: false })
            return true;
        double time = World.Time.TotalTime;
        if (time < _nextLook)
            return false;
        _nextLook = time + LookSpacing;
        _buttons = User.GetStream<UShortValueStream>(s => s.Name == ButtonsName);
        _motion = User.GetStream<FloatArrayValueStream>(s => s.Name == MotionName);
        _pointer = User.GetStream<FloatArrayValueStream>(s => s.Name == PointerName);
        return _buttons != null && _motion != null && _pointer != null;
    }

    // once a frame, from the first read or the frame's update, whichever comes first
    private void Catch()
    {
        ulong frame = World.Time.UpdateIndex;
        if (frame == _frame)
            return;
        _frame = frame;
        _down = 0;
        _up = 0;
        Array.Clear(_step);
        if (!HasStreams())
        {
            _haveFlags = false;
            _haveCounts = false;
            _flags = 0;
            _at = new float2(-1f, -1f);
            return;
        }

        var buttons = _buttons!;
        if (buttons.HasValidData)
        {
            ushort flags = buttons.Value;
            if (_haveFlags)
                Edges(_flags, flags);
            _flags = flags;
            _haveFlags = true;
        }

        var motion = _motion!;
        if (motion.HasValidData && motion.Count == LaneCount)
        {
            for (int i = 0; i < LaneCount; i++)
            {
                int count = (int)motion[i] & CountMask;
                if (_haveCounts)
                {
                    int step = (count - _seenCounts[i]) & CountMask;
                    if (step >= HalfWrap)
                        step -= CountMask + 1;
                    _step[i] = (float)(step * Quantum[i]);
                }
                _seenCounts[i] = count;
            }
            _haveCounts = true;
        }

        var pointer = _pointer!;
        _at = pointer.HasValidData && pointer.Count == 2 ? new float2(pointer[0], pointer[1]) : new float2(-1f, -1f);
    }

    // presses and releases between two frames, a user who came or went in between reads as neither
    private void Edges(ushort was, ushort now)
    {
        if ((was & now & Present) == 0)
            return;
        for (int i = 0; i < ButtonCount; i++)
        {
            bool before = Held(was, i), after = Held(now, i);
            int shift = PressShift + 2 * i;
            int downs = ((now >> shift) - (was >> shift)) & 3;
            if (downs == 0 && !before && after)
                downs = 1;
            int ups = downs + (before ? 1 : 0) - (after ? 1 : 0);
            if (downs > 0)
                _down |= 1 << i;
            if (ups > 0)
                _up |= 1 << i;
        }
    }

    private static bool Held(ushort flags, int button) => (flags & (1 << (HeldShift + button))) != 0;

    private void Read()
    {
        _reading = true;
        Catch();
    }

    // 0 left, 1 right, 2 middle, anything else nothing. a click that came and went between two frames is pressed and
    // released on the same frame
    public bool Button(int button, out bool pressed, out bool released)
    {
        Read();
        pressed = false;
        released = false;
        if ((uint)button >= ButtonCount)
            return false;
        pressed = (_down & (1 << button)) != 0;
        released = (_up & (1 << button)) != 0;
        return (_flags & Present) != 0 && Held(_flags, button);
    }

    // pixels and look that arrived since this machine's last frame
    public float2 Movement(out float2 look)
    {
        Read();
        look = new float2(_step[LookX], _step[LookY]);
        return new float2(_step[PixelsX], _step[PixelsY]);
    }

    public float Scroll(out float2 both)
    {
        Read();
        both = new float2(_step[ScrollRight], _step[ScrollUp]);
        return _step[ScrollUp];
    }

    // -1,-1 unless the pointer is over the owner's window
    public float2 Fraction(out bool inWindow)
    {
        Read();
        inWindow = (_flags & Present) != 0 && (_flags & OverWindow) != 0 && _at.x >= 0f;
        return inWindow ? _at : new float2(-1f, -1f);
    }
}
