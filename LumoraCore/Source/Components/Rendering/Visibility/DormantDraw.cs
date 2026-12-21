// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// release local renderer resources after the inactive delay
// wake immediately but stay hidden until materials reload to avoid a loading-material flash
// userspace is excluded and saved or synced state stays unchanged - xlinka
public sealed class DormantDraw
{
    // long enough that flicking outfits and menus never reloads, short enough a hidden wardrobe is gone in half a minute
    public const float SleepSeconds = 30f;

    // card or system memory nearly full, see Squeezed
    public const float SqueezedSleepSeconds = 8f;

    // each one is a hook teardown and a material pass later that frame so a whole world section going off gets
    // spread over updates instead of one fat frame
    private const int MostPerUpdate = 16;
    private const double SliceMs = 0.5;
    private const float RecheckSeconds = 5f;

    public static bool On = true;

    // let go of on Stop, the sleepers queue keeps a gone renderer's entry till its time comes round and the renderer
    // held its slot, every parent up and whatever they were wired to. half a minute of a deleted loom table - xlinka
    private Component? _owner;
    private Action<bool>? _apply;
    private Func<bool>? _keep;
    private readonly Action _wake;
    private Action<Slot>? _onActive;
    private Slot? _slot;
    private Sleepers? _sleepers;
    private double _hiddenSince = double.NaN;
    private bool _queued;
    private bool _waking;

    public bool Dormant { get; private set; }

    // apply runs on the world thread with true for sleep and false for wake, keep holds it awake - xlinka
    public DormantDraw(Component owner, Action<bool> apply, Func<bool>? keep = null)
    {
        _owner = owner;
        _apply = apply;
        _keep = keep;
        _wake = Wake;
    }

    // OnStart, the slot sits where it loaded by then
    public void Start()
    {
        if (_owner is not { } owner)
            return;
        AssetLoadOrder.Track(owner);
        // a server has no eyes: every renderer is out of sight from the start and never wakes, no timers, no lines -
        // xlinka
        if (Engine.IsDedicatedServer)
        {
            if (!Dormant && owner.World is { IsUserspace: false })
            {
                Dormant = true;
                Apply(true);
            }
            return;
        }
        if (!On || _slot != null || owner.World is not { IsUserspace: false } world || owner.Slot is not { } slot)
            return;
        _sleepers = All.GetValue(world, static w => new Sleepers(w));
        _slot = slot;
        _onActive ??= _ => Look();
        slot.ActiveChanged += _onActive;
        Look();
    }

    public void Stop()
    {
        if (_owner is { } owner)
            AssetLoadOrder.Untrack(owner);
        var slot = _slot;
        _slot = null;
        if (slot != null && _onActive != null)
            slot.ActiveChanged -= _onActive;
        if (_sleepers is { } sleepers)
        {
            lock (sleepers.Gate)
                _hiddenSince = double.NaN;
        }
        _owner = null;
        _apply = null;
        _keep = null;
    }

    // any thread, an active change can come off the sync thread
    public void Look()
    {
        var sleepers = _sleepers;
        if (sleepers == null || _slot is not { } slot || _owner is not { } owner)
            return;
        bool shown = owner.IsDestroyed || (owner.Enabled.Value && slot.IsActive);
        lock (sleepers.Gate)
        {
            if (shown)
            {
                _hiddenSince = double.NaN;
                if (Dormant && !_waking)
                {
                    _waking = true;
                    sleepers.World.RunSynchronously(_wake);
                }
                return;
            }
            if (!double.IsNaN(_hiddenSince))
                return;
            _hiddenSince = sleepers.World.Time?.TotalTime ?? 0;
            if (!Dormant && !_queued)
            {
                _queued = true;
                sleepers.Push(this, _hiddenSince);
            }
        }
    }

    private void Wake()
    {
        var sleepers = _sleepers;
        if (sleepers == null)
            return;
        lock (sleepers.Gate)
        {
            _waking = false;
            // off again before this ran, stays asleep
            if (!Dormant || !double.IsNaN(_hiddenSince))
                return;
            Dormant = false;
        }
        Apply(false);
    }

    // under the gate, true = asleep now and the caller applies it outside the lock
    private bool Due(double now, float wait, Sleepers sleepers)
    {
        _queued = false;
        if (double.IsNaN(_hiddenSince) || Dormant || _slot == null || _owner is not { IsDestroyed: false })
            return false;
        if (now - _hiddenSince < wait)
        {
            // shown and hidden again since it queued, back in line from the later hide
            _queued = true;
            sleepers.Push(this, _hiddenSince);
            return false;
        }
        if (_keep?.Invoke() == true)
            return false;
        Dormant = true;
        return true;
    }

    private void Apply(bool dormant)
    {
        try
        {
            _apply?.Invoke(dormant);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"DormantDraw: {(dormant ? "sleep" : "wake")} failed on '{_owner?.Slot?.SlotName.Value}': {ex.Message}");
        }
    }

    public static void Mark(IAssetRef? reference, bool dormant)
    {
        if (reference?.Target is { } target)
            target.SetDormant(reference, dormant);
    }

    public static void Mark<A>(SyncAssetList<A> list, bool dormant) where A : Asset
    {
        for (int i = 0; i < list.Count; i++)
            Mark(list.GetElement(i), dormant);
    }

    private static readonly ConditionalWeakTable<World, Sleepers> All = new();

    // one queue entry per renderer at most, a visibility toggle only bumps its timestamp and that gets checked when the
    // entry comes up
    private sealed class Sleepers
    {
        public readonly World World;
        public readonly object Gate = new();
        private readonly PriorityQueue<DormantDraw, double> _due = new();
        private readonly Action _tick;
        private bool _armed;
        private int _burst;
        private long _squeezeAt;
        private bool _squeezed;

        public Sleepers(World world)
        {
            World = world;
            _tick = Run;
        }

        // under the gate
        public void Push(DormantDraw draw, double since)
        {
            _due.Enqueue(draw, since);
            if (_armed)
                return;
            _armed = true;
            World.RunInSeconds(RecheckSeconds, _tick);
        }

        // world thread
        private void Run()
        {
            if (World.IsDisposed)
                return;
            double now = World.Time?.TotalTime ?? 0;
            float wait = Wait();
            long started = Stopwatch.GetTimestamp();
            long slice = (long)(SliceMs * Stopwatch.Frequency / 1000.0);
            int slept = 0;
            while (true)
            {
                DormantDraw next;
                lock (Gate)
                {
                    if (!_due.TryPeek(out next!, out double since))
                    {
                        _armed = false;
                        Told();
                        return;
                    }
                    if (now - since < wait)
                    {
                        World.RunInSeconds((float)System.Math.Clamp(since + wait - now, 0.1, RecheckSeconds), _tick);
                        Told();
                        return;
                    }
                    _due.Dequeue();
                    if (!next.Due(now, wait, this))
                        continue;
                }
                next.Apply(true);
                _burst++;
                if (++slept >= MostPerUpdate || Stopwatch.GetTimestamp() - started >= slice)
                {
                    World.RunInUpdates(1, _tick);
                    return;
                }
            }
        }

        // one line per burst, a whole section going off logs once not once per update
        private void Told()
        {
            if (_burst == 0)
                return;
            LumoraLogger.Log($"DormantDraw: {_burst} renderer(s) out of sight in '{World.WorldName.Value}' let go of their files"
                + (_squeezed ? $" ({SqueezedSleepSeconds:0} s, memory nearly full)" : $" ({SleepSeconds:0} s)"));
            _burst = 0;
        }

        private float Wait()
        {
            long now = Environment.TickCount64;
            if (now >= _squeezeAt)
            {
                _squeezeAt = now + 2000;
                _squeezed = Squeezed();
            }
            return _squeezed ? SqueezedSleepSeconds : SleepSeconds;
        }

        // card past 85 percent or the system at the collectors own high memory mark, nothing anyone can see changes
        private static bool Squeezed()
        {
            long total = MemoryWatch.VideoTotalBytes;
            if (total > 0 && MemoryWatch.CardBytes > total / 100 * 85)
                return true;
            var info = GC.GetGCMemoryInfo();
            return info.HighMemoryLoadThresholdBytes > 0 && info.MemoryLoadBytes >= info.HighMemoryLoadThresholdBytes;
        }
    }
}
