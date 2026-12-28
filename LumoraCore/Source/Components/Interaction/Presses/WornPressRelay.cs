// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helio.UI;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// Created under the pressing user root; creator RefID identifies the presser. Only the wearer reads it and runs wearer-authored controls.
[ComponentCategory("Hidden")]
public sealed class WornPressRelay : Component
{
    private const string RelaySlotName = "Worn Press Relay";

    // the presser owns these objects, so a modified client can spam them as fast as it likes and make as many relays as
    // it wants. this is the most a wearer acts on, counted per presser across all their relays -xlinka
    internal const int MaxPressesPerSecond = 20;

    private sealed class PressWindow
    {
        public double Start = double.NegativeInfinity;
        public int Count;
        public bool Logged;
    }

    private static readonly ConditionalWeakTable<User, PressWindow> Windows = new();

    // a held touch goes out this often at most, its press and release always do
    private const double StaySeconds = 0.1;

    // a relay just made hasn't reached the others yet, a press written into it now would arrive with it as old state and
    // never replay
    private const double FreshSeconds = 0.25;
    private const int MostWaiting = 8;

    private const int CounterShift = 8;
    private const int CounterMask = (1 << 22) - 1;

    public readonly SyncRef<Slot> Target;

    // phase, hand and kind with a counter, in one field so a press can't arrive without its count
    public readonly Sync<int> Signal;

    public readonly Sync<float3> Point;
    public readonly Sync<float3> Tip;

    public readonly Sync<string> Text;

    // the dropped thing, for a drop
    public readonly SyncRef<Slot> Other;

    private int _counter;
    private int _lastSignal;
    private Slot? _lastTarget;
    private int _lastPhase = -1;
    private double _lastSent = double.NegativeInfinity;
    private double _bornAt;
    private readonly List<(Slot Target, int Signal, float3 Point, float3 Tip, string? Text, Slot? Other)> _waiting = new();

    // wearer's machine only, what this presser's beam is on. an exit always gets past the cap or a dropped one leaves a
    // hover running here forever
    private readonly HashSet<Slot> _hovered = new();

    public WornPressRelay()
    {
        Target = new SyncRef<Slot>(this);
        Signal = new Sync<int>(this, 0);
        Point = new Sync<float3>(this, float3.Zero);
        Tip = new Sync<float3>(this, float3.Zero);
        Text = new Sync<string>(this, string.Empty);
        Other = new SyncRef<Slot>(this);
    }

    public override void OnStart()
    {
        base.OnStart();
        // whatever is already in the field is a press from before this machine saw it, never replayed
        _lastSignal = Signal.Value;
        _bornAt = World?.Time.TotalTime ?? 0.0;
    }

    internal static WornPressRelay? Of(World world)
    {
        var root = world.LocalUser?.Root?.Slot;
        if (root == null || root.IsDestroyed || !world.IsLocalAllocationReady)
            return null;
        if (root.FindChild(RelaySlotName, false)?.GetComponent<WornPressRelay>() is { IsDestroyed: false } existing)
            return existing;
        var slot = world.AddLocalUserSlot(root, RelaySlotName);
        slot.Persistent.Value = false;
        using (world.EnterLocalUserAllocation())
            return slot.AttachComponent<WornPressRelay>();
    }

    internal void Publish(Slot target, int phase, float3 point, float3 tip, Chirality hand, TouchProbeKind kind,
        string? text = null, Slot? other = null)
    {
        double now = World?.Time.TotalTime ?? 0.0;
        int bits = (phase & 15) | (((int)hand & 3) << 4) | (((int)kind & 3) << 6);
        // typing faster than the queue drains keeps one change waiting with the newest text
        if (phase == WornPress.Heard + (int)Lumora.Core.Scripting.ScriptSourceKind.EditChange)
        {
            int waiting = _waiting.FindIndex(w => ReferenceEquals(w.Target, target) && w.Signal == bits);
            if (waiting >= 0)
            {
                _waiting[waiting] = (target, bits, point, tip, text, other);
                return;
            }
        }
        // several graphs on one touch send it once, a held touch at most every StaySeconds
        if (ReferenceEquals(target, _lastTarget) && phase == _lastPhase
            && (now == _lastSent || (phase == WornPress.Stay && now - _lastSent < StaySeconds)))
            return;
        _lastTarget = target;
        _lastPhase = phase;
        _lastSent = now;
        // one a frame goes out, so a press and its release in the same frame both arrive
        if (_waiting.Count < MostWaiting)
            _waiting.Add((target, bits, point, tip, text, other));
    }

    private void SendWaiting()
    {
        if (_waiting.Count == 0 || (World?.Time.TotalTime ?? 0.0) - _bornAt < FreshSeconds)
            return;
        var (target, bits, point, tip, text, other) = _waiting[0];
        _waiting.RemoveAt(0);
        if (target.IsDestroyed)
            return;
        if (!ReferenceEquals(Target.Target, target))
            Target.Target = target;
        if (Point.Value != point)
            Point.Value = point;
        if (Tip.Value != tip)
            Tip.Value = tip;
        if (text != null && Text.Value != text)
            Text.Value = text;
        if (other != null && !ReferenceEquals(Other.Target, other))
            Other.Target = other;
        _counter = (_counter + 1) & CounterMask;
        Signal.Value = bits | (_counter << CounterShift);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Slot?.IsUnderLocalUser == true)
        {
            SendWaiting();
            _lastSignal = Signal.Value;
            return;
        }
        int signal = Signal.Value;
        if (signal == _lastSignal)
            return;
        _lastSignal = signal;

        var world = World;
        var local = world?.LocalUser;
        var target = Target.Target;
        if (world == null || local == null || target == null || target.IsDestroyed || Slot?.IsUnderLocalUser != false)
            return;
        int phase = signal & 15;
        var hand = (Chirality)((signal >> 4) & 3);
        var kind = (TouchProbeKind)((signal >> 6) & 3);
        // wearer's machine only, for what the wearer made and wears. a tool the wearer made is in the presser's hand by then
        // so the tool's own check wants that hand to be the presser's
        if (!local.HoldsByte(target.ReferenceID.GetUserByte()) || (!WornPress.IsHeardTool(phase) && !ReferenceEquals(target.ActiveUser, local)))
            return;
        var presser = TouchUserFilterExtensions.ResolveOwner(this);
        if (presser == null || presser.IsDestroyed || ReferenceEquals(presser, local))
            return;
        bool leaving = phase == WornPress.Heard + (int)Lumora.Core.Scripting.ScriptSourceKind.HoverExit && _hovered.Remove(target);
        if (!leaving && !TakeSlot(world, presser))
            return;

        if (phase is >= WornPress.Heard and <= WornPress.HeardLast)
        {
            if (!Lumora.Warden.PermissionEngine.OwnContent)
                return;
            var heard = (Lumora.Core.Scripting.ScriptSourceKind)(phase - WornPress.Heard);
            if (heard == Lumora.Core.Scripting.ScriptSourceKind.HoverEnter)
                _hovered.Add(target);
            world.ScriptsIfAny?.Groups.HeardWorn(target, heard, presser, Point.Value, Text.Value, Other.Target);
            return;
        }
        if (phase == WornPress.Submit && Tip.Value.x >= 1f)
        {
            foreach (var taker in target.GetComponentsImplementing<IWornPressTaker>())
            {
                if (!ReferenceEquals(WornPress.WearerOf(taker as Component), local))
                    continue;
                taker.TakeWornPress(presser, (int)Tip.Value.x);
                return;
            }
            return;
        }
        if (phase == WornPress.Submit)
        {
            if (target.GetComponent<Button>() is { IsDestroyed: false } button && ReferenceEquals(WornPress.WearerOf(button), local))
                button.RunWornPress(presser, Point.Value);
            return;
        }
        if (target.GetComponent<TouchControl>() is not { IsDestroyed: false } control || !ReferenceEquals(WornPress.WearerOf(control), local)
            || !control.CanTouch(presser, kind))
            return;
        var response = phase switch
        {
            WornPress.Begin => TouchResponse.Pressed,
            WornPress.Stay => TouchResponse.Pressing,
            _ => TouchResponse.Released,
        };
        var contactPhase = phase switch
        {
            WornPress.Begin => TouchPhase.Begin,
            WornPress.Stay => TouchPhase.Stay,
            _ => TouchPhase.End,
        };
        world.ScriptsIfAny?.Groups.WornTouch(control, response,
            new TouchContact(contactPhase, contactPhase, Point.Value, Tip.Value, 0f, kind, hand, presser));
    }

    private static bool TakeSlot(World world, User presser)
    {
        var window = Windows.GetOrCreateValue(presser);
        double now = world.Time.TotalTime;
        if (now - window.Start >= 1.0 || now < window.Start)
        {
            window.Start = now;
            window.Count = 0;
            window.Logged = false;
        }
        if (window.Count >= MaxPressesPerSecond)
        {
            if (!window.Logged)
            {
                window.Logged = true;
                Logging.Logger.Warn($"WornPressRelay: more than {MaxPressesPerSecond} presses a second from '{presser.UserName.Value}', the rest of this second dropped");
            }
            return false;
        }
        window.Count++;
        return true;
    }
}
