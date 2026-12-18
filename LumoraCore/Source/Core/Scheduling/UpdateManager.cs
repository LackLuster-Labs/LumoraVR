// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lumora.Core;

public class UpdateManager
{
    private World _world;
    private readonly Queue<IImplementable> _pendingHookUpdates = new Queue<IImplementable>();
    private readonly Queue<IImplementable> _pendingSlotHookUpdates = new Queue<IImplementable>();
    private readonly List<IImplementable> _slotFlushBatch = new List<IImplementable>();
    private readonly HashSet<IImplementable> _queuedHookUpdates = new HashSet<IImplementable>();
    private readonly object _hookUpdatesLock = new object();

    private readonly HashSet<Slot> _pendingMovedSlots = new HashSet<Slot>();
    private readonly object _movedSlotsLock = new object();
    private readonly List<Slot> _movedSlotsBatch = new List<Slot>();
    private int[] _movedDepths = new int[256];
    private bool _processingMovedSlots;
    private float _currentDeltaTime = 0f;

    private SortedDictionary<int, UpdateBucket> _updateBuckets = new SortedDictionary<int, UpdateBucket>();
    private Queue<IUpdatable> _startupQueue = new Queue<IUpdatable>();
    private Queue<IUpdatable> _destructionQueue = new Queue<IUpdatable>();
    private SortedDictionary<int, Queue<IUpdatable>> _changeBuckets = new SortedDictionary<int, Queue<IUpdatable>>();
    private readonly List<Component> _lateUpdatables = new List<Component>();
    private readonly List<IUpdatable> _reDirtied = new List<IUpdatable>();

    // flat mirrors of the sorted bucket dictionaries, a SortedDictionary foreach allocates its traversal stack,
    // cheers .NET,
    // and these per-frame loops were a worlds whole idle allocation floor
    // rebuilt only when a bucket APPEARS, buckets get emptied never removed -xlinka
    private readonly List<UpdateBucket> _updateBucketList = new List<UpdateBucket>();
    private readonly List<Queue<IUpdatable>> _changeBucketList = new List<Queue<IUpdatable>>();
    private bool _bucketListsDirty = true;

    private sealed class UpdateBucket
    {
        private readonly List<IUpdatable?> _items = new();
        private readonly Dictionary<IUpdatable, int> _index = new(ReferenceEqualityComparer.Instance);
        private int _holes;

        public int Count => _items.Count - _holes;

        public int Slots => _items.Count;

        public IUpdatable? this[int slot] => _items[slot];

        public void Add(IUpdatable updatable)
        {
            if (_index.ContainsKey(updatable))
                return;
            _index[updatable] = _items.Count;
            _items.Add(updatable);
        }

        public void Remove(IUpdatable updatable)
        {
            if (!_index.Remove(updatable, out int slot))
                return;
            _items[slot] = null;
            _holes++;
        }

        // between passes only, a pass walks the list by position
        public void Compact()
        {
            if (_holes == 0)
                return;
            int kept = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item == null)
                    continue;
                _items[kept] = item;
                _index[item] = kept;
                kept++;
            }
            _items.RemoveRange(kept, _items.Count - kept);
            _holes = 0;
        }
    }

    private void EnsureBucketLists()
    {
        if (!_bucketListsDirty)
            return;
        _bucketListsDirty = false;
        _updateBucketList.Clear();
        foreach (var kvp in _updateBuckets)
            _updateBucketList.Add(kvp.Value);
        _changeBucketList.Clear();
        foreach (var kvp in _changeBuckets)
            _changeBucketList.Add(kvp.Value);
    }

    // retry failed startups until started or destroyed, including late references, permissions and release of held objects
    // after the fast window keep retrying at the slow interval - xlinka
    private sealed class FailedStartup { public IUpdatable Target = null!; public int Attempts; public int CooldownFrames; }
    private readonly List<FailedStartup> _failedStartups = new();
    private const int MaxStartupRetries = 120;  // ~2 s of frames, covers the join ownership lag window
    private const int StartupRetryCooldown = 1; // next frame
    private const int SlowStartupRetryCooldown = 240;
    private int _changeUpdateIndex = 0;
    private Dictionary<IInitializable, List<IInitializable>> _initializableChildren = new Dictionary<IInitializable, List<IInitializable>>();

    public IUpdatable CurrentlyUpdating { get; private set; } = null!;

    // a component the engine runs keeps itself up, its own writes there are judged as the world not the local user.
    // anything else run here clears whatever keeper the pass around it had
    private Lumora.Warden.PermissionEngine.OwnUpkeepScope OwnUpkeep(IUpdatable updatable)
        => _world?.DataModelPermissions is { } gate ? gate.EnterOwnUpkeep(updatable as Component) : default;

    // PER-FRAME UPDATE PROFILER.
    // engine update and telemetry read share the main loop so no lock -xlinka
    public static bool ProfilingEnabled;
    private sealed class ProfBucket { public string Name = string.Empty; public long Ticks; public int Count; public long Bytes; }
    private readonly Dictionary<string, ProfBucket> _profByType = new(StringComparer.Ordinal);
    private readonly Dictionary<Slot, ProfBucket> _profBySlot = new();

    public readonly struct ProfileEntry
    {
        public readonly string Name;
        public readonly double Ms;
        public readonly int Count;
        public readonly long Bytes;
        public ProfileEntry(string name, double ms, int count, long bytes = 0) { Name = name; Ms = ms; Count = count; Bytes = bytes; }
    }

    public UpdateManager(World world)
    {
        _world = world;
    }

    public float DeltaTime => _currentDeltaTime;

    // updatables on the per-frame dispatch. the profiler gives cost by type, this is the set size it's paid over -xlinka
    public int RegisteredUpdatableCount
    {
        get
        {
            EnsureBucketLists();
            int n = 0;
            for (int b = 0; b < _updateBucketList.Count; b++)
                n += _updateBucketList[b].Count;
            return n;
        }
    }

    // runs before the first update
    public void RegisterForStartup(IUpdatable updatable)
    {
        if (updatable != null && !updatable.IsDestroyed)
        {
            if (_startupHold != null && _startupHoldThread == Environment.CurrentManagedThreadId)
            {
                _startupHold.Add(updatable);
                return;
            }
            _startupQueue.Enqueue(updatable);
        }
    }

    private List<IUpdatable>? _startupHold;
    private int _startupHoldThread;

    internal void HoldStartups(List<IUpdatable> into)
    {
        _startupHold = into;
        _startupHoldThread = Environment.CurrentManagedThreadId;
    }

    internal void EndStartupHold() => _startupHold = null;

    internal void ReleaseStartups(List<IUpdatable> held)
    {
        for (int i = 0; i < held.Count; i++)
        {
            if (!held[i].IsDestroyed)
                _startupQueue.Enqueue(held[i]);
        }
        held.Clear();
    }

    // same as the startup hold, for change passes a delta batch sets off while it is still being applied
    private List<IUpdatable>? _changeHold;
    private int _changeHoldThread;

    internal void HoldChanges(List<IUpdatable> into)
    {
        _changeHold = into;
        _changeHoldThread = Environment.CurrentManagedThreadId;
    }

    internal void EndChangeHold() => _changeHold = null;

    internal void ReleaseChanges(List<IUpdatable> held)
    {
        for (int i = 0; i < held.Count; i++)
        {
            if (!held[i].IsDestroyed)
                EnqueueChange(held[i]);
        }
        held.Clear();
    }

    public void RegisterForUpdates(IUpdatable updatable)
    {
        if (updatable == null || updatable.IsDestroyed)
            return;

        int order = updatable.UpdateOrder;
        if (!_updateBuckets.TryGetValue(order, out var bucket))
        {
            bucket = new UpdateBucket();
            _updateBuckets[order] = bucket;
            _bucketListsDirty = true;
        }
        bucket.Add(updatable);
    }

    public void RegisterForLateUpdates(Component component)
    {
        if (component == null || component.IsDestroyed)
            return;

        _lateUpdatables.Add(component);
    }

    public void UnregisterFromLateUpdates(Component component)
    {
        if (component == null)
            return;

        _lateUpdatables.Remove(component);
    }

    // only components overriding OnLateUpdate are in the list, WorkerInitializer detects it, no whole-tree walk
    public void RunLateUpdates(float delta)
    {
        var gate = _world?.DataModelPermissions;
        using var pass = gate != null ? gate.EnterOwnUpkeepPass() : default;
        if (ProfilingEnabled)
            SyncGcSeen();
        for (int i = 0; i < _lateUpdatables.Count; i++)
        {
            WorldStepper.Yield();
            if (i >= _lateUpdatables.Count)
                break;
            var component = _lateUpdatables[i];
            if (component.IsDestroyed)
                continue;

            try
            {
                CurrentlyUpdating = component;
                gate?.KeepOwnUpkeep(component);
                if (ProfilingEnabled)
                {
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    long start = Stopwatch.GetTimestamp();
                    component.InternalRunLateUpdate(delta);
                    RecordProfile(component, Stopwatch.GetTimestamp() - start, PhaseLate, GC.GetAllocatedBytesForCurrentThread() - bytes);
                }
                else
                {
                    component.InternalRunLateUpdate(delta);
                }
            }
            catch (Exception ex)
            {
                ReportError("late update", component, ex);
            }
            finally
            {
                CurrentlyUpdating = null!;
            }
        }
    }

    public void UnregisterFromUpdates(IUpdatable updatable)
    {
        if (updatable == null)
            return;

        int order = updatable.UpdateOrder;
        if (_updateBuckets.TryGetValue(order, out var bucket))
        {
            bucket.Remove(updatable);
        }
    }

    public void UpdateBucketChanged(IUpdatable updatable)
    {
        if (updatable == null)
            return;

        foreach (var bucket in _updateBuckets.Values)
        {
            bucket.Remove(updatable);
        }

        if (!updatable.IsDestroyed && updatable.IsStarted)
        {
            RegisterForUpdates(updatable);
        }
    }

    public void RegisterForChanges(IUpdatable updatable)
    {
        if (updatable == null || updatable.IsDestroyed)
            return;

        if (_changeHold != null && _changeHoldThread == Environment.CurrentManagedThreadId)
        {
            _changeHold.Add(updatable);
            return;
        }
        EnqueueChange(updatable);
    }

    private void EnqueueChange(IUpdatable updatable)
    {
        int order = updatable.UpdateOrder;
        if (!_changeBuckets.TryGetValue(order, out var queue))
        {
            queue = new Queue<IUpdatable>();
            _changeBuckets[order] = queue;
            _bucketListsDirty = true;
        }
        queue.Enqueue(updatable);
    }

    public void RegisterForDestruction(IUpdatable updatable)
    {
        if (updatable != null)
        {
            _destructionQueue.Enqueue(updatable);
        }
    }

    public void RegisterHookUpdate(IImplementable component)
    {
        if (component != null && component.Hook != null)
        {
            lock (_hookUpdatesLock)
            {
                if (_queuedHookUpdates.Add(component))
                {
                    // always drained, slot hook is the transform flush, late camera pose repeats a frame, late
                    // skeleton skips frames
                    // how often a body is posed is AvatarViewLod's job not the hook budgets -xlinka
                    if (component is Slot or Components.Camera or Components.SkeletonBuilder)
                        _pendingSlotHookUpdates.Enqueue(component);
                    else
                        _pendingHookUpdates.Enqueue(component);
                }
            }
        }
    }

    private const double StartupBudgetMs = 4.0;
    private const int StartupMinBites = 64;
    private bool _startupBacklog = true;

    private const int StartupBurstThreshold = 256;
    private bool _startupBurst;

    public void RunStartups()
    {
        if (ProfilingEnabled)
            SyncGcSeen();
        if (_startupQueue.Count >= StartupBurstThreshold)
            _startupBurst = true;
        else if (_startupQueue.Count == 0)
            _startupBurst = false;

        if (!_startupBacklog && !_startupBurst)
        {
            while (_startupQueue.Count > 0)
            {
                if (WorldStepper.Yield() && _startupQueue.Count == 0)
                    break;
                var updatable = _startupQueue.Dequeue();
                if (updatable.IsDestroyed) continue;
                TryStartup(updatable, isRetry: false);
            }
            return;
        }

        long started = Stopwatch.GetTimestamp();
        int ran = 0;
        while (_startupQueue.Count > 0)
        {
            if (WorldStepper.Yield() && _startupQueue.Count == 0)
                break;
            var updatable = _startupQueue.Dequeue();
            if (updatable.IsDestroyed) continue;
            TryStartup(updatable, isRetry: false);

            ran++;
            if (ran < StartupMinBites)
                continue;

            double elapsedMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= StartupBudgetMs * Engine.LoadScale || Engine.LoadAllowanceSpent(started, Engine.LoadShareStartups))
            {
                Engine.ChargeLoad(started);
                return;
            }
        }

        Engine.ChargeLoad(started);
        _startupBacklog = false;
        _startupBurst = false;
    }

    // queued startups, changes and hook updates, read by the settle gate
    public int StartupQueueCount => _startupQueue.Count;

    public int QueuedChangeCount
    {
        get
        {
            EnsureBucketLists();
            int queued = 0;
            for (int b = 0; b < _changeBucketList.Count; b++)
                queued += _changeBucketList[b].Count;
            return queued;
        }
    }

    public int PendingHookUpdateCount
    {
        get { lock (_hookUpdatesLock) { return _pendingHookUpdates.Count; } }
    }

    // a hook queue this deep is a load landing, well above what a busy world's drivers queue per frame
    // past it the hook drain stops at the shared allowance, not its own budget
    private const int HookBacklogThreshold = 512;

    // true while working through a startup, change or hook backlog from a load, join or big spawn
    public bool IsDrainingBacklog
        => _startupBacklog || _startupBurst || _changeBurst || _startupQueue.Count >= StartupBurstThreshold
           || QueuedChangeCount >= ChangeBurstThreshold || PendingHookUpdateCount >= HookBacklogThreshold;

    public void RunStartupRetries()
    {
        if (_failedStartups.Count == 0) return;

        for (int i = _failedStartups.Count - 1; i >= 0; i--)
        {
            var f = _failedStartups[i];
            if (f.Target.IsDestroyed || f.Target.IsStarted)
            {
                _failedStartups.RemoveAt(i);
                continue;
            }
            if (--f.CooldownFrames > 0)
                continue;

            f.CooldownFrames = f.Attempts >= MaxStartupRetries ? SlowStartupRetryCooldown : StartupRetryCooldown;
            f.Attempts++;
            if (TryStartup(f.Target, isRetry: true))
            {
                _failedStartups.RemoveAt(i);
            }
            else if (f.Attempts == MaxStartupRetries)
            {
                Logging.Logger.Error($"UpdateManager: startup still failing for {f.Target} after {f.Attempts} retries; trying again every few seconds.");
            }
        }
    }

    // true when startup completed and IsStarted, false when it threw and got queued for retry -xlinka
    private bool TryStartup(IUpdatable updatable, bool isRetry)
    {
        try
        {
            CurrentlyUpdating = updatable;
            using var keep = OwnUpkeep(updatable);
            if (ProfilingEnabled)
            {
                long start = Stopwatch.GetTimestamp();
                updatable.InternalRunStartup();
                RecordProfile(updatable, Stopwatch.GetTimestamp() - start, PhaseStart);
            }
            else
            {
                updatable.InternalRunStartup();
            }
            return updatable.IsStarted;
        }
        catch (Exception ex)
        {
            // log the first failure only, a join-window denial retries 30x. RunStartupRetries logs the final give-up once -xlinka
            if (!isRetry)
            {
                Logging.Logger.Error($"UpdateManager: error in startup for {updatable} (will retry): {ex.Message}");
                if (!updatable.IsDestroyed)
                    _failedStartups.Add(new FailedStartup { Target = updatable, Attempts = 0, CooldownFrames = StartupRetryCooldown });
            }
            return false;
        }
        finally
        {
            CurrentlyUpdating = null!;
        }
    }

    // SLOW FRAME ATTRIBUTION.
    // a clock read per updatable so its only armed for a short run after a slow update or change pass, stalls come in
    // bursts. one read each not two, where one ends the next one starts -xlinka
    private int _attributionFramesLeft;
    private IUpdatable? _worstUpdate;
    private long _worstUpdateTicks;
    private IUpdatable? _worstChange;
    private long _worstChangeTicks;
    public void ArmAttribution(int frames) => _attributionFramesLeft = System.Math.Max(_attributionFramesLeft, frames);
    public void BeginFrameAttribution()
    {
        if (_attributionFramesLeft > 0)
            _attributionFramesLeft--;
        _worstUpdate = null;
        _worstUpdateTicks = 0;
        _worstChange = null;
        _worstChangeTicks = 0;
    }
    // stopwatch ticks less any collector stop since pauseBefore, a GC.GetTotalPauseDuration().Ticks reading. a stop
    // lands on whatever runs when it hits, 35 of a canvas's 36 ms were the collector, the slow frame line names the stop
    // on its own - xlinka
    internal static long OwnTicks(long ticks, long pauseBefore)
    {
        long paused = GC.GetTotalPauseDuration().Ticks - pauseBefore;
        if (paused <= 0)
            return ticks;
        return System.Math.Max(0L, ticks - paused * Stopwatch.Frequency / TimeSpan.TicksPerSecond);
    }

    public string DescribeUpdateCost() => Describe(_worstUpdate, _worstUpdateTicks);
    public string DescribeChangeCost() => Describe(_worstChange, _worstChangeTicks);
    private static string Describe(IUpdatable? who, long ticks)
    {
        if (who == null)
            return "";
        double ms = ticks * 1000.0 / Stopwatch.Frequency;
        if (ms < 0.5)
            return "";
        var at = (who as Component)?.Slot;
        string slot = at?.SlotName?.Value ?? "";
        // parent too, half the canvas and skeleton slots are named Canvas or Skeleton
        string parent = at?.Parent?.SlotName?.Value ?? "";
        string named = slot.Length > 0 ? $"{who.GetType().Name} {ms:F0}ms on '{slot}'{(parent.Length > 0 ? $" under '{parent}'" : "")}" : $"{who.GetType().Name} {ms:F0}ms";
        return named + WholeWorldPass(who);
    }

    // the first of these to update runs the pass for the whole world, the one named only went first. 'Snake' carried
    // every avatar's pose and 'Nose Boop' every contact in the 17-12 log - xlinka
    private static string WholeWorldPass(IUpdatable who)
    {
        if (who is Components.Avatar.AvatarIK ik && Components.Avatar.AvatarPoseBatch.For(ik.World) is { LastPosed: > 1 } batch)
            return $" (posing {batch.LastPosed} avatars: prepare {batch.LastPrepareMilliseconds:F0}ms, solve wait {batch.LastSolveMilliseconds:F0}ms, finish {batch.LastFinishMilliseconds:F0}ms)";
        if (who is Components.Touch.ContactReceiver receiver && Components.Touch.ContactManager.For(receiver.World) is { } contacts)
            return $" (the world's contact pass: {contacts.ReceiverCount} receivers, {contacts.SenderCount} senders, {contacts.LastShapes} shapes)";
        return "";
    }
    public void RunUpdates(float deltaTime)
    {
        _currentDeltaTime = deltaTime;

        bool prof = ProfilingEnabled;
        bool attribute = _attributionFramesLeft > 0;
        bool timed = prof || attribute;
        var gate = _world?.DataModelPermissions;

        EnsureBucketLists();
        using var pass = gate != null ? gate.EnterOwnUpkeepPass() : default;
        long last = attribute ? Stopwatch.GetTimestamp() : 0;
        long lastPause = attribute ? GC.GetTotalPauseDuration().Ticks : 0;
        if (prof)
            SyncGcSeen();
        for (int b = 0; b < _updateBucketList.Count; b++)
        {
            var bucket = _updateBucketList[b];
            bucket.Compact();
            for (int i = 0; i < bucket.Slots; i++)
            {
                // a park isnt the next components cost
                if (WorldStepper.Yield() && attribute)
                {
                    last = Stopwatch.GetTimestamp();
                    lastPause = GC.GetTotalPauseDuration().Ticks;
                }
                var updatable = bucket[i];
                if (updatable == null || updatable.IsDestroyed)
                    continue;
                // disabled or on an inactive slot runs nothing, so it isnt timed or counted as a call
                if (timed && !updatable.ShouldRunUpdate)
                    continue;
                try
                {
                    CurrentlyUpdating = updatable;
                    gate?.KeepOwnUpkeep(updatable as Component);
                    if (prof)
                    {
                        long bytes = GC.GetAllocatedBytesForCurrentThread();
                        long pauseAt = attribute ? GC.GetTotalPauseDuration().Ticks : 0;
                        long start = Stopwatch.GetTimestamp();
                        updatable.InternalRunUpdate();
                        long ticks = Stopwatch.GetTimestamp() - start;
                        RecordProfile(updatable, ticks, "", GC.GetAllocatedBytesForCurrentThread() - bytes);
                        if (attribute && OwnTicks(ticks, pauseAt) is var own && own > _worstUpdateTicks)
                        {
                            _worstUpdateTicks = own;
                            _worstUpdate = updatable;
                        }
                    }
                    else if (attribute)
                    {
                        updatable.InternalRunUpdate();
                        long now = Stopwatch.GetTimestamp();
                        long own = OwnTicks(now - last, lastPause);
                        if (own > _worstUpdateTicks)
                        {
                            _worstUpdateTicks = own;
                            _worstUpdate = updatable;
                        }
                        last = now;
                        lastPause = GC.GetTotalPauseDuration().Ticks;
                    }
                    else
                    {
                        updatable.InternalRunUpdate();
                    }
                }
                catch (Exception ex)
                {
                    ReportError("update", updatable, ex);
                    // the log line isnt the next ones cost
                    if (attribute)
                    {
                        last = Stopwatch.GetTimestamp();
                        lastPause = GC.GetTotalPauseDuration().Ticks;
                    }
                }
                finally
                {
                    CurrentlyUpdating = null!;
                }
            }
        }
    }

    private readonly Dictionary<(object, string), int> _repeatedErrors = new();

    private void ReportError(string stage, object source, Exception ex)
    {
        var key = (source, ex.Message);
        _repeatedErrors.TryGetValue(key, out int seen);
        _repeatedErrors[key] = ++seen;
        if (seen == 1)
            Logging.Logger.Error($"UpdateManager: Error in {stage} for {source}: {ex.Message}");
        else if (seen % 600 == 0)
            Logging.Logger.Error($"UpdateManager: Error in {stage} for {source} repeated {seen} times: {ex.Message}");
        if (_repeatedErrors.Count > 4096)
            _repeatedErrors.Clear();
    }

    // THE STREAM TICK
    // streams are on no update dispatch. runs before components so readers get this frame's value -xlinka
    private readonly List<User> _streamUsers = new List<User>();

    public void UpdateStreams()
    {
        var world = _world;
        if (world == null)
            return;

        world.GetAllUsers(_streamUsers);
        for (int i = 0; i < _streamUsers.Count; i++)
        {
            var user = _streamUsers[i];
            if (user == null || user.IsDisposed)
                continue;

            foreach (var stream in user.Streams)
            {
                if (stream == null || stream.IsDestroyed)
                    continue;
                try
                {
                    stream.Update();
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"UpdateManager: Error in stream update for {stream}: {ex.Message}");
                }
            }
        }
        _streamUsers.Clear();
    }

    private const string PhaseStart = " (start)";
    private const string PhaseChanges = " (changes)";
    private const string PhaseLate = " (late)";
    private const string PhaseDestroy = " (destroy)";

    // buckets hold one type in long runs, thousands of the same text back to back, so the last types bucket is kept and
    // the name and type lookups only happen when the type changes. BeginFrameProfiling drops it with the buckets
    private Type? _profRunType;
    private string? _profRunPhase;
    private ProfBucket? _profRunBucket;

    private void RecordProfile(IUpdatable updatable, long ticks, string phaseSuffix = "", long bytes = 0)
    {
        if (updatable is not Component comp)
        {
            return;
        }

        ticks = WithoutGcPause(ticks);
        var type = comp.GetType();
        ProfBucket tb;
        if (ReferenceEquals(type, _profRunType) && ReferenceEquals(phaseSuffix, _profRunPhase) && _profRunBucket != null)
        {
            tb = _profRunBucket;
        }
        else
        {
            if (!_profNames.TryGetValue((type, phaseSuffix), out var typeName))
                _profNames[(type, phaseSuffix)] = typeName = type.Name + phaseSuffix;
            if (!_profByType.TryGetValue(typeName, out tb!))
            {
                tb = RentBucket(typeName);
                _profByType[typeName] = tb;
            }
            _profRunType = type;
            _profRunPhase = phaseSuffix;
            _profRunBucket = tb;
        }
        tb.Ticks += ticks;
        tb.Count++;
        tb.Bytes += bytes;

        var slot = comp.Slot;
        if (slot != null)
        {
            if (!_profBySlot.TryGetValue(slot, out var sb))
            {
                sb = RentBucket(string.IsNullOrEmpty(slot.SlotName.Value) ? "<unnamed slot>" : slot.SlotName.Value);
                _profBySlot[slot] = sb;
            }
            sb.Ticks += ticks;
            sb.Count++;
            sb.Bytes += bytes;
        }
    }

    private readonly List<ProfBucket> _profPool = new();
    private readonly Dictionary<(Type Type, string Phase), string> _profNames = new();

    // A COLLECTION ISNT THE COMPONENTS COST.
    // it stops the thread inside whichever call allocated last so a spawn burst landed 20 to 40 ms pauses on a box
    // mesh start or a hand tool and the bloody profile blamed them. the pause gets its own row now -xlinka
    private const string GcPauseRow = "GC pause";
    private int _profGcSeen;
    private long _profPauseSeen;

    private void SyncGcSeen()
    {
        _profGcSeen = GC.CollectionCount(0);
        _profPauseSeen = GC.GetTotalPauseDuration().Ticks;
    }

    // keyed on the pause total, not the count. a background full collection stops everyone twice and only counts
    // once it has swept, seconds later, so 650 to 730 ms stops with no count landed whole on avatar ik, eye gaze and
    // a bone chain -xlinka
    private long WithoutGcPause(long ticks)
    {
        long pause = GC.GetTotalPauseDuration().Ticks;
        if (pause == _profPauseSeen)
            return ticks;
        int collections = GC.CollectionCount(0);
        long spent = (pause - _profPauseSeen) * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
        int count = System.Math.Max(1, collections - _profGcSeen);
        _profGcSeen = collections;
        _profPauseSeen = pause;
        spent = System.Math.Clamp(spent, 0, ticks);
        if (spent <= 0)
            return ticks;
        if (!_profByType.TryGetValue(GcPauseRow, out var bucket))
        {
            bucket = RentBucket(GcPauseRow);
            _profByType[GcPauseRow] = bucket;
        }
        bucket.Ticks += spent;
        bucket.Count += count;
        return ticks - spent;
    }

    private ProfBucket RentBucket(string name)
    {
        ProfBucket bucket;
        if (_profPool.Count > 0)
        {
            bucket = _profPool[^1];
            _profPool.RemoveAt(_profPool.Count - 1);
        }
        else
        {
            bucket = new ProfBucket();
        }
        bucket.Name = name;
        bucket.Ticks = 0;
        bucket.Count = 0;
        bucket.Bytes = 0;
        return bucket;
    }

    // latest frame's update profile by component type and by slot, in ms. low alloc, read by the debug console
    // profiler -xlinka
    public void CollectProfile(List<ProfileEntry> byType, List<ProfileEntry> bySlot)
    {
        double tickToMs = 1000.0 / Stopwatch.Frequency;
        foreach (var kv in _profByType)
        {
            byType.Add(new ProfileEntry(kv.Value.Name, kv.Value.Ticks * tickToMs, kv.Value.Count, kv.Value.Bytes));
        }
        foreach (var kv in _profBySlot)
        {
            bySlot.Add(new ProfileEntry(kv.Value.Name, kv.Value.Ticks * tickToMs, kv.Value.Count, kv.Value.Bytes));
        }
    }

    private const int ChangeBurstThreshold = 256;
    private const double ChangeBudgetMs = 6.0;
    private static readonly long ChangeBudgetTicks = (long)(ChangeBudgetMs * Stopwatch.Frequency / 1000.0);
    private bool _changeBurst;

    public void RunChangeApplications()
    {
        _changeUpdateIndex++;
        bool prof = ProfilingEnabled;
        bool attribute = _attributionFramesLeft > 0;

        EnsureBucketLists();
        int queued = 0;
        for (int b = 0; b < _changeBucketList.Count; b++)
            queued += _changeBucketList[b].Count;
        if (queued >= ChangeBurstThreshold)
            _changeBurst = true;
        else if (queued == 0)
            _changeBurst = false;
        long started = Stopwatch.GetTimestamp();
        long changeBudget = (long)(ChangeBudgetTicks * Engine.LoadScale);
        bool ranOne = false;
        bool drained = false;
        var gate = _world?.DataModelPermissions;
        using var pass = gate != null ? gate.EnterOwnUpkeepPass() : default;
        if (prof)
            SyncGcSeen();

        for (int b = 0; b < _changeBucketList.Count; b++)
        {
            var queue = _changeBucketList[b];
            while (queue.Count > 0)
            {
                if (WorldStepper.Yield() && queue.Count == 0)
                    break;
                if (_changeBurst && ranOne && (Stopwatch.GetTimestamp() - started >= changeBudget
                    || Engine.LoadAllowanceSpent(started, Engine.LoadShareChanges)))
                    goto spent;
                var updatable = queue.Dequeue();
                if (updatable.IsDestroyed || !updatable.IsChangeDirty)
                    continue;

                // already ran this cycle, re-dirtied by OnChanges or maybe a write loop, and rerunning can spin the
                // drain forever
                // stays dirty for next cycle -xlinka
                if (updatable.LastChangeUpdateIndex == _changeUpdateIndex)
                {
                    _reDirtied.Add(updatable);
                    continue;
                }

                try
                {
                    CurrentlyUpdating = updatable;
                    gate?.KeepOwnUpkeep(updatable as Component);
                    if (prof || attribute)
                    {
                        long bytes = prof ? GC.GetAllocatedBytesForCurrentThread() : 0;
                        long pauseAt = attribute ? GC.GetTotalPauseDuration().Ticks : 0;
                        long start = Stopwatch.GetTimestamp();
                        updatable.InternalRunApplyChanges(_changeUpdateIndex);
                        long ticks = Stopwatch.GetTimestamp() - start;
                        if (prof)
                            RecordProfile(updatable, ticks, PhaseChanges, GC.GetAllocatedBytesForCurrentThread() - bytes);
                        if (attribute && OwnTicks(ticks, pauseAt) is var own && own > _worstChangeTicks)
                        {
                            _worstChangeTicks = own;
                            _worstChange = updatable;
                        }
                    }
                    else
                    {
                        updatable.InternalRunApplyChanges(_changeUpdateIndex);
                    }
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"UpdateManager: Error in change application for {updatable}: {ex.Message}");
                }
                finally
                {
                    CurrentlyUpdating = null!;
                }
                ranOne = true;
            }
        }
        drained = true;

    spent:
        if (_changeBurst)
            Engine.ChargeLoad(started);
        // a pass that got through everything ends the burst. waiting for a pass to START empty never happens in a
        // world
        // where something changes every frame, itd sit in burst forever and every open or join eats the full bloody
        // settle cap -xlinka
        if (drained)
            _changeBurst = false;
        if (_reDirtied.Count > 0)
        {
            for (int i = 0; i < _reDirtied.Count; i++)
            {
                RegisterForChanges(_reDirtied[i]);
            }
            _reDirtied.Clear();
        }
    }

    public void RunDestructions()
    {
        if (ProfilingEnabled && _destructionQueue.Count > 0)
            SyncGcSeen();
        while (_destructionQueue.Count > 0)
        {
            if (WorldStepper.Yield() && _destructionQueue.Count == 0)
                break;
            var updatable = _destructionQueue.Dequeue();
            try
            {
                CurrentlyUpdating = updatable;
                using var keep = OwnUpkeep(updatable);
                if (ProfilingEnabled)
                {
                    long start = Stopwatch.GetTimestamp();
                    updatable.InternalRunDestruction();
                    RecordProfile(updatable, Stopwatch.GetTimestamp() - start, PhaseDestroy);
                }
                else
                {
                    updatable.InternalRunDestruction();
                }
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"UpdateManager: Error in destruction for {updatable}: {ex.Message}");
            }
            finally
            {
                CurrentlyUpdating = null!;
            }
        }
    }

    private readonly Dictionary<Type, double> _hookMsByType = new();
    private readonly Dictionary<Type, int> _hookCallsByType = new();
    private readonly Dictionary<Type, long> _hookBytesByType = new();

    // a collection stops the world thread inside whatever hook it is in, a 690 ms pause came out as a grass mesh hook
    // taking 690 ms. a call that took a while asks how much of it the collector had and that goes on its own row -xlinka
    private const double PauseAskMs = 1.0;
    private double _hookPauseMs;
    private int _hookPauseCalls;

    private double CollectorTimeIn(long pauseBefore, double ms)
    {
        if (ms < PauseAskMs)
            return 0.0;
        double paused = (GC.GetTotalPauseDuration().Ticks - pauseBefore) / (double)TimeSpan.TicksPerMillisecond;
        if (paused <= 0.0)
            return 0.0;
        paused = System.Math.Min(paused, ms);
        _hookPauseMs += paused;
        _hookPauseCalls++;
        return paused;
    }

    // one hash per dictionary, not a lookup plus a store, runs once per hook call
    private void AccumulateHookCost(Type hookType, double ms, int calls, long bytes = 0)
    {
        ref double totalMs = ref CollectionsMarshal.GetValueRefOrAddDefault(_hookMsByType, hookType, out _);
        totalMs += ms;
        ref int totalCalls = ref CollectionsMarshal.GetValueRefOrAddDefault(_hookCallsByType, hookType, out _);
        totalCalls += calls;
        if (bytes != 0)
        {
            ref long totalBytes = ref CollectionsMarshal.GetValueRefOrAddDefault(_hookBytesByType, hookType, out _);
            totalBytes += bytes;
        }
    }

    // World runs ProcessHookUpdates twice a frame so the frame clears hook cost and both passes add into one total -xlinka
    public void BeginFrameProfiling()
    {
        _hookMsByType.Clear();
        _hookCallsByType.Clear();
        _hookBytesByType.Clear();
        _hookPauseMs = 0.0;
        _hookPauseCalls = 0;
        _slowestHook = null;
        _slowestHookType = null;
        _slowestHookMs = 0.0;

        _profPool.AddRange(_profByType.Values);
        _profPool.AddRange(_profBySlot.Values);
        _profByType.Clear();
        _profBySlot.Clear();
        _profRunType = null;
        _profRunPhase = null;
        _profRunBucket = null;
        if (ProfilingEnabled)
            SyncGcSeen();
    }

    // reporting only, this frame's hook calls summed
    public double HookMsThisFrame
    {
        get
        {
            double total = _hookPauseMs;
            foreach (var pair in _hookMsByType)
                total += pair.Value;
            return total;
        }
    }

    public void CollectHookCost(List<ProfileEntry> into)
    {
        foreach (var pair in _hookMsByType)
        {
            _hookCallsByType.TryGetValue(pair.Key, out int calls);
            _hookBytesByType.TryGetValue(pair.Key, out long bytes);
            into.Add(new ProfileEntry(pair.Key.Name, pair.Value, calls, bytes));
        }
        if (_hookPauseMs > 0.0)
            into.Add(new ProfileEntry(GcPauseRow, _hookPauseMs, _hookPauseCalls));
    }

    // allocates, reporting only
    public string DescribeHookCost(int top = 3)
    {
        if (_hookMsByType.Count == 0 && _hookPauseMs <= 0.0)
            return "";
        var rows = _hookMsByType.Select(p => (Name: p.Key.Name, Ms: p.Value));
        if (_hookPauseMs > 0.0)
            rows = rows.Append((GcPauseRow, _hookPauseMs));
        var sb = new System.Text.StringBuilder();
        int n = 0;
        foreach (var (name, ms) in rows.OrderByDescending(r => r.Ms))
        {
            if (n++ >= top || ms < 0.5)
                break;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(name).Append(' ').Append(ms.ToString("F0")).Append("ms");
            if (n == 1)
                AppendSlowestHook(sb, name, ms);
        }
        return sb.ToString();
    }

    // the one call behind most of the top row, so "MeshHook 33ms" says which mesh. under SlowHookMs nothing else
    // names it - xlinka
    private IImplementable? _slowestHook;
    private Type? _slowestHookType;
    private double _slowestHookMs;

    private void NoteHookCall(IImplementable who, Type hookType, double ms)
    {
        if (ms <= _slowestHookMs)
            return;
        _slowestHookMs = ms;
        _slowestHook = who;
        _slowestHookType = hookType;
    }

    private void AppendSlowestHook(System.Text.StringBuilder sb, string rowName, double rowMs)
    {
        if (_slowestHook == null || _slowestHookType?.Name != rowName || _slowestHookMs < 2.0 || _slowestHookMs < rowMs * 0.5)
            return;
        var slot = _slowestHook as Slot ?? (_slowestHook as Component)?.Slot;
        string name = slot?.SlotName?.Value ?? "";
        if (name.Length == 0)
            return;
        string parent = slot?.Parent?.SlotName?.Value ?? "";
        sb.Append(" (one ").Append(_slowestHookMs.ToString("F0")).Append("ms on '").Append(name).Append('\'');
        if (parent.Length > 0)
            sb.Append(" under '").Append(parent).Append('\'');
        sb.Append(')');
    }

    public void ProcessHookUpdates(float deltaTime)
    {
        _currentDeltaTime = deltaTime;

        const int maxUpdates = 100000;

        double budgetMs = 6.0 * Engine.LoadScale;
        long startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        double ticksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // drain slot flushes fully outside the budget, the camera reads a fresh pose so a leftover trails the view
        // a flush that re-queues a slot lands in the next round, rounds repeat till the queue is empty -xlinka
        while (true)
        {
            lock (_hookUpdatesLock)
            {
                if (_pendingSlotHookUpdates.Count == 0)
                    break;
                while (_pendingSlotHookUpdates.Count > 0)
                {
                    var queued = _pendingSlotHookUpdates.Dequeue();
                    _queuedHookUpdates.Remove(queued);
                    _slotFlushBatch.Add(queued);
                }
            }

            Type runType = null!;
            double runMs = 0.0;
            int runCalls = 0;
            long runBytes = 0;
            bool countBytes = ProfilingEnabled;
            for (int i = 0; i < _slotFlushBatch.Count; i++)
            {
                WorldStepper.Yield();
                var slotFlush = _slotFlushBatch[i];
                if (slotFlush == null || slotFlush.IsDestroyed ||
                    (slotFlush is Worker removedWorker && removedWorker.IsRemoved) || slotFlush.Hook == null)
                {
                    continue;
                }

                long slotBytes = countBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
                long slotPause = GC.GetTotalPauseDuration().Ticks;
                long slotStart = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    slotFlush.Hook.ApplyChanges();
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"UpdateManager: Error in hook update for {slotFlush}: {ex}");
                }
                double slotMs = (System.Diagnostics.Stopwatch.GetTimestamp() - slotStart) * ticksToMs;
                double slotPaused = CollectorTimeIn(slotPause, slotMs);
                slotMs -= slotPaused;
                if (slotMs >= SlowHookMs)
                    NoteSlowHook(slotFlush, slotMs, slotPaused);
                if (countBytes)
                    slotBytes = GC.GetAllocatedBytesForCurrentThread() - slotBytes;

                var slotHookType = slotFlush.Hook.GetType();
                NoteHookCall(slotFlush, slotHookType, slotMs);
                if (slotHookType != runType)
                {
                    if (runType != null)
                        AccumulateHookCost(runType, runMs, runCalls, runBytes);
                    runType = slotHookType;
                    runMs = 0.0;
                    runCalls = 0;
                    runBytes = 0;
                }
                runMs += slotMs;
                runCalls++;
                runBytes += slotBytes;
            }
            if (runType != null)
                AccumulateHookCost(runType, runMs, runCalls, runBytes);
            _slotFlushBatch.Clear();
        }

        // a world still draining its arrival also draws expensive hooks from the frame's shared load allowance,
        // others keep their own budget only
        bool sharesLoad = _world != null && _world.IsDrainingArrival;
        long loadStart = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            DrainHookUpdates(startTicks, ticksToMs, budgetMs, maxUpdates, sharesLoad, loadStart);
        }
        finally
        {
            if (sharesLoad)
                Engine.ChargeLoad(loadStart);
        }
    }

    private const double SlowHookMs = 50.0;

    private static void NoteSlowHook(IImplementable who, double ms, double pausedMs)
    {
        var slot = who as Slot ?? (who as Component)?.Slot;
        string paused = pausedMs >= 1.0 ? $", the collector stopped it {pausedMs:F0} ms more" : "";
        Logging.Logger.Log($"UpdateManager: {who.Hook?.GetType().Name} took {ms:F0} ms on '{slot?.SlotName?.Value}' ({(who as Component)?.GetType().Name ?? "slot"}, parent '{slot?.Parent?.SlotName?.Value}'){paused}");
    }

    // a startup burst can spend the shared allowance first and stopping on it trickles cheap hooks at one a pass
    // the own budget still stops it from the first item -xlinka
    private const int HookShareMinBites = 16;

    private void DrainHookUpdates(long startTicks, double ticksToMs, double budgetMs, int maxUpdates, bool sharesLoad, long loadStart)
    {
        int processed = 0;
        while (true)
        {
            WorldStepper.Yield();
            IImplementable implementable;
            lock (_hookUpdatesLock)
            {
                if (_pendingHookUpdates.Count == 0)
                {
                    return;
                }

                implementable = _pendingHookUpdates.Dequeue();
                _queuedHookUpdates.Remove(implementable);
            }

            if (implementable == null || implementable.IsDestroyed ||
                (implementable is Worker worker && worker.IsRemoved) ||
                implementable.Hook == null)
            {
                continue;
            }

            long hookBytes = ProfilingEnabled ? GC.GetAllocatedBytesForCurrentThread() : 0;
            long hookPause = GC.GetTotalPauseDuration().Ticks;
            long hookStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                implementable.Hook.ApplyChanges();
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"UpdateManager: Error in hook update for {implementable}: {ex}");
            }
            var hookType = implementable.Hook.GetType();
            double hookMs = (System.Diagnostics.Stopwatch.GetTimestamp() - hookStart) * ticksToMs;
            double hookPaused = CollectorTimeIn(hookPause, hookMs);
            hookMs -= hookPaused;
            if (hookMs >= SlowHookMs)
                NoteSlowHook(implementable, hookMs, hookPaused);
            AccumulateHookCost(hookType, hookMs, 1, ProfilingEnabled ? GC.GetAllocatedBytesForCurrentThread() - hookBytes : 0);
            NoteHookCall(implementable, hookType, hookMs);

            processed++;
            if (processed >= maxUpdates)
            {
                Logging.Logger.Warn("UpdateManager: Hook update queue hit safety limit.");
                return;
            }

            // out of budget, the rest stays in _pendingHookUpdates/_queuedHookUpdates for next frame
            if ((System.Diagnostics.Stopwatch.GetTimestamp() - startTicks) * ticksToMs >= budgetMs
                || (sharesLoad && processed >= HookShareMinBites && Engine.LoadAllowanceSpent(loadStart, Engine.LoadShareAll)))
            {
                return;
            }
        }
    }

    // deduplicated, queued slots fire WorldTransformChanged once in ProcessMovedSlots
    public void RegisterMovedSlot(Slot slot)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        lock (_movedSlotsLock)
        {
            _pendingMovedSlots.Add(slot);
            if (slot.QueryColliders != 0 && _movedColliderSlots.Add(slot))
                _movedColliderCount = _movedColliderSlots.Count;
        }
    }

    // refresh moved colliders before same-frame casts
    // avatar-pass slots lack moved events and must register explicitly - xlinka
    private readonly HashSet<Slot> _movedColliderSlots = new HashSet<Slot>();
    private int _movedColliderCount;

    internal void RegisterMovedColliderSlot(Slot slot)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        lock (_movedSlotsLock)
        {
            if (_movedColliderSlots.Add(slot))
                _movedColliderCount = _movedColliderSlots.Count;
        }
    }

    // from the frame passes on the moved pass and the avatar pass place whatever moved before, casts after that only
    // need what moves later
    internal void ForgetMovedColliders()
    {
        if (_movedColliderCount == 0)
            return;
        lock (_movedSlotsLock)
        {
            _movedColliderSlots.Clear();
            _movedColliderCount = 0;
        }
    }

    // a hint, read without the lock
    internal bool HasMovedColliders => _movedColliderCount != 0;

    // slots moved since the last moved pass, copied not taken. the particle collider snapshot fills before that pass
    // and has to see a move made earlier the same frame - xlinka
    internal void CopyPendingMovedSlots(HashSet<Slot> into)
    {
        lock (_movedSlotsLock)
        {
            if (_pendingMovedSlots.Count > 0)
                into.UnionWith(_pendingMovedSlots);
        }
    }

    internal bool TakeMovedColliderSlots(List<Slot> into)
    {
        lock (_movedSlotsLock)
        {
            if (_movedColliderSlots.Count == 0)
                return false;
            into.AddRange(_movedColliderSlots);
            _movedColliderSlots.Clear();
            _movedColliderCount = 0;
        }
        return true;
    }

    // runs before hook updates so a handler re-driving a transform reaches the engine the same frame. returns the count fired
    public int ProcessMovedSlots()
    {
        // a handler firing a nested pass gets a throwaway list so it can't trample the outer iteration
        bool outer = !_processingMovedSlots;
        List<Slot> batch = outer ? _movedSlotsBatch : new List<Slot>();

        lock (_movedSlotsLock)
        {
            if (_pendingMovedSlots.Count == 0)
                return 0;
            batch.Clear();
            batch.AddRange(_pendingMovedSlots);
            _pendingMovedSlots.Clear();
        }

        // parents before children so a child handler sees updated parent state
        // depth is a walk to the root, measured once per slot not twice per compare. a crowds bone colliders are
        // 1000+ slots twenty deep, every frame -xlinka
        int count = batch.Count;
        var depths = outer ? _movedDepths : new int[count];
        if (depths.Length < count)
            depths = _movedDepths = new int[System.Math.Max(count, depths.Length * 2)];
        for (int i = 0; i < count; i++)
            depths[i] = batch[i].Depth;
        depths.AsSpan(0, count).Sort(CollectionsMarshal.AsSpan(batch));

        _processingMovedSlots = true;
        try
        {
            for (int i = 0; i < batch.Count; i++)
            {
                if (outer)
                    WorldStepper.Yield();
                var slot = batch[i];
                if (slot == null || slot.IsDestroyed)
                    continue;
                try
                {
                    slot.FireWorldTransformChanged();
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"UpdateManager: Error in moved event for {slot}: {ex}");
                }
            }
            return batch.Count;
        }
        finally
        {
            if (outer)
            {
                _processingMovedSlots = false;
                _movedSlotsBatch.Clear();
            }
        }
    }

    public void Clear()
    {
        lock (_hookUpdatesLock)
        {
            _pendingHookUpdates.Clear();
            _pendingSlotHookUpdates.Clear();
            _queuedHookUpdates.Clear();
        }
        _slotFlushBatch.Clear();
        lock (_movedSlotsLock)
        {
            _pendingMovedSlots.Clear();
            _movedColliderSlots.Clear();
            _movedColliderCount = 0;
        }
        _movedSlotsBatch.Clear();
        _updateBuckets.Clear();
        _startupQueue.Clear();
        _failedStartups.Clear();
        _destructionQueue.Clear();
        _changeBuckets.Clear();
        _initializableChildren.Clear();
    }

    public void AddInitializableChild(IInitializable parent, IInitializable child)
    {
        if (parent == null || child == null)
            return;

        if (!_initializableChildren.TryGetValue(parent, out var list))
        {
            list = new List<IInitializable>();
            _initializableChildren[parent] = list;
        }

        list.Add(child);
    }

    public void EndInitPhaseInChildren(IInitializable parent)
    {
        if (parent == null)
            return;

        if (_initializableChildren.TryGetValue(parent, out var children))
        {
            foreach (var child in children)
            {
                try
                {
                    if (child.IsInInitPhase)
                    {
                        child.EndInitPhase();
                    }
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"UpdateManager: Error ending init phase for {child}: {ex.Message}");
                }
            }

            _initializableChildren.Remove(parent);
        }
    }
}
