// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Components;
using Lumora.Core.Localization;
using Lumora.Core.Persistence;
using Lumora.Warden;
using Lumora.Nexus.Cloud;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public class World : IPermissionWorldFacts
{
    public enum WorldState
    {
        Created,

        InitializingNetwork,

        WaitingForJoinGrant,

        InitializingDataModel,

        Running,

        Failed,

        Destroyed
    }

    public enum InitializationState
    {
        Created,
        InitializingNetwork,
        WaitingForJoinGrant,
        InitializingDataModel,
        Finished,
        Failed
    }

    public enum WorldFocus
    {
        Background,
        Focused,
        Overlay,
        PrivateOverlay
    }

    public enum WorldEvent
    {
        OnFocusChanged,
        OnUserJoined,
        OnUserLeft,
        OnWorldDestroy,
        OnUserSpawn,
        OnWorldSaved
    }

    public class WorldMetrics
    {
        public int SlotCount { get; internal set; }

        public int ComponentCount { get; internal set; }

        public int SyncElementCount { get; internal set; }

        public long RefIDsAllocated { get; internal set; }

        public long MessagesSent { get; internal set; }

        public long MessagesReceived { get; internal set; }

        public long BytesSent { get; internal set; }

        public long BytesReceived { get; internal set; }

        public long UpdatesProcessed { get; internal set; }

        public double AverageUpdateTimeMs { get; internal set; }

        public double PeakUpdateTimeMs { get; internal set; }

        // every update and late pass summed, a window's real cost is the difference. the average above jumps 5% of
        // any stall and times a run count reads that one stall into every frame
        public double TotalUpdateMs { get; internal set; }

        public double GodotFps { get; set; }

        public double GodotFrameTimeMs { get; set; }

        // renderer CPU process time, the name stays as is for compatibility - xlinka
        public double RenderTimeMs { get; set; }

        public double PhysicsTimeMs { get; set; }

        public long VideoMemoryBytes { get; set; }

        public int GodotObjectCount { get; set; }

        public int GodotNodeCount { get; set; }

        public override string ToString()
        {
            return $"Slots: {SlotCount}, Components: {ComponentCount}, Users: N/A, " +
                   $"Messages: {MessagesSent}/{MessagesReceived}, Updates: {UpdatesProcessed}";
        }
    }

    public enum WorldAccessLevel
    {
        Private,
        LAN,
        Contacts,
        ContactsPlus,
        GroupMembers,
        GroupPlus,
        GroupPublic,
        RegisteredUsers,
        Anyone,
    }


    private readonly Dictionary<string, List<Slot>> _slotsByTag = new();
    private readonly List<Slot> _rootSlots = new();
    private readonly List<User> _users = new();
    // written under the users lock wherever the list changes, UI reads it every frame without the lock -xlinka
    private int _userCount;
    private readonly List<User> _joinedUsers = new();
    private readonly List<User> _leftUsers = new();
    // local roster on every machine, the join/leave events above are authority only
    // raised on the world thread the update after the list changed, the change itself can be on a network thread -xlinka
    public event Action<User>? UserAdded;
    public event Action<User>? UserRemoved;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(User User, bool Added)> _rosterChanges = new();
    private readonly List<User> _awaitingSpawn = new();
    private readonly List<User> _spawnedUsers = new();
    private readonly List<string> _savedWorldPaths = new();

    private Networking.Sync.ReplicatedSlotCollection? _slotCollection;
    private Networking.Sync.ReplicatedUserCollection? _userCollection;

    internal IWorldElement? SlotRegistryElement => _slotCollection;

    internal Networking.Sync.ReplicatedSlotCollection? SlotRegistry => _slotCollection;
    private readonly List<IWorldEventReceiver>[] _worldEventReceivers;
    private WorldState _state = WorldState.Created;
    private InitializationState _initState = InitializationState.Created;
    private Session _session = null!;
    private HookManager _hookManager;
    private TrashBin _trashBin;
    private RefIDAllocator _refIDAllocator;
    private WorldFocus _focus = WorldFocus.Background;
    private HookTypeRegistry _hookTypes;
    private UpdateManager _updateManager;
    private Queue<Action> _synchronousActions = new Queue<Action>();
    private object _syncLock = new object();

    // polled on the world thread until deferred payload loading and startup finish - xlinka
    private Func<bool>? _pendingSessionStart;

    // one time-boxed bite per update, a full flush stalls first frames and has tripped a driver-level race ffs
    // once empty the flag clears for good. the minimum action count lets small worlds drain in one go -xlinka
    private const double StartupDrainBudgetMs = 4.0;
    private const int StartupDrainMinActions = 64;
    private bool _startupActionBacklog = true;

    // the startup flag only covers the first backlog, a queue this big stays time-boxed till empty
    // under the threshold runs same-frame, which the spawn path's inline contract depends on -xlinka
    private const int BurstDrainThreshold = 256;
    private bool _burstDraining;

    // LOCAL LOAD HOOK BACKLOG
    // inside a deferral scope slots queue hook creation here, drained while the world is held pre-Running
    // outside a scope a slot gets its hook the moment it initializes -xlinka
    private readonly Queue<Action> _deferredHookCreations = new();
    private int _deferHookDepth;

    // coroutines tick once per Update, delayed one-shots come from RunInSeconds
    // the add buffer lets a coroutine start another without touching the live list mid-tick. all under _syncLock
    private readonly List<CoroutineRunner> _coroutines = new();
    private readonly List<CoroutineRunner> _coroutinesToAdd = new();
    private readonly List<DelayedAction> _delayedActions = new();
    private readonly List<UpdateAction> _updateActions = new();
    private readonly List<NextUpdateAction> _nextUpdateActions = new();
    // guards WhenRunning/WhenDestroyed deferred-or-immediate accessors so a late subscriber cant slip between the state
    // flip and fan-out
    // separate from _syncLock on purpose, thats held while queued user actions run -xlinka
    private readonly object _stateLock = new object();
    private readonly WorldMetrics _metrics = new WorldMetrics();
    private readonly DataModelPermissionController _dataModelPermissions;

    // armed once the local users allocation byte is known. a per-peer spawn a frame early skips the build and retries
    // or it mints into authority byte 0 and bypasses permissions, great -xlinka
    private bool _localAllocationReady;
    // first valid local user wins for the session, a stray second SetLocalUser can't repoint the actor -xlinka
    private bool _localUserSet;
    // host's item byte, reserved with the host user, never given to a joiner. 0 on a client
    private byte _hostItemByte;
    // when the client entered data-model init, join window opened. diagnostics + bounded-wait logging. 0 = not joining -xlinka
    private double _dataModelInitStartTime;
    // frames a client has held off Running waiting for the local user, bounded -xlinka
    private int _awaitingLocalUserFrames;
    // wait for complete state because the user record can arrive before the rest of a sliced handover - xlinka
    private bool _awaitingLocalUser;
    private const int MaxAwaitLocalUserFrames = 120; // ~2s @60, generous for a slow initial decode
                                                     // missing-root watchdog, gets a set LocalUser a body when it hasnt got one -xlinka
    private bool _rootMissing;
    private double _nextRootTryAt;
    private int _respawnAttempts;
    private const double MissingRootGraceSeconds = 3.0;
    // nothing to wait on in userspace, the rig is built on this machine
    private const double UserspaceRigGraceSeconds = 0.25;
    // gap doubles each try up to 3s << this, so 24s
    private const int RespawnBackoffSteps = 3;
    private const int RespawnLoudAfter = 3;

    // seconds since data-model init began, 0 on the authority or before join -xlinka
    public double TimeSinceDataModelInit => _dataModelInitStartTime <= 0 ? 0 : TotalTime - _dataModelInitStartTime;

    // shared across all worlds
    private static HookTypeRegistry _staticHookTypes = new HookTypeRegistry();

    public IWorldHook Hook { get; set; } = null!;

    // scene handle supplied by WorldHook - xlinka
    public object GodotSceneRoot { get; set; } = null!;

    private Physics.WorldPhysics _physics = null!;

    // the platform owns the simulation
    public Physics.WorldPhysics Physics => _physics ??= new Physics.WorldPhysics(this);

    public Management.WorldManager WorldManager { get; internal set; } = null!;

    private static int _worldEventTypeCount = Enum.GetValues(typeof(WorldEvent)).Length;

    public static HookTypeRegistry HookTypes => _staticHookTypes;

    public event Action<WorldState, WorldState>? OnStateChanged;

    private Action<World>? _whenRunning;

    // already Running = handler runs inline on the calling thread. otherwise it fires at the transition, a late
    // subscriber never misses it -xlinka
    public event Action<World> WhenRunning
    {
        add
        {
            if (_state == WorldState.Running)
            {
                value(this);
                return;
            }
            lock (_stateLock)
            {
                // re-check under the lock, the transition can land between the check above and here
                if (_state == WorldState.Running)
                    value(this);
                else
                    _whenRunning += value;
            }
        }
        remove
        {
            lock (_stateLock)
            {
                _whenRunning -= value;
            }
        }
    }

    private Action<World>? _whenDestroyed;

    // already destroyed means the handler runs straight away, otherwise it fires at teardown so late cleanup never
    // misses it -xlinka
    public event Action<World> WhenDestroyed
    {
        add
        {
            if (_state == WorldState.Destroyed)
            {
                value(this);
                return;
            }
            lock (_stateLock)
            {
                if (_state == WorldState.Destroyed)
                    value(this);
                else
                    _whenDestroyed += value;
            }
        }
        remove
        {
            lock (_stateLock)
            {
                _whenDestroyed -= value;
            }
        }
    }

    public WorldState State => _state;

    // mode is fixed at host startup and cannot relax Social/Event restrictions during the session - xlinka
    public WorldMode Mode
    {
        get => Configuration?.Mode?.Value ?? WorldMode.Builder;
        set
        {
            // fixed once running, re-host or load another world to change it
            if (_state == WorldState.Running)
            {
                if (value != Mode)
                    LumoraLogger.Warn($"World.Mode is baked for the session and can't change live (ignored {value}).");
                return;
            }
            var c = Configuration;
            if (c != null)
            {
                using var configEdit = WorldConfigEdit.Enter();
                c.Mode.Value = value;
            }
        }
    }

    // false in Social/Event worlds. UI hint only, the real lock is the host's SocialLock gate, same floor
    public bool AllowsWorldEditing => !WorldModePolicy.SocialLockFloor(Mode);

    public bool AllowsItemSpawning => WorldModePolicy.AllowsOwnItems(Mode);

    public InitializationState InitState => _initState;

    public string InitializationFailureReason { get; private set; } = "";

    public Slot RootSlot { get; private set; } = null!;

    private readonly HashSet<Components.Collider> _colliders = new();

    public void RegisterCollider(Components.Collider collider)
    {
        if (collider != null)
            _colliders.Add(collider);
    }

    public void UnregisterCollider(Components.Collider collider)
    {
        if (collider != null)
            _colliders.Remove(collider);
    }

    public void CopyCollidersTo(List<Components.Collider> buffer)
    {
        buffer.Clear();
        foreach (var c in _colliders)
            buffer.Add(c);
    }

    private readonly HashSet<Components.Interaction.IInteractionTarget> _interactionTargets = new();
    private Components.Interaction.IInteractionTarget[]? _interactionTargetArray;

    public void RegisterInteractionTarget(Components.Interaction.IInteractionTarget target)
    {
        if (target != null && _interactionTargets.Add(target))
        {
            _interactionTargetArray = null;
            _liveInteractionTargets = null;
            _looseTargets.Add(target);
            _liveLoose = null;
        }
    }

    public void UnregisterInteractionTarget(Components.Interaction.IInteractionTarget target)
    {
        if (target != null && _interactionTargets.Remove(target))
        {
            _interactionTargetArray = null;
            _liveInteractionTargets = null;
            if (_looseTargets.Remove(target))
                _liveLoose = null;
        }
    }

    public void CopyInteractionTargetsTo(List<Components.Interaction.IInteractionTarget> buffer)
    {
        buffer.Clear();
        buffer.AddRange(InteractionTargetArray());
    }

    private Components.Interaction.IInteractionTarget[] InteractionTargetArray()
    {
        var array = _interactionTargetArray;
        if (array == null)
        {
            array = new Components.Interaction.IInteractionTarget[_interactionTargets.Count];
            _interactionTargets.CopyTo(array);
            _interactionTargetArray = array;
        }
        return array;
    }

    private Components.Interaction.IInteractionTarget[]? _liveInteractionTargets;
    private int _liveTargetsEpoch;
    private readonly List<Components.Interaction.IInteractionTarget> _liveScratch = new();

    public void CopyLiveInteractionTargetsTo(List<Components.Interaction.IInteractionTarget> buffer)
    {
        var live = LiveInteractionTargets();
        buffer.Clear();
        buffer.AddRange(live);
    }

    // the same snapshot without copying it, each hand scans it every frame and copying a few thousand targets into a
    // list was a fair chunk of the scan. a rebuild swaps in a new array, this one is never written, so read only -xlinka
    internal Components.Interaction.IInteractionTarget[] LiveInteractionTargets()
    {
        int epoch = Slot.ActiveEpoch;
        var live = _liveInteractionTargets;
        if (live == null || epoch != _liveTargetsEpoch)
        {
            _liveScratch.Clear();
            foreach (var target in InteractionTargetArray())
            {
                if (target is Component { IsDestroyed: false, Slot: { IsActive: true } })
                    _liveScratch.Add(target);
            }
            live = _liveScratch.ToArray();
            _liveScratch.Clear();
            _liveInteractionTargets = live;
            _liveTargetsEpoch = epoch;
        }
        return live;
    }

    // query graph cards through their spatial view index rather than the general target list - xlinka
    private readonly HashSet<Components.Interaction.IInteractionTarget> _looseTargets = new();
    private Components.Interaction.IInteractionTarget[]? _liveLoose;
    private int _liveLooseEpoch;

    internal void GroupInteractionTarget(Components.Interaction.IInteractionTarget target, bool grouped)
    {
        if (target == null || !_interactionTargets.Contains(target))
            return;
        if (grouped ? _looseTargets.Remove(target) : _looseTargets.Add(target))
            _liveLoose = null;
    }

    internal Components.Interaction.IInteractionTarget[] LiveLooseInteractionTargets()
    {
        int epoch = Slot.ActiveEpoch;
        var live = _liveLoose;
        if (live == null || epoch != _liveLooseEpoch)
        {
            _liveScratch.Clear();
            foreach (var target in _looseTargets)
            {
                if (target is Component { IsDestroyed: false, Slot: { IsActive: true } })
                    _liveScratch.Add(target);
            }
            live = _liveScratch.ToArray();
            _liveScratch.Clear();
            _liveLoose = live;
            _liveLooseEpoch = epoch;
        }
        return live;
    }

    public Sync<string> WorldName { get; private set; }

    public Sync<string> SessionID { get; private set; }

    // -1 = local-only world
    public int AuthorityID { get; set; } = -1;

    public int LocalID { get; set; } = -1;

    public bool IsAuthority => AuthorityID == -1 || AuthorityID == LocalID;

    public Session Session => _session;

    // local preview, also for private/offline worlds and guest joins. not saved or replicated
    public string? LocalThumbnailBase64 { get; set; }
    public string? PreviewThumbnailBase64 => LocalThumbnailBase64 ?? _session?.Metadata?.ThumbnailBase64;

    public IReadOnlyList<Uri> SessionURLs => (_session?.Metadata?.SessionURLs as IReadOnlyList<Uri>) ?? Array.Empty<Uri>();

    public SyncController SyncController { get; private set; } = null!;

    public LinkManager LinkManager { get; private set; } = null!;

    // authority side, made on first use so a world with no scripts carries nothing
    public Scripting.ScriptScheduler Scripts => _scripts ??= new Scripting.ScriptScheduler(this);

    internal Scripting.ScriptScheduler? ScriptsIfAny => _scripts;

    private Scripting.ScriptScheduler? _scripts;

    public ReferenceController ReferenceController { get; private set; } = null!;

    public WorkerManager Workers { get; private set; } = null!;

    public HookManager HookManager => _hookManager;

    public TrashBin TrashBin => _trashBin;

    public RefIDAllocator RefIDAllocator => _refIDAllocator;

    public HookTypeRegistry InstanceHookTypes => _hookTypes;

    public UpdateManager UpdateManager => _updateManager;

    public Audio.WorldAudioManager Audio { get; private set; } = null!;

    public User LocalUser { get; private set; } = null!;

    // clip-plane source from the local user's worn avatar, null = engine defaults. the head output reads it once a frame
    public Components.Avatar.IRenderSettingsSource? LocalUserRenderSettings
        => LocalUser is { IsDestroyed: false } user && user.Root is { IsDestroyed: false } root
            ? root.ActiveRenderSettings
            : null;

    public float TimeScale { get; set; } = 1.0f;

    // per-world clock = deltas raw/clamped/smoothed, total time, update index, FPS. read this, dont thread deltas
    // through call chains
    public WorldClock Time { get; } = new WorldClock();

    // seconds
    public double TotalTime => Time.TotalTime;

    // PHASE matched across peers reads SessionSeconds, not the world clock, zero per peer
    // or wall clock, only as close as the machines happen to be
    public SessionClock SessionClock { get; } = new SessionClock();

    public double SessionSeconds => SessionClock.SessionSeconds;

    public ulong SyncTick { get; private set; }

    // bumped on every authority state change
    public ulong StateVersion { get; private set; }

    public bool IsDestroyed { get; internal set; }

    public bool IsDisposed { get; private set; }

    // managed id of this worlds update thread, 0 before the first update. worlds get built on any loader thread
    // 0 matches no real id, unknown reads as not the world thread, the safe failure for a context switch -xlinka
    public int WorldThreadId { get; private set; }

    public bool IsOnWorldThread => WorldThreadId == Environment.CurrentManagedThreadId;

    // world thread AND inside the world hold, an update, a late update or before the world runs
    // world thread between updates isnt enough, the main loops context resumes awaits there outside any hold while the
    // sync thread may hold the world ffs -xlinka
    public bool IsInsideWorldHold => IsOnWorldThread && (_state != WorldState.Running || (_hookManager?.HeldByCurrentThread ?? false));

    // seconds
    public float LastDelta => Time.RawDelta;

    public string Name => WorldName?.Value ?? "Unknown";

    public bool IsFocused => _focus == WorldFocus.Focused;

    // this machines tracking reaches only a world nobody put behind another, overlays included for the dash
    // a world behind holds the last pose it got, fingers and face too -xlinka
    public bool TakesLiveTracking => _focus != WorldFocus.Background;

    public int UserCount => System.Threading.Volatile.Read(ref _userCount);

    public WorldFocus Focus
    {
        get => _focus;
        set
        {
            if (_focus == value) return;
            _focus = value;

            if (Hook is IWorldHook worldHook)
            {
                worldHook.ChangeFocus(value);
            }
        }
    }

    public WorldMetrics Metrics => _metrics;

<<<<<<< HEAD
	// authority also lifts a Social or Event freeze for the edit or Session tabs go dead, host included
	// lift = gates authored-content scope, root as source, authority-authored content only, scripts refuse to start -xlinka
	public IDisposable EnterConfigEdit()
	{
		var lockScope = WorldConfigEdit.Enter();
		var root = RootSlot;
		if (!IsAuthority || root == null || _dataModelPermissions == null)
			return lockScope;
		return new ConfigEditScope(lockScope, _dataModelPermissions.EnterAuthoredContentScope(root));
	}

	private sealed class ConfigEditScope : IDisposable
	{
		private IDisposable? _lock;
		private IDisposable? _authored;

		public ConfigEditScope(IDisposable lockScope, IDisposable authored)
		{
			_lock = lockScope;
			_authored = authored;
		}

		public void Dispose()
		{
			_authored?.Dispose();
			_authored = null;
			_lock?.Dispose();
			_lock = null;
		}
	}

	// authority creates it on first access. null on a client until synced, null-check client-side
	public WorldSettings Configuration
	{
		get
		{
			var root = RootSlot;
			if (root == null)
				return null!;
			var settings = root.GetComponent<WorldSettings>();
			if (settings == null && IsAuthority)
			{
				// engine attach of the world config goes inside the edit scope, attaching runs the ctor-seeded defaults through
				// locked members -xlinka
				using var configEdit = WorldConfigEdit.Enter();
				settings = root.AttachComponent<WorldSettings>();
				settings.SeededByEngine = true;
			}
			return settings!;
		}
	}

	public DataModelPermissionController DataModelPermissions => _dataModelPermissions;

	// created on demand on the authority, null on a client until synced
	// made inside the config edit or a world hosted Social or Event refuses it at start and never runs
	public WorldPermissionConfig PermissionConfig
	{
		get
		{
			var root = RootSlot;
			if (root == null)
				return null!;
			var config = root.GetComponent<WorldPermissionConfig>();
			if (config == null && IsAuthority)
			{
				using var configEdit = EnterConfigEdit();
				config = root.AttachComponent<WorldPermissionConfig>();
			}
			return config!;
		}
	}

	// PERMISSION GATE VIEW
	// every one is host-authoritative state a local client can't author -xlinka

	bool IPermissionWorldFacts.IsRunning => _state == WorldState.Running;

	IPermissionActor? IPermissionWorldFacts.LocalActor => LocalUser;

	IPermissionTarget? IPermissionWorldFacts.SlotRegistry => SlotRegistryElement;

	IPermissionTarget? IPermissionWorldFacts.FindTarget(ulong id)
		=> ReferenceController?.GetObjectOrNull(new RefID(id)) as IPermissionTarget
			?? (s_leavingSlot is { } leaving && leaving.ReferenceID.RawValue == id ? leaving : null);

	// already out of the id table by then, and the gate still has to see whose body it was part of -xlinka
	[ThreadStatic] private static Slot? s_leavingSlot;

	// batch under validation or null. set by SyncController in ValidateDeltaMessages, read only by BatchClaimsGrab
	// a grab is several records in one batch, all judged before any decode, holder checks see pre-batch state, a pickup
	// needs post-batch -xlinka
	internal Networking.Sync.BinaryMessageBatch? ValidatingBatch { get; set; }

	// true when the batch under validation also has a record making this actor the holder of that grabbable
	// peeks at another record in the same stream so it saves and restores the shared reader position, the caller is
	// mid-record and decode re-seeks by offset -xlinka
	bool IPermissionWorldFacts.BatchClaimsGrab(IPermissionGrabSurface surface, IPermissionActor actor)
	{
		var batch = ValidatingBatch;
		if (batch == null || surface == null || actor is not User claimant)
			return false;

		var holderCarrier = surface as Components.IGrabHolderSurface
			?? (surface as Slot)?.GrabSurface as Components.IGrabHolderSurface;
		if (holderCarrier == null || (holderCarrier is Component holderComponent && holderComponent.IsDestroyed))
			return false;

		int index = batch.FindDataRecordIndex(holderCarrier.GrabHolderRefId);
		if (index < 0)
			return false;

		var reader = batch.SeekDataRecord(index);
		var stream = reader.BaseStream;
		if (!stream.CanSeek)
			return false;

		long resume = stream.Position;
		RefID claimed;
		try
		{
			claimed = new RefID(reader.ReadUInt64());
		}
		catch (Exception)
		{
			// a truncated record proves nothing, the record itself gets judged separately
			return false;
		}
		finally
		{
			stream.Position = resume;
		}

		return ReferenceController?.GetObjectOrNull(in claimed) is Components.Interaction.Grabber grabber
			&& !grabber.IsDestroyed
			&& ReferenceEquals(grabber.OwningUser, claimant);
	}

	// PERSISTENCE
	// permissions arent serialized, runtime policy derived from ownership and authority

	private const int WorldFormatVersion = 1;

	// real save so On Saving runs first and what it sets gets written
	// the content hash below is not a save and runs nothing
	public DataTreeDictionary SaveWorld()
	{
		Scripting.ScriptLifecycle.Saving(this, RootSlot);
		return SaveWorld(new ReferenceTranslator());
	}

	// references numbered from RefIDs so an unchanged world hashes the same. equal hashes, saving writes nothing new
	public byte[] ContentHash()
		=> System.Security.Cryptography.SHA256.HashData(DataTreeConverter.SaveToBytes(SaveWorld(ReferenceTranslator.Numbered())));

	private byte[]? _savedContent;

	public void MarkContentSaved() => _savedContent = ContentHash();

	// taken after a moment, first update still settles spawn assembler and mesh bounds stuff that reads as edits
	// a save landing first took its own baseline, this one stands down
	public void MarkContentSavedWhenSettled()
		=> RunInSeconds(2f, () =>
		{
			if (_savedContent == null && !IsDisposed)
				MarkContentSaved();
		});

	// hashes the whole world, occasional check, not every frame. a change undone again counts as nothing
	public bool HasUnsavedChanges()
		=> !IsSessionStartPending && (_savedContent == null || !ContentHash().AsSpan().SequenceEqual(_savedContent));

	public string? SavedItemId
	{
		get => _savedItemId;
		set
		{
			if (_savedItemId == value)
				return;
			_savedItemId = value;
			// bans go by the record, a first save takes the ones this session already made along
			if (IsAuthority)
				Security.BanManager.KeyOf(this);
			Session?.RefreshWorldClaim();
		}
	}
	private string? _savedItemId;

	// published world opened on this machine, id, listing ticket, mature flag
	// local only, never in the save, the id belongs to the record not the file
	public string? PublishedWorldId { get; private set; }
	public string? PublishedWorldTicket { get; private set; }
	public bool PublishedWorldMature { get; private set; }

	public void SetPublishedWorld(string worldId, string ticket, bool mature)
	{
		PublishedWorldId = worldId;
		PublishedWorldTicket = ticket;
		PublishedWorldMature = mature;
		if (IsAuthority)
			Security.BanManager.KeyOf(this);
		Session?.RefreshWorldClaim();
	}

	// 18+ if the published world is mature or the host marked the session. GetComponent on the root, attaches nothing
	public bool SessionMature => PublishedWorldMature || RootSlot?.GetComponent<WorldSettings>()?.Mature.Value == true;

	// covers from before the file loads until the host's 18+ pick lands in WorldSettings
	internal bool LoadsAsMature { get; set; }

	public string? ListingWorldId => PublishedWorldId ?? (string.IsNullOrEmpty(_savedItemId) ? null : "L-" + _savedItemId);

	// minted locally, never on the wire, so no host can claim another sessions. see AccessWorld
	public string SessionAccessId => _sessionAccessId ??= Networking.Web.AccessWorld.SessionPrefix + Guid.NewGuid().ToString("N");
	private string? _sessionAccessId;

	// a guest's world id as the session directory listed it for the session joined, never what the host says. null
	// when the join came any other way, a LAN find, an invite or a link. see AccessWorld - xlinka
	public string? JoinedWorldId { get; internal set; }

	public string? SavedItemAccount { get; set; }
	public string? SavedItemName { get; set; }
	// name the session was hosted under if it had its own. lasts the session, saves write it and a first save names the
	// item with it
	public string? OwnWorldName { get; set; }
	public string? SavedItemFolder { get; set; }
	// group or sharer owning the item, null when it's the account's own
	public string? SavedItemOwner { get; set; }
	// item version this world stands on, from opening it or this machine's last save. null = unknown, a save goes over
	// whatever is there
	public long? SavedItemVersion { get; set; }

	private DataTreeDictionary SaveWorld(ReferenceTranslator translator)
	{
		// bones a chain swings here go in at rest, a swinging tail isnt an unsaved change either -xlinka
		var control = new SaveControl(RootSlot, translator) { SwungBones = Components.SpringChain.RestForSave(this) };

		// another account's protected objects stay out of this account's save, broken ones too
		Security.ItemSeals.LeaveOutOfWorldSave(this, control);

		// reserve ids for every referenced member before serializing or a plain ref only resolves on load if its target was written first
		control.TrackReferencedAssets();
		LeftOutParts.Name(this, control);
		control.ReserveSubtreeIdentities(RootSlot);
		var kept = new List<Component>();
		var carried = new List<Slot>();
		control.CollectUnsavedAssets(RootSlot, kept, carried);
		foreach (var slot in carried)
			control.ReserveSubtreeIdentities(slot);
		foreach (var asset in kept)
			control.ReserveWorkerIdentities(asset);

		// tree first so type versions are collected before they're stored
		var rootNode = RootSlot.Save(control);
		LeftOutParts.PutBack(this, rootNode, control);

		DataTreeList? carriedNode = null;
		if (carried.Count > 0)
		{
			carriedNode = new DataTreeList();
			foreach (var slot in carried)
				carriedNode.Add(slot.SaveDetached(control));
		}
		DataTreeList? keptNode = null;
		if (kept.Count > 0)
		{
			keptNode = new DataTreeList();
			foreach (var asset in kept)
				keptNode.Add(WorkerSaveLoad.SaveWorker(asset, control));
		}

		var dictionary = new DataTreeDictionary();
		dictionary.Add("FormatVersion", WorldFormatVersion);
		dictionary.Add("Name", OwnWorldName ?? WorldName.Value);

		var typeVersions = new DataTreeDictionary();
		control.StoreTypeVersions(typeVersions);
		dictionary.Add("TypeVersions", typeVersions);

		dictionary.Add("Root", rootNode);
		if (carriedNode != null)
			dictionary.Add(KeptSlotsKey, carriedNode);
		if (keptNode != null)
			dictionary.Add(KeptAssetsKey, keptNode);
		return dictionary;
	}

	private const string KeptAssetsKey = "Assets";
	private const string KeptSlotsKey = "Dependencies";
	private const string KeptAssetsSlotName = "Kept Assets";

	private void LoadKeptAssets(DataTreeDictionary dictionary, LoadControl control)
	{
		var slots = dictionary.TryGetList(KeptSlotsKey);
		var assets = dictionary.TryGetList(KeptAssetsKey);
		if ((slots?.Children.Count ?? 0) == 0 && (assets?.Children.Count ?? 0) == 0)
			return;
		var holder = RootSlot.FindChildOrAdd(KeptAssetsSlotName);
		if (slots != null)
		{
			foreach (var entry in slots.Children)
				holder.AddSlot(string.Empty).Load(entry, control);
		}
		if (assets != null)
			holder.AttachSavedComponents(assets, control);
	}

	public void LoadWorld(DataTreeDictionary dictionary)
	{
		using var configEdit = WorldConfigEdit.Enter();
		var translator = new ReferenceTranslator();
		var control = new LoadControl(this, translator);
		var leftOut = LeftOutParts.Take(this, dictionary);

		try
		{
			if (dictionary.TryGetDictionary("TypeVersions") is { } typeVersions)
				control.LoadTypeVersions(typeVersions);

			if (dictionary.ContainsKey("Name"))
				WorldName.Value = dictionary.ExtractOrDefault("Name", WorldName.Value);

			if (dictionary.TryGetNode("Root") is { } rootNode)
				RootSlot.Load(rootNode, control);
			LoadKeptAssets(dictionary, control);

			// loaded into a running authority world so re-apply the modes preset, otherwise StartRunning does it
			if (_state == WorldState.Running && IsAuthority)
			{
				WorldModePermissions.Apply(this, Mode);
				RootSlot?.GetComponent<WorldPermissionConfig>()?.Republish();
			}
		}
		finally
		{
			// always resolve deferred refs and report leftovers, even after a throw, or a partial load leaves dangling waiters
			// the throw still reaches WorldStorage.LoadFromFile so it can fall back to the template
			control.FinishLoad();
			SettleLeftOut(leftOut, dictionary, control);
		}
	}

	// runs on a half loaded world too, parts whose parents made it in are kept
	private void SettleLeftOut(List<(string Parent, DataTreeNode Part)>? leftOut, DataTreeDictionary dictionary, LoadControl control)
	{
		if (leftOut == null)
			return;
		try
		{
			int parts = LeftOutParts.Settle(this, leftOut, dictionary, control);
			LumoraLogger.Log($"18+: {parts} part(s) left out of '{Name}', this session isn't 18+");
			if (parts > 0)
				MatureContent.TellLeftOutOnArrival(this, parts);
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"18+: keeping the parts left out of '{Name}' failed, a save of this world would lose them: {ex}");
		}
	}

	public const double StagedLoadBudgetMs = 6.0;

	public static long StagedBudgetTicks => (long)(StagedLoadBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);

	private Func<bool>? _stagedLoad;
	private Func<int>? _stagedLeft;
	private int _stagedLoadCount;

	public void BeginStagedWork(Func<bool> bite, Func<int>? left = null)
	{
		_stagedLoadCount = 0;
		_stagedLeft = left;
		_stagedLoad = bite;
	}

	// staged work done so far, for the loading line
	public void CountStagedWork(int done) => _stagedLoadCount += done;

	public bool IsStagedLoading => _stagedLoad != null;
	public int StagedLoadCount => _stagedLoadCount;

	public int StagedLoadLeft => _stagedLoad != null && _stagedLeft != null ? _stagedLeft() : -1;

	// one bite, true when nothing is left. a bite that throws ends the load
	public bool StepStagedLoad()
	{
		var bite = _stagedLoad;
		if (bite == null)
			return true;
		bool done = true;
		try
		{
			done = bite();
		}
		finally
		{
			if (done)
			{
				_stagedLoad = null;
				_stagedLeft = null;
			}
		}
		return done;
	}

	public void BeginStagedLoad(DataTreeDictionary dictionary, Action<bool>? whenDone = null)
	{
		var control = new LoadControl(this, new ReferenceTranslator());
		var later = new Queue<(Slot Slot, DataTreeNode Node)>();
		var leftOut = LeftOutParts.Take(this, dictionary);
		bool started = false;
		BeginStagedWork(() =>
		{
			bool whole = false;
			try
			{
				using var configEdit = WorldConfigEdit.Enter();
				long until = System.Diagnostics.Stopwatch.GetTimestamp() + StagedBudgetTicks;
				if (!started)
				{
					started = true;
					if (dictionary.TryGetDictionary("TypeVersions") is { } typeVersions)
						control.LoadTypeVersions(typeVersions);
					if (dictionary.ContainsKey("Name"))
						WorldName.Value = dictionary.ExtractOrDefault("Name", WorldName.Value);
					if (dictionary.TryGetNode("Root") is { } rootNode)
						RootSlot.LoadShallow(rootNode, control, later);
				}
				while (later.Count > 0 && System.Diagnostics.Stopwatch.GetTimestamp() < until)
				{
					var (slot, node) = later.Dequeue();
					if (!slot.IsDestroyed)
						slot.LoadShallow(node, control, later);
					CountStagedWork(1);
				}
				if (later.Count > 0)
					return false;
				LoadKeptAssets(dictionary, control);
				if (_state == WorldState.Running && IsAuthority)
				{
					WorldModePermissions.Apply(this, Mode);
					RootSlot?.GetComponent<WorldPermissionConfig>()?.Republish();
				}
				whole = true;
			}
			catch (Exception ex)
			{
				LumoraLogger.Error($"World: loading '{Name}' failed: {ex}");
			}
			// done whole or not, refs resolve and leftovers get reported either way, same as LoadWorld
			control.FinishLoad();
			SettleLeftOut(leftOut, dictionary, control);
			whenDone?.Invoke(whole);
			return true;
		}, () => later.Count);
	}

	public string GetDiagnostics()
	{
		var sb = new System.Text.StringBuilder();
		sb.AppendLine($"World: {Name}");
		sb.AppendLine($"State: {State}");
		sb.AppendLine($"SessionID: {SessionID?.Value ?? "N/A"}");
		sb.AppendLine($"IsAuthority: {IsAuthority}");
		sb.AppendLine($"Users: {UserCount}");
		sb.AppendLine($"TotalTime: {TotalTime:F2}s");
		sb.AppendLine($"SyncTick: {SyncTick}");
		sb.AppendLine($"StateVersion: {StateVersion}");
		sb.AppendLine($"Metrics: {_metrics}");
		return sb.ToString();
	}

	internal void UpdateMetrics()
	{
		_metrics.SlotCount = RootSlot?.GetDescendants(true).Count() ?? 0;
		_metrics.ComponentCount = RootSlot?.GetDescendants(true).Sum(s => s.ComponentCount) ?? 0;
		_metrics.RefIDsAllocated = ReferenceController?.ObjectCount ?? 0;
	}

	public event Action<Slot> OnSlotAdded = null!;

	public event Action<Slot> OnSlotRemoved = null!;

	public World()
	{
		WorldName = new Sync<string>(null, "New World");
		SessionID = new Sync<string>(null, Guid.NewGuid().ToString());
		_hookManager = new HookManager(this);
		_trashBin = new TrashBin(this);
		_refIDAllocator = new RefIDAllocator(this);
		_hookTypes = new HookTypeRegistry();
		_updateManager = new UpdateManager(this);
		_dataModelPermissions = new DataModelPermissionController(this);
		_dataModelPermissions.AddRule(new WorldConfigProtectionRule(this));
		_dataModelPermissions.AddRule(new WorldRootProtectionRule(this));
		_dataModelPermissions.AddRule(new UserPartProtectionRule());
		_dataModelPermissions.AddRule(new AvatarEditProtectionRule(this));
		_dataModelPermissions.AddRule(new PackageMarkRule());
		_dataModelPermissions.AddRule(new ItemInfoRule(this));
		_dataModelPermissions.AddRule(new SimulatedBodyRule(this));
		Audio = new Audio.WorldAudioManager(this);

		int length = Enum.GetValues(typeof(WorldEvent)).Length;
		_worldEventReceivers = new List<IWorldEventReceiver>[length];
		for (int i = 0; i < length; i++)
		{
			_worldEventReceivers[i] = new List<IWorldEventReceiver>();
		}
	}

	// only the userspace bootstrap sets this. names, focus, local slot ids, saves, network data and assigning
	// WorldManager.UserspaceWorld can't grant it
	public bool IsUserspace { get; private init; }

	internal static World CreateUserspace(Engine engine, Action<World> init)
		=> CreateLocalWorld(engine, "Userspace", init, userspace: true);

	public static World LocalWorld(Engine engine, string name, Action<World> init = null!)
		=> CreateLocalWorld(engine, name, init, userspace: false);

	private static World CreateLocalWorld(Engine engine, string name, Action<World> init, bool userspace)
	{
		var world = new World { IsUserspace = userspace };
		world.WorldName.Value = name;
		world.AuthorityID = -1; // local-only, no authority
		world.LocalID = -1;
		world.IsDestroyed = false;
		world.IsDisposed = false;

		world.Initialize();

		// init callback first so event receivers like UserSpawnPoint are registered
		init?.Invoke(world);

		// fires OnUserJoined, UserSpawnPoint is ready by now
		world.CreateHostUser("LocalUser");

		world.StartRunning();
		LumoraLogger.Log($"Local world '{name}' created and started");

		return world;
	}

	public static World StartSession(Engine engine, string name, ushort port, string hostUserName = null!, Action<World> init = null!)
	{
		return StartSession(engine, name, port, hostUserName, SessionVisibility.Private, 16, init);
	}

	public static World StartSession(
		Engine engine,
		string name,
		ushort port,
		string hostUserName,
		SessionVisibility visibility,
		int maxUsers = 16,
		Action<World> init = null!)
	{
		var world = BeginSession(name, port, hostUserName, visibility, maxUsers);

		// init callback first so event receivers like UserSpawnPoint are registered
		init?.Invoke(world);

		world.CompleteSessionStart(name, port, hostUserName, visibility);
		return world;
	}

	// data model, config and network listener, before any content exists
	// split from StartSession so a saved world's payload can be prepared off-thread before CompleteSessionStart -xlinka
	private static World BeginSession(
		string name,
		ushort port,
		string hostUserName,
		SessionVisibility visibility,
		int maxUsers)
	{
		var world = new World();
		world.WorldName.Value = name;
		world.AuthorityID = 0; // this instance is authority
		world.LocalID = 0;
		world.IsDestroyed = false;
		world.IsDisposed = false;

		world.Initialize();

		// engine path, seeds the config inside the edit scope -xlinka
		using (WorldConfigEdit.Enter())
		{
			world.Configuration.MaxUsers.Value = global::System.Math.Max(1, maxUsers);
			world.Configuration.AllowJoin.Value = true;
			world.Configuration.IsPublic.Value = visibility == SessionVisibility.Public;
			world.Configuration.AccessLevel.Value = visibility switch
			{
				SessionVisibility.LAN => WorldAccessLevel.LAN,
				SessionVisibility.Contacts => WorldAccessLevel.Contacts,
				SessionVisibility.Public => WorldAccessLevel.Anyone,
				_ => WorldAccessLevel.Private,
			};
		}

		var metadata = new SessionMetadata
		{
			Name = name,
			HostUsername = hostUserName ?? Environment.MachineName,
			HostMachineId = Environment.MachineName,
			Visibility = visibility,
			MaxUsers = world.Configuration.MaxUsers.Value
		};

		// creates the LNL listener, no user yet
		world.StartSessionNetwork(port, metadata);

		world.SessionID.Value = world._session?.Metadata?.SessionId ?? SessionIdentifier.Generate();

		return world;
	}

	private void CompleteSessionStart(string name, ushort port, string hostUserName, SessionVisibility visibility)
	{
		// after the content is in, so the hosted name wins over one a loaded save carried -xlinka
		if (!string.IsNullOrWhiteSpace(name) && Configuration is { } config)
		{
			using (WorldConfigEdit.Enter())
				config.SessionName.Value = name;
		}
		// always this session's id, overriding one a loaded save carried from its last host
		if (Configuration is { } settings)
		{
			using (WorldConfigEdit.Enter())
				settings.SessionId.Value = _session?.Metadata?.SessionId ?? string.Empty;
		}

		CreateHostUser(hostUserName);

		StartRunning();
		LumoraLogger.Log($"Session '{name}' started on port {port} with visibility {visibility}");
	}

	// payload runs on a task so no world access in it. world stays pre-Running till it lands -xlinka
	public static World StartSessionDeferred<T>(
		Engine engine,
		string name,
		ushort port,
		string hostUserName,
		SessionVisibility visibility,
		int maxUsers,
		Func<T> prepare,
		Action<World, T> integrate)
	{
		var world = BeginSession(name, port, hostUserName, visibility, maxUsers);
		var payload = Task.Run(prepare);
		bool integrated = false;
		bool loaded = false;

		world._pendingSessionStart = () =>
		{
			if (!integrated)
			{
				if (!payload.IsCompleted)
					return false;

				T value = default!;
				try
				{
					value = payload.GetAwaiter().GetResult();
				}
				catch (Exception ex)
				{
					LumoraLogger.Error($"World: preparing '{name}' failed: {ex}");
				}

				// platform node creation is collected, not run, so integrating the tree costs data model work only
				// nodes get built below a bite per frame with the world held pre-Running. a staged load keeps collecting until
				// its last bite
				world.BeginDeferredHookCreation();
				try
				{
					integrate(world, value);
				}
				catch (Exception ex)
				{
					// the world is already registered here, so log and keep an empty live world. bubbling up would leave a zombie -xlinka
					LumoraLogger.Error($"World: integrating '{name}' failed: {ex}");
				}

				integrated = true;
			}

			if (!loaded)
			{
				bool done;
				try
				{
					done = world.StepStagedLoad();
				}
				catch (Exception ex)
				{
					LumoraLogger.Error($"World: loading '{name}' failed: {ex}");
					done = true;
				}
				if (!done)
					return false;
				loaded = true;
				world.EndDeferredHookCreation();
			}

			if (!world.DrainDeferredHookCreations())
				return false;

			// cleared before Running so Running handlers see a fully loaded world
			world._pendingSessionStart = null;
			world.CompleteSessionStart(name, port, hostUserName, visibility);
			return true;
		};

		return world;
	}

	// deferred start still waiting on its payload. no host user yet, so don't focus or tick it
	public bool IsSessionStartPending => _pendingSessionStart != null;

	// the world manager calls it once a frame on the world thread. public like Update, a tick entry point, not for components
	public void TickPendingSessionStart()
	{
		var pending = _pendingSessionStart;
		if (pending == null)
			return;

		if (IsDestroyed || IsDisposed)
		{
			_pendingSessionStart = null;
			return;
		}

		try
		{
			if (pending())
				_pendingSessionStart = null;
		}
		catch (Exception ex)
		{
			_pendingSessionStart = null;
			LumoraLogger.Error($"World: deferred session start failed: {ex}");
		}
	}

	public static World JoinSession(Engine engine, string name, Uri address)
	{
		var world = new World();
		world.WorldName.Value = name;
		world.SessionID.Value = "Unknown"; // will be set by server
		world.AuthorityID = 0; // server is authority
		world.LocalID = -1; // will be assigned by server
		world.IsDestroyed = false;
		world.IsDisposed = false;

		// client init, LOCAL RefID space so ids don't collide with the host's authority ids
		world.Initialize(isAuthority: false);

		world.JoinSession(address);

		// goes Running once the connection succeeds
		LumoraLogger.Log($"Joining session at {address}");

		return world;
	}

	public static async Task<World?> JoinSessionAsync(Engine engine, string name, Uri address)
	{
		var world = new World();
		world.WorldName.Value = name;
		world.SessionID.Value = "Unknown"; // will be set by server
		world.AuthorityID = 0; // server is authority
		world.LocalID = -1; // will be assigned by server
		world.IsDestroyed = false;
		world.IsDisposed = false;

		// client init, LOCAL RefID space so ids don't collide with the host's authority ids
		world.Initialize(isAuthority: false);

		var joined = await world.JoinSessionAsync(address);
		if (!joined)
		{
			return null;
		}

		LumoraLogger.Log($"Joining session at {address}");
		return world;
	}

	public void Initialize(bool isAuthority = true)
	{
		if (_state != WorldState.Created) return;

		_initState = InitializationState.Created;
		InitializationFailureReason = "";
		LumoraLogger.Debug($"World initializing data model (isAuthority={isAuthority})");

		// create reference controller BEFORE anything else
		ReferenceController = new ReferenceController(this);

		// sync controller next, needs no RefID
		SyncController = new SyncController(this);
		LumoraLogger.Debug("SyncController initialized");

		LinkManager = new LinkManager(this);
		LumoraLogger.Debug("LinkManager initialized");

		// needs SyncController up so the type index table registers for replication
		Workers = new WorkerManager(this);

		// replicators get the same RefIDs on client and host
		_slotCollection = new Networking.Sync.ReplicatedSlotCollection();
		_slotCollection.Initialize(this, null);
		_userCollection = new Networking.Sync.ReplicatedUserCollection();
		_userCollection.Initialize(this, null);
		LumoraLogger.Debug($"Network Collection initialized: SlotCollection={_slotCollection.ReferenceID}, UserCollection={_userCollection.ReferenceID}");

		// clients make shared structures like RootSlot in authority RefID space so incoming ParentSlotRef and other refs
		// resolve
		// local-only structures use LocalAllocationBlockBegin where theyre made
		if (!isAuthority)
		{
			LumoraLogger.Debug("Client: Using authority RefID space for shared world structures");
		}

		// authority RefID space on host and client
		RootSlot = new Slot();
		RootSlot.SlotName.Value = "Root";
		RootSlot.Initialize(this);
		// first thing on guest and host, even an empty worlds root cant be disabled, moved or destroyed -xlinka
		RootSlot.MarkAsWorldRoot();
		RegisterSlot(RootSlot);

		// WorldDriver owns scene attachment, World never touches scene nodes - xlinka

		// network starts via StartSession() or JoinSession(), never automatically

		// clients never go Running here, they wait for the full state. only local/authority worlds go Running immediately
		if (_slotCollection != null && _slotCollection.IsInInitPhase)
		{
			_slotCollection.EndInitPhase();
		}
		if (_userCollection != null && _userCollection.IsInInitPhase)
		{
			_userCollection.EndInitPhase();
		}
		LumoraLogger.Log($"World '{WorldName.Value}' initialized successfully - state={_state}, initState={_initState}");
	}

	public Slot GetOrCreateUsersSlot()
	{
		var usersSlot = FindSlotsByTag("UserRoot").FirstOrDefault();

		if (usersSlot == null)
		{
			usersSlot = RootSlot.AddSlot("Users");
			usersSlot.Tag.Value = "UserRoot";
			LumoraLogger.Debug("Created Users container slot in world");
		}

		// no UserRootPart here, the users container is a plain parent. each user gets one from UserSpawnPoint

		return usersSlot;
	}


	internal void RegisterSlot(Slot slot)
	{
		if (slot == null) return;

		// InitializeFromReplicator may have registered it already
		if (!ReferenceController.ContainsObject(slot.ReferenceID))
		{
			ReferenceController?.RegisterObject(slot);
		}
		Metrics.SlotCount++;
		if (_heldReactions is { } held && _heldReactionsThread == Environment.CurrentManagedThreadId)
			held.Slots.Add(slot);

		if (!slot.IsLocalElement && _slotCollection != null && !_slotCollection.ContainsKey(slot.ReferenceID))
		{
			_slotCollection.Add(slot.ReferenceID, slot, isNewlyCreated: true, skipSync: false);
		}

		if (!string.IsNullOrEmpty(slot.Tag.Value))
		{
			if (!_slotsByTag.TryGetValue(slot.Tag.Value, out var slots))
			{
				slots = new List<Slot>();
				_slotsByTag[slot.Tag.Value] = slots;
			}
			slots.Add(slot);
		}

		if (slot.IsRootSlot)
		{
			_rootSlots.Add(slot);
		}

		OnSlotAdded?.Invoke(slot);
	}

	internal void UnregisterSlot(Slot slot)
	{
		if (slot == null) return;

		ReferenceController?.UnregisterObject(slot.ReferenceID);
		Metrics.SlotCount--;

		if (!slot.IsLocalElement)
		{
			var outer = s_leavingSlot;
			s_leavingSlot = slot;
			try
			{
				_slotCollection?.Remove(slot.ReferenceID);
			}
			finally
			{
				s_leavingSlot = outer;
			}
		}

		if (!string.IsNullOrEmpty(slot.Tag.Value))
		{
			if (_slotsByTag.TryGetValue(slot.Tag.Value, out var slots))
			{
				slots.Remove(slot);
			}
		}

		_rootSlots.Remove(slot);
		OnSlotRemoved?.Invoke(slot);
	}

	internal void RegisterComponent(Component component)
	{
		if (component == null) return;
		if (!ReferenceController.ContainsObject(component.ReferenceID))
		{
			ReferenceController?.RegisterObject(component);
		}
		Metrics.ComponentCount++;
	}

	internal void UnregisterComponent(Component component)
	{
		if (component == null) return;
		ReferenceController?.UnregisterObject(component.ReferenceID);
		Metrics.ComponentCount--;
	}

	public IEnumerable<KeyValuePair<RefID, IWorldElement>> GetAllElements()
	{
		return ReferenceController?.AllObjects ?? Array.Empty<KeyValuePair<RefID, IWorldElement>>();
	}

	public IWorldElement FindElement(RefID refID)
	{
		return (ReferenceController?.GetObjectOrNull(refID)) ?? null!;
	}

	public IWorldElement FindElement(ulong refID)
	{
		return FindElement(new RefID(refID));
	}

	public IWorldElement TryRetrieveFromTrash(ulong tick, RefID id)
	{
		return (ReferenceController?.TryRetrieveFromTrash(tick, id)) ?? null!;
	}

	public IEnumerable<Slot> FindSlotsByTag(string tag)
	{
		if (_slotsByTag.TryGetValue(tag, out var slots))
		{
			return slots.ToArray();
		}
		return Array.Empty<Slot>();
	}

	public Slot FindSlotByName(string name)
	{
		return FindSlotByNameRecursive(RootSlot, name);
	}

	private Slot FindSlotByNameRecursive(Slot slot, string name)
	{
		if (slot.SlotName.Value == name)
			return slot;

		foreach (var child in slot.Children)
		{
			var found = FindSlotByNameRecursive(child, name);
			if (found != null) return found;
		}
		foreach (var child in slot.LocalChildren)
		{
			var found = FindSlotByNameRecursive(child, name);
			if (found != null) return found;
		}

		return null!;
	}

	public void DestroyWorld()
	{
		if (_state == WorldState.Destroyed) return;

		LumoraLogger.Log($"Destroying world '{WorldName.Value}'...");

		_state = WorldState.Destroyed;

		foreach (var slot in _rootSlots.ToArray())
		{
			slot.Destroy();
		}

		_slotsByTag.Clear();
		_rootSlots.Clear();
		_users.Clear();
		System.Threading.Volatile.Write(ref _userCount, 0);

		_hookManager?.Dispose();

		ReferenceController?.Reset();

		// WorldDriver owns scene cleanup - xlinka
	}

	public void AddUser(User user)
	{
		if (user == null) return;

		// host rejects banned users, never ban-checks its own user
		if (IsAuthority && LocalUser != null && user != LocalUser
			&& Security.BanManager.IsBanned(user.AccountId?.Value, user.MachineID?.Value, this))
		{
			LumoraLogger.Warn($"Rejecting banned user '{user.UserName.Value}'");
			return;
		}

		lock (_users)
		{
			if (!_users.Contains(user))
			{
				_users.Add(user);
				System.Threading.Volatile.Write(ref _userCount, _users.Count);
				_rosterChanges.Enqueue((user, true));
				// the User ctor may have registered it already
				if (!ReferenceController.ContainsObject(user.ReferenceID))
				{
					ReferenceController?.RegisterObject(user);
				}

				if (_userCollection != null && !_userCollection.ContainsKey(user.ReferenceID))
				{
					using (EnterUserListScope())
						_userCollection.Add(user.ReferenceID, user, isNewlyCreated: true, skipSync: false);
				}

				// a peer's user copy exists before its fields decode, so the name can be empty here
				if (string.IsNullOrEmpty(user.UserName.Value))
					LumoraLogger.Debug($"User added to world: (name still decoding) {user.ReferenceID}");
				else
					LumoraLogger.Log($"User added to world: {user.UserName.Value} {user.ReferenceID}");

				if (IsAuthority)
				{
					TriggerUserJoinedEvent(user);
				}

				_session?.OnUserCountChanged(_users.Count);
			}
		}
	}

	internal void AddUserToCollection(User user, RefID id, bool isNewlyCreated)
	{
		if (user == null || _userCollection == null)
		{
			return;
		}

		if (!_userCollection.ContainsKey(id))
		{
			using (EnterUserListScope())
				_userCollection.Add(id, user, isNewlyCreated, skipSync: false);
		}
	}

	// user list sits outside the Social/Event freeze, under it joiners are turned away and leavers never removed
	// only the list operation runs in the scope, joined and left events are queued and run outside it -xlinka
	private IDisposable? EnterUserListScope() => IsAuthority ? _dataModelPermissions?.EnterSystemBypass() : null;

	internal IDisposable? EnterHostRigScope(Slot? under)
	{
		if (HostItemByte == 0 || under == null || under.IsDestroyed || LocalUser is not { } host || !ReferenceEquals(under.ActiveUser, host))
			return null;
		return EnterLocalUserAllocation();
	}

	internal byte HostItemByte => _hostItemByte != 0 && IsAuthority && _dataModelPermissions.SocialLock ? _hostItemByte : (byte)0;

	public void RemoveUser(User user)
	{
		if (user == null) return;

		lock (_users)
		{
			bool removed = _users.Remove(user);
			if (removed)
				_rosterChanges.Enqueue((user, false));
			System.Threading.Volatile.Write(ref _userCount, _users.Count);
			ReferenceController?.UnregisterObject(user.ReferenceID);

			bool listed;
			using (EnterUserListScope())
				listed = _userCollection?.Remove(user.ReferenceID) ?? false;

			// user list calls UnregisterUser back here so a leave arrives twice, only the removing call goes on
			if (!removed && !listed)
				return;

			LumoraLogger.Log($"User removed from world: {user.UserName.Value}");

			// authority only, host handles user lifecycle events
			if (IsAuthority)
			{
				var userByte = user.AllocationID.Value;
				if (!RefIDConstants.IsValidUserByte(userByte))
					userByte = user.ReferenceID.GetUserByte();

				// the item byte leaves with its user, same as the join byte
				var itemByte = user.ItemAllocationID.Value;
				if (RefIDConstants.IsValidUserByte(itemByte) && itemByte != userByte)
				{
					ReferenceController?.PurgeUserByte(itemByte);
					_refIDAllocator?.ReleaseUserAllocation(itemByte);
					if (itemByte == _hostItemByte)
						_hostItemByte = 0;
				}

				// purge ALL of this users objects, streams, body slots, from the RefID registry not only the User
				// leftovers stay registered and the next joiner on this byte collides, "RefID collision! User[NNN]:... already
				// registered" -xlinka
				ReferenceController?.PurgeUserByte(userByte);

				// released bytes stay reserved for their session owner and can be reclaimed only by the authority.
				// never reuse another owner's byte while any of their objects remain - xlinka
				if (!HandOnToSameHolder(user, userByte))
					_refIDAllocator?.ReleaseUserAllocation(userByte);

				LinkManager?.ScheduleGrantRecheck();

				TriggerUserLeftEvent(user);
			}

			_session?.OnUserCountChanged(_users.Count);
		}
	}

	// holder is still here on another visit, a rejoin before this one timed out or a second machine on the same account,
	// with no item byte, so this byte becomes it and what was made in it stays theirs. caller holds _users -xlinka
	private bool HandOnToSameHolder(User leaver, byte userByte)
	{
		var holder = _refIDAllocator?.HolderOf(userByte);
		if (string.IsNullOrEmpty(holder))
			return false;
		for (int i = 0; i < _users.Count; i++)
		{
			var other = _users[i];
			if (ReferenceEquals(other, leaver) || other.IsDestroyed || other.ItemAllocationID.Value != 0
				|| RefIDAllocator.HolderKey(other.AccountId.Value, other.MachineID.Value) != holder)
				continue;
			using (EnterUserListScope())
				other.ItemAllocationID.Value = userByte;
			LumoraLogger.Log($"User byte {userByte} stays with '{other.UserName.Value}', the same person on another visit");
			return true;
		}
		return false;
	}

	internal void RegisterUser(User user) => AddUser(user);

	internal void UnregisterUser(User user) => RemoveUser(user);

	public void SetLocalUser(User user)
	{
		if (user == null)
		{
			LumoraLogger.Warn("SetLocalUser(null) ignored.");
			return;
		}

		// one-shot, first valid assignment wins. the SAME user again is a quiet no-op, grant claim and User.Initialize race
		// to set it
		// a DIFFERENT user is a bug, mismatched grant or wrong RefID, rejected loudly, the actor never gets repointed -xlinka
		if (_localUserSet)
		{
			if (!ReferenceEquals(LocalUser, user))
				LumoraLogger.Error($"SetLocalUser called again with a DIFFERENT user " +
					$"(have '{LocalUser?.UserName.Value}' {LocalUser?.ReferenceID}, got '{user.UserName.Value}' {user.ReferenceID}). Ignoring.");
			return;
		}

		_localUserSet = true;
		LocalUser = user;

		if (user.UserPlatform.Value != Engine.CurrentPlatform)
			user.UserPlatform.Value = Engine.CurrentPlatform;


		// clients decode streams AFTER SetLocalUser during FullBatch, so StartRunning configures them
		if (_state == WorldState.Running)
			user.ConfigureLocalTrackingStreams();

		AddUser(user);
		LumoraLogger.Debug($"Local user set: {user.UserName.Value}");

		// no-op till the allocation byte resolves, the spawn driver retries if AllocationID hasnt synced -xlinka
		InitializeAllocationForLocalUser();

		// client only, the host fires joined for every user through AddUser so firing here too double-fires -xlinka
		if (!IsAuthority)
			TriggerUserJoinedEvent(user);
	}

	private byte ResolveOwnedAllocationByte()
	{
		var u = LocalUser;
		if (IsAuthority)
		{
			byte own = HostItemByte;
			return own != 0 ? own : RefIDConstants.AUTHORITY_BYTE;
		}
		if (u == null)
			return RefIDConstants.AUTHORITY_BYTE;

		var b = u.AllocationID.Value;
		if (RefIDConstants.IsValidUserByte(b))
			return b;

		b = u.ReferenceID.GetUserByte();
		return RefIDConstants.IsValidUserByte(b) ? b : RefIDConstants.AUTHORITY_BYTE;
	}

	// idempotent. must run AFTER LocalUser is set and its byte resolves, BEFORE any per-peer spawn builds the users
	// equipment, or the equipment misses the owned namespace, ffs
	// host returns true straight away, it authors in authority byte 0 -xlinka
	public bool InitializeAllocationForLocalUser()
	{
		if (IsAuthority)
		{
			_localAllocationReady = true;
			return true;
		}

		var u = LocalUser;
		if (u == null)
			return false;

		var b = ResolveOwnedAllocationByte();
		if (!RefIDConstants.IsValidUserByte(b))
		{
			LumoraLogger.Warn($"InitializeAllocationForLocalUser: local user '{u.UserName.Value}' has no valid allocation byte yet");
			return false;
		}

		_localAllocationReady = true;
		return true;
	}

	// true once owned-namespace building is armed, always true on the host -xlinka
	public bool IsLocalAllocationReady => _localAllocationReady || IsAuthority;

	public IDisposable EnterLocalUserAllocation() => new OwnedAllocationScope(this, ResolveOwnedAllocationByte());

	public Slot AddLocalUserSlot(Slot parent, string name = "Slot") => AddSlotIn(parent, name, ResolveOwnedAllocationByte());

	public IDisposable EnterSpawnAllocation() => new OwnedAllocationScope(this, ResolveSpawnAllocationByte());

	public Slot AddSpawnSlot(Slot parent, string name = "Slot") => AddSlotIn(parent, name, ResolveSpawnAllocationByte());

	private byte ResolveSpawnAllocationByte()
	{
		byte own = ResolveOwnedAllocationByte();
		if (IsAuthority && own != RefIDConstants.AUTHORITY_BYTE
			&& !_dataModelPermissions.AllowsDomain(LocalUser, DataModelPermissionDomain.Spawn))
			return RefIDConstants.AUTHORITY_BYTE;
		return own;
	}

	private Slot AddSlotIn(Slot parent, string name, byte b)
	{
		if (parent == null) throw new ArgumentNullException(nameof(parent));
		if (b == RefIDConstants.AUTHORITY_BYTE)
			return parent.AddSlot(name);

		ReferenceController.OwnedAllocationBlockBegin(b);
		try { return parent.AddSlot(name); }
		finally { ReferenceController.OwnedAllocationBlockEnd(b); }
	}

	// authority byte = no scope, the host owns everything already, so no begin/end and dispose does nothing -xlinka
	private sealed class OwnedAllocationScope : IDisposable
	{
		private readonly World _world;
		private readonly byte _byte;
		private bool _active;

		public OwnedAllocationScope(World world, byte userByte)
		{
			_world = world;
			_byte = userByte;
			if (RefIDConstants.IsValidUserByte(userByte))
			{
				_world.ReferenceController.OwnedAllocationBlockBegin(userByte);
				_active = true;
			}
		}

		public void Dispose()
		{
			if (_active)
			{
				_active = false;
				_world.ReferenceController.OwnedAllocationBlockEnd(_byte);
			}
		}
	}

	public List<User> GetAllUsers()
	{
		lock (_users)
		{
			return new List<User>(_users);
		}
	}

	// user holding this byte, as its join byte or its item byte
	internal User? UserHoldingByte(byte userByte)
	{
		if (!RefIDConstants.IsValidUserByte(userByte))
			return null;
		lock (_users)
		{
			for (int i = 0; i < _users.Count; i++)
			{
				if (_users[i].HoldsByte(userByte))
					return _users[i];
			}
		}
		return null;
	}

	// same snapshot into the caller's list. the allocating overload is fine for one-off UI, per-frame callers use this -xlinka
	public void GetAllUsers(List<User> target)
	{
		if (target == null)
			return;
		target.Clear();
		lock (_users)
		{
			for (int i = 0; i < _users.Count; i++)
				target.Add(_users[i]);
		}
	}

	public void StartSession(ushort port = 7777, string hostUserName = null!)
	{
		StartSessionNetwork(port);
		CreateHostUser(hostUserName);
	}

	// split out so the init callback runs before user creation
	private void StartSessionNetwork(ushort port, SessionMetadata metadata = null!)
	{
		if (IsUserspace)
			throw new InvalidOperationException("Private userspace cannot be networked.");
		if (_session != null)
		{
			LumoraLogger.Warn("Session already started");
			return;
		}

		try
		{
			NetworkInitStart();

			if (metadata != null)
			{
				_session = Session.NewSession(this, port, metadata);
			}
			else
			{
				_session = Session.NewSession(this, port);
			}
			AuthorityID = -1; // this is the host

			_refIDAllocator.Reset();

			// state stays InitializingNetwork, the StartSession factory sets Running AFTER the init callback
			// so the callback can modify the world before the data model lock check kicks in

			LumoraLogger.Log($"Started session network on port {port}");
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"Failed to start session network: {ex.Message}");
			InitializationFailed();
		}
	}

	public User CreateHostUser(string userName = null!)
	{
		var (rangeStart, rangeEnd) = _refIDAllocator.GetAuthorityIDRange();

		// peek the next RefID without advancing, User.InitializeWorker advances it for the user and its members
		var userRefId = ReferenceController.PeekID();
		var hostUser = new User();
		// host names itself the same way it names a joiner, the account its signed into or a guest name from its machine
		// key
		// only a world with no engine behind it keeps the label it was handed -xlinka
		var engine = Engine.Current;
		if (engine != null)
			hostUser.ApplyAccount(engine.LocalAccount, Lumora.Core.Security.MachineIdentity.Local.MachineId);
		else
			hostUser.UserName.Value = string.IsNullOrWhiteSpace(userName) ? System.Environment.MachineName : userName;
		hostUser.UserID.Value = userRefId.ToString();
		// same anonymous id a joiner sends, never the computer name, everyone in the session sees it -xlinka
		hostUser.MachineID.Value = engine != null ? Lumora.Core.Security.MachineIdentity.Local.MachineId : string.Empty;
		hostUser.UserPlatform.Value = Engine.CurrentPlatform;
		hostUser.AllocationIDStart.Value = rangeStart;
		hostUser.AllocationIDEnd.Value = rangeEnd;
		hostUser.AllocationID.Value = userRefId.GetUserByte();

		// same pool as joiners' bytes, so no joiner can ever be handed it. same start and script range -xlinka
		var items = _refIDAllocator.AllocateUserIDRange(hostUser);
		_hostItemByte = items.UserByte;
		ReferenceController.SetOwnedStartPosition(items.UserByte, items.Start.GetPosition());
		ReferenceController.SetScriptFence(items.UserByte, RefIDConstants.ScriptRangeStart(items.Start.GetPosition()));
		hostUser.ItemAllocationID.Value = items.UserByte;
		hostUser.IsPresent.Value = true;
		hostUser.PresentInWorld.Value = true;
		hostUser.IsSilenced.Value = false;

		var inputInterface = Engine.Current?.InputInterface;
		hostUser.HeadDevice.Value = Engine.IsDedicatedServer ? HeadOutputDevice.Server
			: inputInterface?.CurrentHeadOutputDevice ?? HeadOutputDevice.Screen;
		hostUser.VRActive.Value = inputInterface?.IsVRActive ?? false;

		hostUser.UserPlatform.Value = GetCurrentPlatform();

		LocalUser = hostUser;
		_localUserSet = true; // host's local user is final, keep SetLocalUser's one-shot guard consistent -xlinka
		AddUserToCollection(hostUser, userRefId, isNewlyCreated: true);
		hostUser.ConfigureLocalTrackingStreams();
		LumoraLogger.Debug($"Created host user '{hostUser.UserName.Value}' with RefID {userRefId}");
		return hostUser;
	}

	private static Platform GetCurrentPlatform()
	{
		if (OperatingSystem.IsWindows())
			return Platform.Windows;
		if (OperatingSystem.IsLinux())
			return Platform.Linux;
		if (OperatingSystem.IsAndroid())
			return Platform.Android;
		return Platform.Other;
	}

	public void JoinSession(Uri address)
	{
		if (IsUserspace)
			throw new InvalidOperationException("Private userspace cannot join a network session.");
		if (_session != null)
		{
			LumoraLogger.Warn("Session already active");
			return;
		}

		try
		{
			NetworkInitStart();

			_session = Session.JoinSession(this, new[] { address });

			WaitForJoinGrant();

			CreateSessionJoinIndicator();
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"Failed to join session: {ex.Message}");
			InitializationFailed();
		}
	}

	public Task<bool> JoinSessionAsync(Uri address) => JoinSessionAsync(new[] { address });

	public async Task<bool> JoinSessionAsync(IReadOnlyList<Uri> addresses)
	{
		if (IsUserspace)
			throw new InvalidOperationException("Private userspace cannot join a network session.");
		if (_session != null)
		{
			LumoraLogger.Warn("Session already active");
			return false;
		}

		try
		{
			NetworkInitStart();

			_session = (await Session.JoinSessionAsync(this, addresses))!;
			if (_session == null)
			{
				InitializationFailed();
				return false;
			}

			WaitForJoinGrant();
			return true;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"Failed to join session: {ex.Message}");
			InitializationFailed();
			return false;
		}
	}

	// WaitingForJoinGrant to InitializingDataModel. the allocation context switch happens in SessionSyncManager before SetLocalUser
	public void OnJoinGrantReceived()
	{
		lock (_joinGrantGate)
		{
			_joinGrantSeen = true;
			if (_state == WorldState.WaitingForJoinGrant)
				StartDataModelInit();
		}

		// full-state batch can land before this JoinGrant, User.Initialize skipped the match and nothing retries it,
		// leaving no LocalUser. not synced yet, no-op here, User.Initialize catches it on add -xlinka
		TryClaimPendingLocalUser();
	}

	// order-independent twin of the per-user check in User.Initialize()
	private void TryClaimPendingLocalUser()
	{
		if (LocalUser != null)
			return;

		var target = _session?.Sync?.LocalUserRefIDToInit ?? RefID.Null;
		if (target.IsNull)
			return;

		foreach (var user in GetAllUsers())
		{
			if (user != null && user.ReferenceID == target)
			{
				SetLocalUser(user);
				LumoraLogger.Debug($"OnJoinGrantReceived: claimed already-synced local user '{user.UserName.Value}' (RefID: {target})");
				return;
			}
		}
	}

	// InitializingDataModel to Running
	public void OnFullStateReceived()
	{
		if (_state != WorldState.InitializingDataModel)
			return;

		// a client needs an actor before Running. no LocalUser -> no permission actor -> avatar/equipment denied
		// unclaimed user, defer Running a bounded number of pumps and retry. the host never gets here -xlinka
		if (IsAuthority || TryReadyLocalUserForRunning())
		{
			StartRunning();
			return;
		}

		_awaitingLocalUserFrames = 0;
		_awaitingLocalUser = true;
		LumoraLogger.Warn($"OnFullStateReceived: full state in but LocalUser not resolved yet " +
			$"(target {_session?.Sync?.LocalUserRefIDToInit}). Deferring Running, retrying up to {MaxAwaitLocalUserFrames} pumps " +
			$"(t+{TimeSinceDataModelInit:F1}s).");
	}

	private bool TryReadyLocalUserForRunning()
	{
		if (LocalUser != null)
			return true;
		TryClaimPendingLocalUser();
		return LocalUser != null;
	}

	// pumped from the session control drain while Running waits on the local user, goes Running the moment the user
	// lands
	// past the bound it goes Running anyway and logs LOUD, a missing local user must never be silent -xlinka
	private void TickAwaitingLocalUser()
	{
		if (_state != WorldState.InitializingDataModel || IsAuthority)
			return;

		if (TryReadyLocalUserForRunning())
		{
			LumoraLogger.Debug($"Local user resolved after {_awaitingLocalUserFrames} deferred pump(s), going Running.");
			StartRunning();
			return;
		}

		if (++_awaitingLocalUserFrames >= MaxAwaitLocalUserFrames)
		{
			LumoraLogger.Error($"JOIN: LocalUser never resolved after {_awaitingLocalUserFrames} pumps " +
				$"(target {_session?.Sync?.LocalUserRefIDToInit}, t+{TimeSinceDataModelInit:F1}s). Entering world WITHOUT a local " +
				$"actor - avatar/equipment will be permission-denied until it heals. This is a join ordering/decode failure.");
			StartRunning();
		}
	}

	// pumped every session control drain so the join moves while the world is pre-Running -xlinka
	public void PumpJoinProgress()
	{
		if (_state == WorldState.InitializingDataModel && _awaitingLocalUser)
			TickAwaitingLocalUser();
	}

	// a grace window for one frame spawn races, then it keeps retrying a missing or broken user root with a capped
	// backoff and few logs. a bodyless user cant save, leave or respawn from the dash - xlinka
	private void TickMissingRootWatchdog()
	{
		var lu = LocalUser;
		if (lu == null || LocalBodyWatch.IsWhole(lu, lu.Root))
		{
			if (lu != null && _respawnAttempts > 0)
				LumoraLogger.Log($"Missing-root watchdog: local user '{lu.UserName.Value}' has a body in '{Name}' again after {_respawnAttempts} attempt(s)");
			_rootMissing = false;
			_respawnAttempts = 0;
			return;
		}

		double now = TotalTime;
		if (!_rootMissing)
		{
			_rootMissing = true;
			_nextRootTryAt = now + (IsUserspace ? UserspaceRigGraceSeconds : MissingRootGraceSeconds);
			return;
		}
		if (now < _nextRootTryAt)
			return;

		_respawnAttempts++;
		_nextRootTryAt = now + MissingRootGraceSeconds * (1 << global::System.Math.Min(_respawnAttempts, RespawnBackoffSteps));
		if (_respawnAttempts == 1)
			LumoraLogger.Warn($"Missing-root watchdog: local user '{lu.UserName.Value}' ({lu.ReferenceID}) has no body in '{Name}', getting one");
		else if (_respawnAttempts == RespawnLoudAfter)
			LumoraLogger.Error($"Missing-root watchdog: local user '{lu.UserName.Value}' ({lu.ReferenceID}) still has no body in '{Name}' after " +
				$"{_respawnAttempts} attempts, still trying every {MissingRootGraceSeconds * (1 << RespawnBackoffSteps):0}s");
		GetLocalUserABody(lu);
	}

	// straight to a fresh body, never a replayed join. the spawner skips a join for a user it still holds a slot for,
	// and every join handler would fire again for a user already in the world -xlinka
	private void GetLocalUserABody(User user)
	{
		if (IsUserspace)
			Templates.Userspace.RebuildPointerRig(this);
		else if (IsAuthority)
			RespawnUser(user);
		else
			_bodyWatch.AskNow(this, user);
	}

	public void NetworkInitStart()
	{
		var oldState = _state;
		_initState = InitializationState.InitializingNetwork;
		_state = WorldState.InitializingNetwork;
		LumoraLogger.Debug("World entering network initialization");
		OnStateChanged?.Invoke(oldState, _state);
	}

	// grant on sync thread, wait on the join thread, main end of frame, a fast host grants before the wait
	// whichever comes second moves the join on or the wait never fucking ends -xlinka
	private readonly object _joinGrantGate = new();
	private bool _joinGrantSeen;

	public void WaitForJoinGrant()
	{
		if (IsAuthority)
		{
			LumoraLogger.Warn("The authority has nobody to wait on for a join");
			return;
		}

		lock (_joinGrantGate)
		{
			// sync can fail the join before this wait starts so exit immediately instead of waiting for timeout - xlinka
			if (_initState == InitializationState.Failed)
				return;
			if (_joinGrantSeen)
			{
				LumoraLogger.Debug("Join grant already in - straight to data model init");
				StartDataModelInit();
				return;
			}
			var oldState = _state;
			_initState = InitializationState.WaitingForJoinGrant;
			_state = WorldState.WaitingForJoinGrant;
			LumoraLogger.Debug("Join sent, waiting for the host to let us in");
			OnStateChanged?.Invoke(oldState, _state);
		}
	}

	public void StartDataModelInit()
	{
		if (IsAuthority)
		{
			LumoraLogger.Warn("Authority cannot enter data model init");
			return;
		}

		var oldState = _state;
		_initState = InitializationState.InitializingDataModel;
		_state = WorldState.InitializingDataModel;
		_dataModelInitStartTime = TotalTime; // join window opened, clock for bounded local-user wait. -xlinka
		LumoraLogger.Debug("Starting data model initialization");
		OnStateChanged?.Invoke(oldState, _state);
	}

	public void StartRunning()
	{
		if (_state == WorldState.Destroyed)
			return;

		if (!IsAuthority && LocalUser == null)
			LumoraLogger.Error("StartRunning: client going Running with no LocalUser - see prior JOIN error.");

		// once state reads Running a write landing inside a sync cycle gets refused, hold the world from the flip on
		// unless this thread already holds it, client goes Running from its sync cycle, start pumped from an update -xlinka
		var hooks = _hookManager;
		bool hold = hooks != null && !hooks.HeldByCurrentThread;
		if (hold)
			hooks!.ImplementerLock(System.Threading.Thread.CurrentThread);
		try
		{
			StartRunningHeld();
		}
		finally
		{
			if (hold)
				hooks!.ImplementerUnlock();
		}
	}

	private void StartRunningHeld()
	{
		var oldState = _state;
		_initState = InitializationState.Finished;
		using var hold = WorldStepper.HoldPark();
		lock (_stateLock)
		{
			_state = WorldState.Running;
			var running = _whenRunning;
			_whenRunning = null;
			running?.Invoke(this);
		}
		LumoraLogger.Log("World is now running");

		// permission gate for the world mode, authority only. the authority rejects unauthorized client deltas and does the
		// rebroadcast so a client cant dodge it
		if (IsAuthority)
		{
			WorldModePermissions.Apply(this, Mode);

			// mode preset above runs FIRST, config toggles resolve on top of the modes caps -xlinka
			PermissionConfig?.Republish();
		}

		if (!IsAuthority && LocalUser != null)
		{
			LocalUser.ConfigureLocalTrackingStreams();
			LumoraLogger.Debug($"Configured tracking streams for local user '{LocalUser.UserName.Value}' on world Running");
		}

		OnStateChanged?.Invoke(oldState, _state);
	}

	public void InitializationFailed(string? reason = null)
	{
		var oldState = _state;
		_initState = InitializationState.Failed;
		_state = WorldState.Failed;
		InitializationFailureReason = string.IsNullOrWhiteSpace(reason) ? "World initialization failed" : reason;
		LumoraLogger.Log($"World initialization failed: {InitializationFailureReason}");
		OnStateChanged?.Invoke(oldState, _state);
	}

	// thread-safe
	public void RunSynchronously(Action action)
	{
		if (IsDisposed) return;

		var held = _heldReactions;
		if (held != null && _heldReactionsThread == Environment.CurrentManagedThreadId)
		{
			held.Actions.Add(action);
			return;
		}

		lock (_syncLock)
		{
			_synchronousActions.Enqueue(action);
		}
	}

	private volatile HeldReactions? _heldReactions;
	private int _heldReactionsThread;

	// while the sync thread applies part of a delta batch whatever it sets off for the world thread waits in held
	// startups, change passes, world actions. this thread only, until EndReactionHold
	internal void HoldReactions(HeldReactions held)
	{
		_heldReactionsThread = Environment.CurrentManagedThreadId;
		_heldReactions = held;
		_updateManager?.HoldStartups(held.Startups);
		_updateManager?.HoldChanges(held.Changes);
	}

	internal void EndReactionHold()
	{
		_heldReactions = null;
		_updateManager?.EndStartupHold();
		_updateManager?.EndChangeHold();
	}

	// batch is whole so everything it held goes to the world thread in the order it was set off
	internal void ReleaseReactions(HeldReactions held)
	{
		_updateManager?.ReleaseStartups(held.Startups);
		_updateManager?.ReleaseChanges(held.Changes);
		held.Startups.Clear();
		held.Changes.Clear();
		held.Slots.Clear();
		if (held.Actions.Count > 0)
		{
			lock (_syncLock)
			{
				for (int i = 0; i < held.Actions.Count; i++)
					_synchronousActions.Enqueue(held.Actions[i]);
			}
			held.Actions.Clear();
		}
	}

	// counts real updates, chained RunSynchronously drains its own requeues in the same update, burning the count
	// ticked once per update like the seconds timer
	// per-update work after components, before moved-slot events and hooks, on the world thread
	// for passes over many things at once, AvatarColliderPass -xlinka
	private readonly List<Action> _framePasses = new();

	internal void AddFramePass(Action pass)
	{
		if (pass != null)
			_framePasses.Add(pass);
	}

	// a handful of passes, a clock read each names the slow one next to the frame passes in the slow frame line - xlinka
	private Action? _worstPass;
	private long _worstPassTicks;

	private void RunFramePasses()
	{
		_worstPass = null;
		_worstPassTicks = 0;
		for (int i = 0; i < _framePasses.Count; i++)
		{
			long pauseAt = GC.GetTotalPauseDuration().Ticks;
			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			try
			{
				_framePasses[i]();
			}
			catch (Exception ex)
			{
				LumoraLogger.Error($"World: frame pass failed: {ex.Message}");
			}
			long ticks = UpdateManager.OwnTicks(System.Diagnostics.Stopwatch.GetTimestamp() - start, pauseAt);
			if (ticks > _worstPassTicks)
			{
				_worstPassTicks = ticks;
				_worstPass = _framePasses[i];
			}
		}
	}

	private string DescribeWorstPass()
	{
		if (_worstPass is not { } pass)
			return "";
		double ms = _worstPassTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		return ms < 0.5 ? "" : $", {pass.Method.DeclaringType?.Name}.{pass.Method.Name} {ms:F0}ms";
	}

	public void RunInUpdates(int updateCount, Action action)
	{
		if (IsDisposed || action == null) return;

		if (updateCount <= 0)
		{
			RunSynchronously(action);
			return;
		}

		lock (_syncLock)
		{
			_updateActions.Add(new UpdateAction { Remaining = updateCount, Action = action });
		}
	}

	// a one-update RunInUpdates armed before UpdateCoroutines burns off same frame, ffs
	// this keys off the clocks update index instead. thread-safe -xlinka
	internal void RunOnNextUpdate(Action action)
	{
		if (IsDisposed || action == null) return;

		lock (_syncLock)
		{
			_nextUpdateActions.Add(new NextUpdateAction { TargetIndex = Time.UpdateIndex + 1, Action = action });
		}
	}

	// scaled world time, thread-safe
	public void RunInSeconds(float seconds, Action action)
	{
		if (IsDisposed || action == null) return;
		if (seconds <= 0f) { RunSynchronously(action); return; }
		lock (_syncLock)
		{
			_delayedActions.Add(new DelayedAction { Remaining = seconds, Action = action });
		}
	}

	// scaled world time, awaitable from a worker task
	public Task DelaySeconds(float seconds)
	{
		var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		RunInSeconds(seconds, () => tcs.TrySetResult(true));
		return tcs.Task;
	}

	public void StartTask(Func<Task> task) => WorldContext.Start(this, null, task);

	// yield null = one update, a number = that many scaled seconds, a Task = until it completes. thread-safe
	public void StartCoroutine(IEnumerator routine)
	{
		if (IsDisposed || routine == null) return;
		lock (_syncLock)
		{
			_coroutinesToAdd.Add(new CoroutineRunner { Routine = routine });
		}
	}

	private sealed class CoroutineRunner
	{
		public IEnumerator Routine = null!;
		public float Wait;
		public Task? WaitTask;
	}

	private sealed class DelayedAction
	{
		public float Remaining;
		public Action Action = null!;
	}

	private sealed class UpdateAction
	{
		public int Remaining;
		public Action Action = null!;
	}

	private sealed class NextUpdateAction
	{
		public ulong TargetIndex;
		public Action Action = null!;
	}

	// drained ahead of the action queue, so anything posted from one lands in the same frame
	private void ProcessNextUpdateActions()
	{
		List<Action>? ready = null;
		lock (_syncLock)
		{
			if (_nextUpdateActions.Count == 0)
				return;

			for (int i = 0; i < _nextUpdateActions.Count; i++)
			{
				var parked = _nextUpdateActions[i];
				if (parked.TargetIndex > Time.UpdateIndex)
					continue;

				(ready ??= new List<Action>()).Add(parked.Action);
				_nextUpdateActions.RemoveAt(i);
				i--;
			}
		}

		if (ready == null)
			return;

		foreach (var action in ready)
		{
			try { RunTimed(action); }
			catch (Exception ex) { LumoraLogger.Error($"World: next-update action error: {ex}"); }
		}
	}

	// sync phase attribution, few actions per frame so timing each is free, the slowest ones method goes next to the
	// "sync=45" line -xlinka
	private Action? _worstAction;
	private long _worstActionTicks;
	private void RunTimed(Action? action)
	{
		if (action == null)
			return;
		long pauseAt = GC.GetTotalPauseDuration().Ticks;
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		action();
		long ticks = UpdateManager.OwnTicks(System.Diagnostics.Stopwatch.GetTimestamp() - start, pauseAt);
		if (ticks > _worstActionTicks)
		{
			_worstActionTicks = ticks;
			_worstAction = action;
		}
	}
	private string DescribeActionCost()
	{
		var action = _worstAction;
		if (action == null)
			return "";
		double ms = _worstActionTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		if (ms < 0.5)
			return "";
		var method = action.Method;
		// a canvas finishing its rebuild is one action per canvas, the slot says which one - xlinka
		var at = (action.Target as Component)?.Slot;
		string slot = at?.SlotName?.Value ?? "";
		string parent = at?.Parent?.SlotName?.Value ?? "";
		string where = slot.Length > 0 ? $" on '{slot}'{(parent.Length > 0 ? $" under '{parent}'" : "")}" : "";
		return $"action {method.DeclaringType?.Name}.{method.Name} {ms:F0}ms{where}";
	}
	private void ProcessSynchronousActions()
	{
		// actions run under _syncLock and main takes it to queue more, so nothing in here parks
		using var hold = WorldStepper.HoldPark();
		bool budgeted;
		lock (_syncLock)
		{
			if (_synchronousActions.Count >= BurstDrainThreshold)
				_burstDraining = true;
			else if (_synchronousActions.Count == 0)
				_burstDraining = false;
			budgeted = _startupActionBacklog || _burstDraining;
		}

		long started = budgeted ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
		int ran = 0;

		lock (_syncLock)
		{
			while (_synchronousActions.Count > 0)
			{
				try
				{
					RunTimed(_synchronousActions.Dequeue());
				}
				catch (Exception ex)
				{
					LumoraLogger.Error($"World: Error in synchronous action: {ex}");
				}

				if (!budgeted)
					continue;

				ran++;
				if (ran < StartupDrainMinActions)
					continue;

				double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
				if (elapsedMs >= StartupDrainBudgetMs || Engine.LoadAllowanceSpent(started, Engine.LoadShareActions))
				{
					Engine.ChargeLoad(started);
					return; // rest of the backlog next update
				}
			}

			if (budgeted)
				Engine.ChargeLoad(started);
			_startupActionBacklog = false;
			_burstDraining = false;
		}
	}

	public bool DeferHookCreation => _deferHookDepth > 0;

	// slots still queued, only meaningful while a deferred load is in flight
	public int PendingHookCreations
	{
		get { lock (_syncLock) { return _deferredHookCreations.Count; } }
	}

	private void DrainLoadBacklog()
	{
		if (_deferHookDepth > 0)
			return;
		lock (_syncLock)
		{
			if (_deferredHookCreations.Count == 0)
				return;
		}
		DrainDeferredHookCreations();
	}

	public LocaleText LoadStateDescription
	{
		get
		{
			// order matters, a world can be Running and STILL have platform nodes queued behind a big spawn so never show
			// Ready over a backlog -xlinka
			int pending = PendingHookCreations;
			if (pending > 0)
				return "WorldLoad.Building".AsLocale("Building {0} remaining", pending);

			if (_stagedLoad != null)
				return "WorldLoad.Loading".AsLocale("Loading ({0} so far)", _stagedLoadCount);

			if (IsSessionStartPending)
				return "WorldLoad.Integrating".AsLocale("Integrating");

			if (IsSettling)
				return "WorldLoad.Settling".AsLocale("Finishing up");

			if (_state == WorldState.Running)
				return "WorldLoad.Ready".AsLocale("Ready");

			return _state switch
			{
				WorldState.InitializingNetwork => "WorldLoad.Connecting".AsLocale("Connecting"),
				WorldState.WaitingForJoinGrant => "WorldLoad.Connecting".AsLocale("Connecting"),
				WorldState.InitializingDataModel => "WorldLoad.Integrating".AsLocale("Integrating"),
				WorldState.Created => "WorldLoad.Preparing".AsLocale("Preparing"),
				_ => "WorldLoad.Starting".AsLocale("Starting up")
			};
		}
	}

	// pre-Running, mid-integrate, or platform nodes still queued behind a load scope
	public bool IsLoading => IsSessionStartPending || _state != WorldState.Running || PendingHookCreations > 0;

	public bool IsDrainingArrival
	{
		get
		{
			lock (_syncLock)
			{
				if (_startupActionBacklog || _burstDraining || _synchronousActions.Count >= BurstDrainThreshold
					|| _deferredHookCreations.Count > 0)
					return true;
			}
			return _updateManager?.IsDrainingBacklog ?? false;
		}
	}

	public bool IsSettling
	{
		get
		{
			if (_state != WorldState.Running || IsDestroyed)
				return false;
			// a change burst ends once a pass drains it, so a join still landing hundreds of objects a frame wont read busy
			// through the burst flag, count them instead. a few a frame from something animating isnt a load -xlinka
			return IsDrainingArrival
				|| Assets.AssetRefreshQueue.PendingFor(this) > 0
				|| Engine.PlatformWorkPending > 0
				|| Assets.ShaderBuildStatus.Pending > 0
				|| CountSettle().Objects >= BurstDrainThreshold;
		}
	}

	// queued actions, component startups and changes, hook updates, asset refreshes, platform uploads, shader compiles
	// uploads and shaders count platform-wide, so another world's work shows here too
	public WorldSettleCounts CountSettle()
	{
		int actions;
		lock (_syncLock)
		{
			actions = _synchronousActions.Count + _deferredHookCreations.Count;
		}
		int startups = _updateManager?.StartupQueueCount ?? 0;
		int changes = _updateManager?.QueuedChangeCount ?? 0;
		int hooks = _updateManager?.PendingHookUpdateCount ?? 0;
		int objects = actions + startups + changes + hooks + Assets.AssetRefreshQueue.PendingFor(this);
		return new WorldSettleCounts(objects, Engine.PlatformWorkPending, Assets.ShaderBuildStatus.Pending);
	}

	// one line for the join indicator and load readouts, empty when nothing is left
	public string DescribeSettle()
	{
		var counts = CountSettle();
		var parts = new List<string>(3);
		if (counts.Objects > 0)
			parts.Add("WorldLoad.SettleObjects".AsLocale("{0} objects to set up", counts.Objects.ToString("N0")).Resolve());
		if (counts.Uploads > 0)
			parts.Add("WorldLoad.SettleUploads".AsLocale("{0} uploads", counts.Uploads.ToString("N0")).Resolve());
		if (counts.Shaders > 0)
			parts.Add("WorldLoad.SettleShaders".AsLocale("{0} shaders compiling", counts.Shaders.ToString("N0")).Resolve());
		return string.Join(" · ", parts);
	}

	internal void QueueHookCreation(Action create)
	{
		if (create == null)
			return;
		lock (_syncLock)
		{
			_deferredHookCreations.Enqueue(create);
		}
	}

	// nestable, a nested load keeps the outer scope. scope only picks WHERE creations go. opener owns draining, world
	// must not run until DrainDeferredHookCreations comes up empty
	public void BeginDeferredHookCreation() => _deferHookDepth++;

	public void EndDeferredHookCreation()
	{
		if (_deferHookDepth > 0)
			_deferHookDepth--;
	}

	// one time-boxed bite, true when the backlog is empty
	// creation order is kept, a parent slot initializes and queues before its children so a childs node never looks for
	// an unbuilt parent node -xlinka
	public bool DrainDeferredHookCreations()
	{
		long started = System.Diagnostics.Stopwatch.GetTimestamp();
		double ticksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		int ran = 0;

		while (true)
		{
			Action? create;
			lock (_syncLock)
			{
				if (_deferredHookCreations.Count == 0)
				{
					if (ran > 0)
						Engine.ChargeLoad(started);
					return true;
				}
				create = _deferredHookCreations.Dequeue();
			}

			try
			{
				create?.Invoke();
			}
			catch (Exception ex)
			{
				LumoraLogger.Error($"World: deferred hook creation failed: {ex}");
			}

			ran++;
			if (ran < StartupDrainMinActions)
				continue;
			if ((System.Diagnostics.Stopwatch.GetTimestamp() - started) * ticksToMs >= StartupDrainBudgetMs
				|| Engine.LoadAllowanceSpent(started, Engine.LoadShareHookCreations))
				break;
		}

		Engine.ChargeLoad(started);
		lock (_syncLock)
		{
			return _deferredHookCreations.Count == 0;
		}
	}

	public void LeaveSession()
	{
		if (_session != null)
		{
			_session.Dispose();
			_session = null!;
			LumoraLogger.Log("Left session");
		}
	}

	public void IncrementSyncTick()
	{
		SyncTick++;
	}

	// authority only, a non-authority call is a bug
	public void IncrementStateVersion()
	{
		if (!IsAuthority)
		{
			throw new InvalidOperationException("State version moves on the host only");
		}
		StateVersion++;
	}

	public void SetStateVersion(ulong version)
	{
		if (IsAuthority)
		{
			LumoraLogger.Warn("SetStateVersion called on the host - the host increments its own version, it does not adopt one. Ignoring.");
			return;
		}
		if (version < StateVersion)
		{
			LumoraLogger.Debug($"Rejecting a backward state version: have {StateVersion}, asked to set {version}. Ignoring (anti-rewind).");
			return;
		}
		StateVersion = version;
	}

	private const double SlowFrameMs = 25.0;
	private const double StallFrameMs = 250.0;
	private const double SlowReportWindowSeconds = 30.0;
	private const double SlowStartupGraceSeconds = 8.0;
	private int _slowFrameCount;
	private double _slowWindowStart;
	private double _slowWorstMs;
	private string _slowWorstDetail = "";

	private void NoteSlowFrame(double total, double sync, double pre, double scripts, double comp, double change, double hooks, double end)
	{
		if (Time.TotalTime < SlowStartupGraceSeconds)
			return;
		if (_slowFrameCount == 0)
		{
			_slowWindowStart = Time.TotalTime;
			_slowWorstMs = 0;
		}
		_slowFrameCount++;
		string gc = DescribeGcThisFrame();
		if (total > _slowWorstMs)
		{
			_slowWorstMs = total;
			string who = LeadWithCollector(DescribeWorstPhase(sync, comp, change, hooks, pre, scripts),
				System.Math.Max(System.Math.Max(System.Math.Max(sync, pre), System.Math.Max(scripts, comp)), System.Math.Max(change, hooks)));
			_slowWorstDetail = $"sync={sync:F0} pre={pre:F0} scripts={scripts:F0} comp={comp:F0} change={change:F0} hooks={hooks:F0} end={end:F0}"
				+ (who.Length > 0 ? $" [{who}]" : "") + gc;
		}
		// never fold a stall away, its only line would wait on a second slow frame that may never come -xlinka
		if (total >= StallFrameMs)
		{
			string lap = scripts >= total * 0.5 && _scripts != null ? $" [{_scripts.DescribeLastFrame()}]" : "";
			LumoraLogger.Log($"World.Update '{Name}' ({Focus}) stalled {total:F0}ms: sync={sync:F0} pre={pre:F0} scripts={scripts:F0} comp={comp:F0} change={change:F0} hooks={hooks:F0} end={end:F0}{lap}{gc}");
		}
		if (Time.TotalTime - _slowWindowStart >= SlowReportWindowSeconds)
			FlushSlowFrameReport();
	}

	// A STOP THAT ISNT OURS. -xlinka
	// a collection stops every thread so whatever was running gets the blame, a capsule collider taking 120 ms is
	// rarely the collider. pause time and counts are process wide and cheap to read, so every frame
	private long _gcPauseTicksAtStart;
	private int _gen0AtStart, _gen1AtStart, _gen2AtStart;

	private void MarkGcAtFrameStart()
	{
		_gcPauseTicksAtStart = GC.GetTotalPauseDuration().Ticks;
		_gen0AtStart = GC.CollectionCount(0);
		_gen1AtStart = GC.CollectionCount(1);
		_gen2AtStart = GC.CollectionCount(2);
	}

	// a stop that took most of the worst phase is named first, the name after it is only what ran when it hit. the
	// 17-12 log blamed a pool table menu, a user list, the avatar collider pass and a mug script for young collections
	// -xlinka
	private string LeadWithCollector(string who, double worstPhaseMs)
	{
		double paused = (GC.GetTotalPauseDuration().Ticks - _gcPauseTicksAtStart) / (double)TimeSpan.TicksPerMillisecond;
		if (paused < 1.0 || paused < worstPhaseMs * 0.5 || who.StartsWith("GC pause", StringComparison.Ordinal))
			return who;
		return who.Length > 0 ? $"GC pause {paused:F0}ms; {who}" : $"GC pause {paused:F0}ms";
	}

	private string DescribeGcThisFrame()
	{
		double pausedMs = (GC.GetTotalPauseDuration().Ticks - _gcPauseTicksAtStart) / (double)TimeSpan.TicksPerMillisecond;
		int gen2 = GC.CollectionCount(2) - _gen2AtStart;
		int gen1 = GC.CollectionCount(1) - _gen1AtStart - gen2;
		int gen0 = GC.CollectionCount(0) - _gen0AtStart - gen1 - gen2;
		if (pausedMs < 1.0 && gen0 + gen1 + gen2 == 0)
			return "";
		string kind = "";
		if (gen2 > 0 && GcCollectionHistory.IsAvailable)
		{
			var last = GC.GetGCMemoryInfo(GCKind.Any);
			if (last.Generation == 2)
				kind = last.Concurrent ? " background" : last.Compacted ? " blocking compacting" : " blocking";
		}
		return $" gc paused {pausedMs:F0}ms ({gen0} young, {gen1} gen1, {gen2}{kind} gen2)";
	}

	private double _compStartupsMs, _compUpdatesMs, _compAudioMs;
	private double _hookPassesMs, _hookMovedMs, _hookQueueMs;

	private string DescribeCompParts()
	{
		if (_compAudioMs >= _compUpdatesMs && _compAudioMs >= _compStartupsMs)
			return $"world audio {_compAudioMs:F0}ms";
		if (_compStartupsMs >= _compUpdatesMs)
			return $"startups {_compStartupsMs:F0}ms";
		return $"component updates {_compUpdatesMs:F0}ms, none timed";
	}

	private string DescribeHookParts(double hooks)
	{
		string named = _updateManager?.DescribeHookCost() ?? "";
		double inHooks = _updateManager?.HookMsThisFrame ?? 0.0;
		double outside = hooks - inHooks - _hookPassesMs - _hookMovedMs - _hookQueueMs;
		double most = System.Math.Max(System.Math.Max(_hookPassesMs, _hookMovedMs), System.Math.Max(_hookQueueMs, outside));
		string rest = most == _hookQueueMs ? $"renderer queue from other threads {_hookQueueMs:F0}ms"
			: most == _hookPassesMs ? $"frame passes {_hookPassesMs:F0}ms{DescribeWorstPass()}"
			: most == _hookMovedMs ? $"moved slots {_hookMovedMs:F0}ms"
			: $"{outside:F0}ms in the flush outside any hook";
		if (inHooks >= hooks * 0.5)
			return named;
		return named.Length > 0 ? $"{named}; {rest}" : rest;
	}

	private const int SlowAttributionFrames = 600;

	private static readonly string[] PrePartNames = { "fetch queue and world events", "streams", "type registration", "input", "coroutines", "physics", "link grants" };
	private readonly double[] _preParts = new double[7];

	private void PrePart(int part, ref long since)
	{
		long now = WorldStepper.Clock();
		_preParts[part] = (now - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		since = now;
	}

	private string DescribePreCost()
	{
		int worst = 0;
		for (int i = 1; i < _preParts.Length; i++)
		{
			if (_preParts[i] > _preParts[worst])
				worst = i;
		}
		return _preParts[worst] < 0.5 ? "" : $"{PrePartNames[worst]} {_preParts[worst]:F0}ms";
	}

	private string DescribeWorstPhase(double sync, double comp, double change, double hooks, double pre = 0, double scripts = 0)
	{
		double top = System.Math.Max(System.Math.Max(System.Math.Max(sync, comp), System.Math.Max(change, hooks)), pre);
		// left out before so a 250 ms scripts lap got named after whatever component happened to be next biggest -xlinka
		if (scripts > top)
			return _scripts?.DescribeLastFrame() ?? "";
		if (top <= 0)
			return "";
		// only the update and change passes are timed per component, a stall anywhere else arming it just put a clock
		// read on every component for 600 frames for nothing -xlinka
		if (top == comp || top == change)
			_updateManager?.ArmAttribution(SlowAttributionFrames);
		if (top == pre)
			return DescribePreCost();
		if (top == hooks)
			return DescribeHookParts(hooks);
		if (top == comp)
		{
			string who = _updateManager?.DescribeUpdateCost() ?? "";
			return who.Length > 0 ? who : DescribeCompParts();
		}
		if (top == change)
			return _updateManager?.DescribeChangeCost() ?? "";
		return DescribeActionCost();
	}
	private void FlushSlowFrameReport()
	{
		if (_slowFrameCount > 0)
			LumoraLogger.Log($"World.Update '{Name}' ({Focus}): {_slowFrameCount} slow frame{(_slowFrameCount == 1 ? "" : "s")} in {Time.TotalTime - _slowWindowStart:F1}s, worst {_slowWorstMs:F0}ms ({_slowWorstDetail})");
		_slowFrameCount = 0;
		_slowWorstMs = 0;
		_slowWorstDetail = "";
	}

	private long _userStateAt;
	private long _userFpsAt;
	private readonly LocalBodyWatch _bodyWatch = new();
	private ulong _trafficReceived, _trafficSent, _downloaded, _uploaded;

	public void RequestLocalRespawn()
	{
		var user = LocalUser;
		if (user != null && !IsUserspace)
			_bodyWatch.AskNow(this, user);
	}

	public void RespawnUser(User user)
	{
		if (!IsAuthority || user == null || user.IsDestroyed || IsUserspace)
			return;
		var spawner = RootSlot?.GetComponentInChildren<Components.UserSpawnPoint>();
		if (spawner == null)
		{
			using (DataModelPermissions?.EnterSystemBypass())
			{
				var slot = RootSlot!.AddSlot("User Spawn");
				spawner = slot.AttachComponent<Components.UserSpawnPoint>();
			}
		}
		spawner.Respawn(user);
	}

	private void UpdateLocalUserState(User user)
	{
		var input = Engine.Current?.InputInterface;
		LocalUserReport.WriteDashState(user, input);
		long now = System.Diagnostics.Stopwatch.GetTimestamp();
		bool first = _userStateAt == 0;
		double elapsed = (now - _userStateAt) / (double)System.Diagnostics.Stopwatch.Frequency;
		if (!first && elapsed < 1.0)
			return;
		_userStateAt = now;

		bool vr = input?.IsVRActive ?? false;
		if (user.VRActive.Value != vr)
			user.VRActive.Value = vr;
		bool wearing = vr && (input?.IsHeadsetFocused ?? false);
		if (user.PresentInHeadset.Value != wearing)
			user.PresentInHeadset.Value = wearing;
		var device = Engine.IsDedicatedServer ? HeadOutputDevice.Server : input?.CurrentHeadOutputDevice ?? HeadOutputDevice.Screen;
		if (user.HeadDevice.Value != device)
			user.HeadDevice.Value = device;
		// a focus move sets this as it happens. a world joined or opened behind another never had one and kept the
		// hosts present from the join, so it comes back in line here. no input = nobody in front of anything -xlinka
		bool present = _focus != WorldFocus.Background;
		if (input != null && user.IsPresent.Value != present)
			user.IsPresent.Value = present;
		LocalUserReport.Write(user, input);

		var connections = _session?.Connections;
		if (connections == null)
			return;
		int ping = connections.PingToHost;
		if (user.Ping.Value != ping)
			user.Ping.Value = ping;

		// a guest leaving takes its connection's bytes out of the sum, so count only growth since the last read
		var (received, sent) = connections.TrafficTotals();
		ulong down = received >= _trafficReceived ? received - _trafficReceived : 0;
		ulong up = sent >= _trafficSent ? sent - _trafficSent : 0;
		_trafficReceived = received;
		_trafficSent = sent;
		_downloaded += down;
		_uploaded += up;
		if (user.DownloadedBytes.Value != _downloaded)
			user.DownloadedBytes.Value = _downloaded;
		if (user.UploadedBytes.Value != _uploaded)
			user.UploadedBytes.Value = _uploaded;
		float downRate = first || elapsed <= 0 ? 0f : (float)(down / elapsed);
		float upRate = first || elapsed <= 0 ? 0f : (float)(up / elapsed);
		if (user.DownloadSpeed.Value != downRate)
			user.DownloadSpeed.Value = downRate;
		if (user.UploadSpeed.Value != upRate)
			user.UploadSpeed.Value = upRate;
		if (downRate > user.DownloadSpeedMax.Value)
			user.DownloadSpeedMax.Value = downRate;
		if (upRate > user.UploadSpeedMax.Value)
			user.UploadSpeedMax.Value = upRate;
	}

	public void Update(double delta)
	{
		WorldThreadId = Environment.CurrentManagedThreadId;
		// a late update that never came still lets the sync thread go, a frame late rather than a second
		if (_refreshOwed)
			OweNoRefresh();

		if (_state != WorldState.Running) return;

		_hookManager?.ImplementerLock(System.Threading.Thread.CurrentThread);
		try
		{
			var scaledDelta = delta * TimeScale;
			Time.Advance(scaledDelta);

			// unscaled delta, the correction chases another machines clock so the world time scale doesnt apply
			SessionClock.Advance(delta);

			// replicated FPS for the session UI, the local user writes it, rounded so it doesn't churn sync every frame -xlinka
			var localUser = LocalUser;
			long fpsNow = Environment.TickCount64;
			if (localUser != null && (_userFpsAt == 0 || fpsNow - _userFpsAt >= 500))
			{
				_userFpsAt = fpsNow;
				var metrics = Engine.Current?.Metrics;
				double machine = metrics == null ? 0.0 : metrics.HasViewFrames ? metrics.ViewFPS : metrics.AverageFPS;
				float fps = MathF.Round(machine > 0.0 ? (float)machine : Time.FramesPerSecond);
				if (System.Math.Abs(localUser.FPS.Value - fps) >= 1f)
					localUser.FPS.Value = fps;
			}

			if (localUser != null)
				UpdateLocalUserState(localUser);
			// a server's own user has no body on purpose, nothing goes and fetches it one - xlinka
			if (localUser != null && !IsUserspace && _state == WorldState.Running && !Engine.IsDedicatedServer)
				_bodyWatch.Update(this, localUser);
			if (localUser != null && !IsUserspace && _state == WorldState.Running && Time.UpdateIndex % 36 == 0)
				Networking.Session.SessionEditConsent.Upkeep(this);
			if (IsAuthority)
				UserLinkStats.Refresh(this);

			_updateManager?.BeginFrameProfiling();
			_updateManager?.BeginFrameAttribution();
			_worstAction = null;
			_worstActionTicks = 0;
			MarkGcAtFrameStart();
			// time parked on the world thread while the view runs ahead isnt this frames work
			long _ts = WorldStepper.Clock();
			double _mspt = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			double Lap() { long n = WorldStepper.Clock(); double ms = (n - _ts) * _mspt; _ts = n; return ms; }

			// poll first so packets dispatch before any world logic
			_session?.Poll();

			ProcessNextUpdateActions();
			ProcessSynchronousActions();
			DrainLoadBacklog();
			double msSync = Lap();

			long _pre = _ts;
			Networking.AssetFetcher.ProcessQueue();
			Assets.AssetLoadOrder.Tick(this);

			RunWorldEvents();
			PrePart(0, ref _pre);

			// streams before anything reads one, their tick lands interpolated values on this frame and resizes audio rings
			// components reading a stream must run after this -xlinka
			_updateManager?.UpdateStreams();
			PrePart(1, ref _pre);

			if (IsAuthority)
			{
				Workers?.RegisterTypes();
			}
			PrePart(2, ref _pre);

			if (_focus == WorldFocus.Focused)
			{
				ProcessInput((float)scaledDelta);
			}
			PrePart(3, ref _pre);

			UpdateCoroutines((float)scaledDelta);
			PrePart(4, ref _pre);

			// before anything reads a pose this frame
			Physics.Step();
			PrePart(5, ref _pre);

			LinkManager?.GrantLinks();
			PrePart(6, ref _pre);
			double msPre = Lap();

			// scripts after grants so they read settled drives, before components so their writes land before anything reads
			// them this frame
			_scripts?.Update((float)scaledDelta);
			double msScripts = Lap();

			UpdateComponents((float)scaledDelta);
			double msComp = Lap();

			_updateManager?.RunChangeApplications();
			double msChange = Lap();

			// the moved pass and the avatar pass place everything that moved up to here, a cast only needs what moves after
			_updateManager?.ForgetMovedColliders();
			RunFramePasses();
			long _passesEnd = WorldStepper.Clock();

			// deferred WorldTransformChanged before hooks, so a handler re-driving a transform reaches the engine this frame
			_updateManager?.ProcessMovedSlots();
			long _movedEnd = WorldStepper.Clock();

			_hookQueueMs = Engine.RendererQueueFlush?.Invoke() ?? 0.0;
			_updateManager?.ProcessHookUpdates((float)scaledDelta);
			_hookPassesMs = (_passesEnd - _ts) * _mspt;
			_hookMovedMs = (_movedEnd - _passesEnd) * _mspt;
			double msHooks = Lap();

			ProcessDestructions();

			_trashBin?.Update();
			double msEnd = Lap();

			double msTotal = msSync + msPre + msScripts + msComp + msChange + msHooks + msEnd;

			// publish the previous late-pass duration because background worlds skip LateUpdate - xlinka
			LastFrameProfile = new FrameProfile(
				Time.UpdateIndex, msTotal, msSync, msPre, msComp, msChange, msHooks, msEnd, _lastLateMs, msScripts);

			Metrics.UpdatesProcessed++;
			Metrics.TotalUpdateMs += msTotal;
			Metrics.PeakUpdateTimeMs = System.Math.Max(Metrics.PeakUpdateTimeMs, msTotal);
			// exponential average, no ring buffer, and it follows a world getting heavier as it loads
			Metrics.AverageUpdateTimeMs = Metrics.AverageUpdateTimeMs <= 0.0
				? msTotal
				: Metrics.AverageUpdateTimeMs * 0.95 + msTotal * 0.05;

			if (msTotal > SlowFrameMs)
				NoteSlowFrame(msTotal, msSync, msPre, msScripts, msComp, msChange, msHooks, msEnd);
			else if (_slowFrameCount > 0 && Time.TotalTime - _slowWindowStart >= SlowReportWindowSeconds)
				FlushSlowFrameReport();

			// the sync thread waits for this before new-user init, so OnUserJoined has fired and avatars exist. a late
			// update coming this frame sends it instead, see LateUpdateFollows
			if (LateUpdateFollows)
				_refreshOwed = true;
			else
				_session?.Sync?.SignalRefreshFinished();

			// missing-root respawn watchdog, heals a bodyless local user. -xlinka
			if (!Engine.IsDedicatedServer)
				TickMissingRootWatchdog();
		}
		finally
		{
			_hookManager?.ImplementerUnlock();
		}
	}

	public void FixedUpdate(double fixedDelta)
	{
		// physics is on the platform layer and nothing here uses a fixed tick. kept as an entry point for the world
		// manager's pacing loop -xlinka
	}

	public void LateUpdate(double delta)
	{
		WorldThreadId = Environment.CurrentManagedThreadId;

		if (_state != WorldState.Running) return;

		_hookManager?.ImplementerLock(System.Threading.Thread.CurrentThread);
		try
		{
			var scaledDelta = delta * TimeScale;

			long lateStart = WorldStepper.Clock();

			_updateManager?.RunLateUpdates((float)scaledDelta);

			// main pass order, a late components moves fire WorldTransformChanged before the hooks flush -xlinka
			_updateManager?.ProcessMovedSlots();

			_updateManager?.ProcessHookUpdates((float)scaledDelta);

			// the late pass runs a SECOND full hook flush, time it or its cost never shows in the frame numbers -xlinka
			_lastLateMs = (WorldStepper.Clock() - lateStart)
				* 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			Metrics.TotalUpdateMs += _lastLateMs;
		}
		finally
		{
			_hookManager?.ImplementerUnlock();
			if (_refreshOwed)
				OweNoRefresh();
		}
	}

	private double _lastLateMs;

	// THE SYNC CYCLE STARTS AFTER THE LATE UPDATE. -xlinka
	// told at the end of Update the sync thread took the model for its deltas and its next messages right then, and
	// the late update straight after sat waiting on it every cycle, tens to hundreds of ms a frame while a body or an
	// avatar came in. let go after the late pass its turn runs while this machine draws, and the deltas carry what the
	// late pass moved this frame. the world manager sets this for worlds it late updates this frame
	internal bool LateUpdateFollows { get; set; }

	private bool _refreshOwed;

	private void OweNoRefresh()
	{
		_refreshOwed = false;
		_session?.Sync?.SignalRefreshFinished();
	}

	public readonly struct FrameProfile
	{
		public readonly ulong UpdateIndex;
		public readonly double TotalMs;
		public readonly double SyncMs;
		public readonly double PreMs;
		public readonly double CompMs;
		public readonly double ChangeMs;
		public readonly double HooksMs;
		public readonly double EndMs;
		public readonly double LateMs;
		public readonly double ScriptsMs;

		public FrameProfile(ulong updateIndex, double total, double sync, double pre, double comp,
			double change, double hooks, double end, double late, double scripts)
		{
			UpdateIndex = updateIndex;
			TotalMs = total;
			SyncMs = sync;
			PreMs = pre;
			CompMs = comp;
			ChangeMs = change;
			HooksMs = hooks;
			EndMs = end;
			LateMs = late;
			ScriptsMs = scripts;
		}
	}

	public FrameProfile LastFrameProfile { get; private set; }

	private void ProcessInput(float delta)
	{
	}

	private void UpdateCoroutines(float delta)
	{
		// both lists change under _syncLock from any thread. snapshot ready work under the lock, run it outside so a
		// callback scheduling more doesn't re-enter the lock -xlinka
		List<Action>? readyActions = null;
		lock (_syncLock)
		{
			if (_coroutinesToAdd.Count > 0)
			{
				_coroutines.AddRange(_coroutinesToAdd);
				_coroutinesToAdd.Clear();
			}

			for (int i = _delayedActions.Count - 1; i >= 0; i--)
			{
				var d = _delayedActions[i];
				d.Remaining -= delta;
				if (d.Remaining <= 0f)
				{
					(readyActions ??= new List<Action>()).Add(d.Action);
					_delayedActions.RemoveAt(i);
				}
			}

			for (int i = _updateActions.Count - 1; i >= 0; i--)
			{
				var u = _updateActions[i];
				u.Remaining--;
				if (u.Remaining <= 0)
				{
					(readyActions ??= new List<Action>()).Add(u.Action);
					_updateActions.RemoveAt(i);
				}
			}
		}

		if (readyActions != null)
		{
			foreach (var action in readyActions)
			{
				try { action(); }
				catch (Exception ex) { LumoraLogger.Error($"World: delayed action error: {ex}"); }
			}
		}

		// one step per coroutine per update. a coroutine started mid-pass is staged and promoted next update, so this pass
		// isn't disturbed
		if (_coroutines.Count == 0)
			return;

		for (int i = _coroutines.Count - 1; i >= 0; i--)
		{
			var c = _coroutines[i];

			if (c.WaitTask != null)
			{
				if (!c.WaitTask.IsCompleted) continue;
				c.WaitTask = null;
			}
			else if (c.Wait > 0f)
			{
				c.Wait -= delta;
				if (c.Wait > 0f) continue;
			}

			bool moved;
			try { moved = c.Routine.MoveNext(); }
			catch (Exception ex)
			{
				LumoraLogger.Error($"World: coroutine error: {ex}");
				_coroutines.RemoveAt(i);
				continue;
			}

			if (!moved)
			{
				_coroutines.RemoveAt(i);
				continue;
			}

			switch (c.Routine.Current)
			{
				case float f: c.Wait = f; break;
				case double d: c.Wait = (float)d; break;
				case int n: c.Wait = n; break;
				case Task t: c.WaitTask = t; break;
				default: c.Wait = 0f; break; // yield null -> resume next update
			}
		}
	}

	private void UpdateComponents(float delta)
	{
		long started = System.Diagnostics.Stopwatch.GetTimestamp();
		_updateManager?.RunStartups();
		_updateManager?.RunStartupRetries(); // re-drive anything whose startup threw, transient join-window denials
		long startupsEnd = System.Diagnostics.Stopwatch.GetTimestamp();
		_updateManager?.RunUpdates(delta);
		long updatesEnd = System.Diagnostics.Stopwatch.GetTimestamp();

		// after components, an emitter that moved this frame must give the mixer its end position
		Audio?.Update();
		long audioEnd = System.Diagnostics.Stopwatch.GetTimestamp();

		double toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		_compStartupsMs = (startupsEnd - started) * toMs;
		_compUpdatesMs = (updatesEnd - startupsEnd) * toMs;
		_compAudioMs = (audioEnd - updatesEnd) * toMs;
	}

	private void ProcessDestructions()
	{
		_updateManager?.RunDestructions();
	}

	public void RegisterEventReceiver(IWorldEventReceiver receiver)
	{
		foreach (WorldEvent eventType in Enum.GetValues(typeof(WorldEvent)))
		{
			if (receiver.HasEventHandler(eventType))
			{
				_worldEventReceivers[(int)eventType].Add(receiver);
			}
		}
	}

	public void UnregisterEventReceiver(IWorldEventReceiver receiver)
	{
		foreach (WorldEvent eventType in Enum.GetValues(typeof(WorldEvent)))
		{
			if (receiver.HasEventHandler(eventType))
			{
				_worldEventReceivers[(int)eventType].Remove(receiver);
			}
		}
	}

	private void TriggerUserJoinedEvent(User user)
	{
		_joinedUsers.Add(user);
		if (user != null && !_awaitingSpawn.Contains(user))
			_awaitingSpawn.Add(user);
	}

	private void TriggerUserLeftEvent(User user)
	{
		_leftUsers.Add(user);
		_awaitingSpawn.Remove(user);
	}

	// OnWorldSaved only for a save that reached disk, never from the serializer, handlers clear dirty flags on this -xlinka
	public void NotifyWorldSaved(string path)
	{
		_savedWorldPaths.Add(path ?? string.Empty);
	}

	// raises OnWorldSaved on success. use this, not the storage API directly, or the event lies
	public bool SaveToFile(string path, bool encrypt = false)
	{
		if (PublishedWorldCopies.Refuses(this, out var copyRefusal))
		{
			LumoraLogger.Warn($"World: refused to write '{Name}' to a file: {copyRefusal}");
			return false;
		}
		if (!Persistence.WorldStorage.SaveToFile(this, path, encrypt))
			return false;
		NotifyWorldSaved(path);
		MarkContentSaved();
		return true;
	}

	// NOT gated on a receiver, startup dispatches events before component startups run
	// so a receiver registering in the frame of a join would miss the spawn -xlinka
	private void ProcessPendingUserSpawns()
	{
		if (_awaitingSpawn.Count == 0)
			return;

		for (int i = _awaitingSpawn.Count - 1; i >= 0; i--)
		{
			var user = _awaitingSpawn[i];
			if (user == null || user.IsDestroyed)
			{
				_awaitingSpawn.RemoveAt(i);
				continue;
			}

			var root = user.UserRootRef?.Target;
			if (root == null || root.IsDestroyed || root.Slot == null || root.HeadSlot == null)
				continue;

			_awaitingSpawn.RemoveAt(i);
			_spawnedUsers.Add(user);
		}
	}

	private void RunWorldEvents()
	{
		while (_rosterChanges.TryDequeue(out var change))
		{
			try
			{
				(change.Added ? UserAdded : UserRemoved)?.Invoke(change.User);
			}
			catch (Exception ex)
			{
				LumoraLogger.Error($"Error in user roster handler: {ex.Message}");
			}
		}

		if (_joinedUsers.Count > 0)
		{
			foreach (var user in _joinedUsers)
			{
				foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnUserJoined])
				{
					try
					{
						receiver.OnUserJoined(user);
					}
					catch (Exception ex)
					{
						LumoraLogger.Error($"Error in OnUserJoined handler: {ex.Message}");
					}
				}
			}
			_joinedUsers.Clear();
		}

		if (_leftUsers.Count > 0)
		{
			foreach (var user in _leftUsers)
			{
				foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnUserLeft])
				{
					try
					{
						receiver.OnUserLeft(user);
					}
					catch (Exception ex)
					{
						LumoraLogger.Error($"Error in OnUserLeft handler: {ex.Message}");
					}
				}
			}
			_leftUsers.Clear();
		}

		ProcessPendingUserSpawns();

		if (_spawnedUsers.Count > 0)
		{
			foreach (var user in _spawnedUsers)
			{
				foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnUserSpawn])
				{
					try
					{
						receiver.OnUserSpawn(user);
					}
					catch (Exception ex)
					{
						LumoraLogger.Error($"Error in OnUserSpawn handler: {ex.Message}");
					}
				}
			}
			_spawnedUsers.Clear();
		}

		if (_savedWorldPaths.Count > 0)
		{
			foreach (var path in _savedWorldPaths)
			{
				foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnWorldSaved])
				{
					try
					{
						receiver.OnWorldSaved(path);
					}
					catch (Exception ex)
					{
						LumoraLogger.Error($"Error in OnWorldSaved handler: {ex.Message}");
					}
				}
			}
			_savedWorldPaths.Clear();
		}
	}

	public Slot AddSlot(string name = "Slot")
	{
		return RootSlot.AddSlot(name);
	}

	// REFERENCE REMAPPING
	// element registry not the slot tree, a tree walk misses references on elements not parented under a slot -xlinka

	public int ReplaceReferenceTargets(IWorldElement currentTarget, IWorldElement newTarget, bool clearIfIncompatible)
	{
		if (currentTarget == null)
			return 0;

		var single = new Dictionary<RefID, IWorldElement>(1) { [currentTarget.ReferenceID] = newTarget };
		return ReplaceReferenceTargets(single, clearIfIncompatible);
	}

	// driven references left alone, the drive would overwrite
	// incompatible target type, not re-aimed, clearIfIncompatible empties it
	public int ReplaceReferenceTargets(IReadOnlyDictionary<RefID, IWorldElement> replacements, bool clearIfIncompatible)
	{
		if (replacements == null || replacements.Count == 0 || ReferenceController == null)
			return 0;

		// snapshot first, a re-aim fires change callbacks that can touch the data model mid-enumeration
		var found = new List<ISyncRef>();
		foreach (var entry in ReferenceController.AllObjects)
		{
			if (entry.Value is ISyncRef syncRef && !syncRef.Value.IsNull && replacements.ContainsKey(syncRef.Value))
				found.Add(syncRef);
		}

		int changed = 0;
		int refused = 0;
		foreach (var syncRef in found)
		{
			if (syncRef is Networking.Sync.SyncElement { IsDestroyed: true } or Networking.Sync.SyncElement { IsBlockedByDrive: true })
				continue;
			if (!replacements.TryGetValue(syncRef.Value, out var replacement))
				continue;

			try
			{
				if (syncRef.TrySet(replacement))
				{
					changed++;
				}
				else if (clearIfIncompatible)
				{
					syncRef.Clear();
					changed++;
				}
			}
			catch (Exception)
			{
				// gate denied or the member refused. count it and keep going, stopping halfway leaves a worse mess -xlinka
				refused++;
			}
		}

		if (refused > 0)
			LumoraLogger.Warn($"World: {refused} reference(s) could not be re-aimed (denied or refused).");

		return changed;
	}

	private void CreateSessionJoinIndicator()
	{
		if (IsAuthority || LocalUser == null || WorldManager?.FocusedWorld == null)
			return;

		try
		{
			var currentWorld = WorldManager.FocusedWorld;
			
			RunSynchronously(() =>
			{
				SessionJoinIndicator.CreateIndicatorAsync(currentWorld, this, _session!.Sync, indicator =>
				{
					if (indicator != null)
					{
						LumoraLogger.Debug($"Created session join indicator in world '{currentWorld.Name}' for joining '{Name}'");
					}
					else
					{
						LumoraLogger.Warn("Failed to create session join indicator");
					}
				});
			});
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"Error creating session join indicator: {ex.Message}");
		}
	}

	public void Dispose()
	{
		if (IsDisposed)
		{
			LumoraLogger.Warn($"World: Already disposed world '{WorldName.Value}'");
			return;
		}

		LumoraLogger.Log($"World: Disposing world '{WorldName.Value}'");
		using var hold = WorldStepper.HoldPark();

		IsDestroyed = true;
		IsDisposed = true;

		if (_sessionAccessId != null)
			Networking.Web.WebAccess.ForgetSession(_sessionAccessId);

		Action<World>? destroyed;
		lock (_stateLock)
		{
			if (_state != WorldState.Destroyed)
				_state = WorldState.Destroyed;
			destroyed = _whenDestroyed;
			_whenDestroyed = null;
		}
		try { destroyed?.Invoke(this); }
		catch (Exception ex) { LumoraLogger.Error($"World: Error in WhenDestroyed handler during dispose: {ex}"); }

		lock (_syncLock)
		{
			while (_synchronousActions.Count > 0)
			{
				try
				{
					RunTimed(_synchronousActions.Dequeue());
				}
				catch (Exception ex)
				{
					LumoraLogger.Error($"World: Error in disposal synchronous action: {ex}");
				}
			}
		}

		// parked continuations, running these lets a NextUpdate waiter unwind its finally blocks
		// IsDisposed is set so the awaiter cancels the task instead of reentering a dead world -xlinka
		List<Action> parked;
		lock (_syncLock)
		{
			parked = _nextUpdateActions.Select(p => p.Action).ToList();
			_nextUpdateActions.Clear();
		}
		foreach (var action in parked)
		{
			try { action(); }
			catch (Exception ex) { LumoraLogger.Error($"World: Error in disposal next-update action: {ex}"); }
		}

		try
		{
			_session?.Dispose();
			_session = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error disposing session: {ex.Message}");
		}

		try
		{
			SyncController?.Dispose();
			SyncController = null!;
			LinkManager?.Dispose();
			LinkManager = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error disposing sync controller: {ex.Message}");
		}

		foreach (var user in _users.ToList())
		{
			try
			{
				user?.Dispose();
			}
			catch (Exception ex)
			{
				LumoraLogger.Error($"World: Error disposing user: {ex.Message}");
			}
		}

		try
		{
			RootSlot?.Destroy();
			// Destroy queues OnDestroy callbacks, flush them before managers and the ReferenceController clear so components can unregister
			_updateManager?.RunDestructions();
			RootSlot = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error disposing root slot: {ex.Message}");
		}

		try
		{
			// after the destructions above, each component unregisters its own voices first
			Audio?.Dispose();
			Audio = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error disposing audio manager: {ex.Message}");
		}

		_users?.Clear();
		System.Threading.Volatile.Write(ref _userCount, 0);
		_slotsByTag?.Clear();
		_rootSlots?.Clear();
		_joinedUsers?.Clear();
		_leftUsers?.Clear();
		_awaitingSpawn?.Clear();
		_spawnedUsers?.Clear();
		_savedWorldPaths?.Clear();

		if (_worldEventReceivers != null)
		{
			for (int i = 0; i < _worldEventReceivers.Length; i++)
			{
				_worldEventReceivers[i]?.Clear();
			}
		}

		try
		{
			_hookManager?.Dispose();
			_hookManager = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error disposing hook manager: {ex.Message}");
		}

		try
		{
			_trashBin = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error clearing trash bin: {ex.Message}");
		}

		try
		{
			_updateManager = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error clearing update manager: {ex.Message}");
		}

		try
		{
			_refIDAllocator = null!;
			_hookTypes = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error clearing managers: {ex.Message}");
		}

		try
		{
			ReferenceController?.Dispose();
			ReferenceController = null!;
		}
		catch (Exception ex)
		{
			LumoraLogger.Error($"World: Error disposing reference controller: {ex.Message}");
		}

		LumoraLogger.Log($"World: Disposed world '{WorldName.Value}'");
		GcPacer.WorldClosed();
	}
=======
    // authority also lifts a Social or Event freeze for the edit or Session tabs go dead, host included
    // lift = gates authored-content scope, root as source, authority-authored content only, scripts refuse to start -xlinka
    public IDisposable EnterConfigEdit()
    {
        var lockScope = WorldConfigEdit.Enter();
        var root = RootSlot;
        if (!IsAuthority || root == null || _dataModelPermissions == null)
            return lockScope;
        return new ConfigEditScope(lockScope, _dataModelPermissions.EnterAuthoredContentScope(root));
    }

    private sealed class ConfigEditScope : IDisposable
    {
        private IDisposable? _lock;
        private IDisposable? _authored;

        public ConfigEditScope(IDisposable lockScope, IDisposable authored)
        {
            _lock = lockScope;
            _authored = authored;
        }

        public void Dispose()
        {
            _authored?.Dispose();
            _authored = null;
            _lock?.Dispose();
            _lock = null;
        }
    }

    // authority creates it on first access. null on a client until synced, null-check client-side
    public WorldSettings Configuration
    {
        get
        {
            var root = RootSlot;
            if (root == null)
                return null!;
            var settings = root.GetComponent<WorldSettings>();
            if (settings == null && IsAuthority)
            {
                // engine attach of the world config goes inside the edit scope, attaching runs the ctor-seeded defaults through
                // locked members -xlinka
                using var configEdit = WorldConfigEdit.Enter();
                settings = root.AttachComponent<WorldSettings>();
                settings.SeededByEngine = true;
            }
            return settings!;
        }
    }

    public DataModelPermissionController DataModelPermissions => _dataModelPermissions;

    // created on demand on the authority, null on a client until synced
    // made inside the config edit or a world hosted Social or Event refuses it at start and never runs
    public WorldPermissionConfig PermissionConfig
    {
        get
        {
            var root = RootSlot;
            if (root == null)
                return null!;
            var config = root.GetComponent<WorldPermissionConfig>();
            if (config == null && IsAuthority)
            {
                using var configEdit = EnterConfigEdit();
                config = root.AttachComponent<WorldPermissionConfig>();
            }
            return config!;
        }
    }

    // PERMISSION GATE VIEW
    // every one is host-authoritative state a local client can't author -xlinka

    bool IPermissionWorldFacts.IsRunning => _state == WorldState.Running;

    IPermissionActor? IPermissionWorldFacts.LocalActor => LocalUser;

    IPermissionTarget? IPermissionWorldFacts.SlotRegistry => SlotRegistryElement;

    IPermissionTarget? IPermissionWorldFacts.FindTarget(ulong id)
        => ReferenceController?.GetObjectOrNull(new RefID(id)) as IPermissionTarget
            ?? (s_leavingSlot is { } leaving && leaving.ReferenceID.RawValue == id ? leaving : null);

    // already out of the id table by then, and the gate still has to see whose body it was part of -xlinka
    [ThreadStatic] private static Slot? s_leavingSlot;

    // batch under validation or null. set by SyncController in ValidateDeltaMessages, read only by BatchClaimsGrab
    // a grab is several records in one batch, all judged before any decode, holder checks see pre-batch state, a pickup
    // needs post-batch -xlinka
    internal Networking.Sync.BinaryMessageBatch? ValidatingBatch { get; set; }

    // true when the batch under validation also has a record making this actor the holder of that grabbable
    // peeks at another record in the same stream so it saves and restores the shared reader position, the caller is
    // mid-record and decode re-seeks by offset -xlinka
    bool IPermissionWorldFacts.BatchClaimsGrab(IPermissionGrabSurface surface, IPermissionActor actor)
    {
        var batch = ValidatingBatch;
        if (batch == null || surface == null || actor is not User claimant)
            return false;

        var holderCarrier = surface as Components.IGrabHolderSurface
            ?? (surface as Slot)?.GrabSurface as Components.IGrabHolderSurface;
        if (holderCarrier == null || (holderCarrier is Component holderComponent && holderComponent.IsDestroyed))
            return false;

        int index = batch.FindDataRecordIndex(holderCarrier.GrabHolderRefId);
        if (index < 0)
            return false;

        var reader = batch.SeekDataRecord(index);
        var stream = reader.BaseStream;
        if (!stream.CanSeek)
            return false;

        long resume = stream.Position;
        RefID claimed;
        try
        {
            claimed = new RefID(reader.ReadUInt64());
        }
        catch (Exception)
        {
            // a truncated record proves nothing, the record itself gets judged separately
            return false;
        }
        finally
        {
            stream.Position = resume;
        }

        return ReferenceController?.GetObjectOrNull(in claimed) is Components.Interaction.Grabber grabber
            && !grabber.IsDestroyed
            && ReferenceEquals(grabber.OwningUser, claimant);
    }

    // PERSISTENCE
    // permissions arent serialized, runtime policy derived from ownership and authority

    private const int WorldFormatVersion = 1;

    // real save so On Saving runs first and what it sets gets written
    // the content hash below is not a save and runs nothing
    public DataTreeDictionary SaveWorld()
    {
        Scripting.ScriptLifecycle.Saving(this, RootSlot);
        return SaveWorld(new ReferenceTranslator());
    }

    // references numbered from RefIDs so an unchanged world hashes the same. equal hashes, saving writes nothing new
    public byte[] ContentHash()
        => System.Security.Cryptography.SHA256.HashData(DataTreeConverter.SaveToBytes(SaveWorld(ReferenceTranslator.Numbered())));

    private byte[]? _savedContent;

    public void MarkContentSaved() => _savedContent = ContentHash();

    // taken after a moment, first update still settles spawn assembler and mesh bounds stuff that reads as edits
    // a save landing first took its own baseline, this one stands down
    public void MarkContentSavedWhenSettled()
        => RunInSeconds(2f, () =>
        {
            if (_savedContent == null && !IsDisposed)
                MarkContentSaved();
        });

    // hashes the whole world, occasional check, not every frame. a change undone again counts as nothing
    public bool HasUnsavedChanges()
        => !IsSessionStartPending && (_savedContent == null || !ContentHash().AsSpan().SequenceEqual(_savedContent));

    public string? SavedItemId
    {
        get => _savedItemId;
        set
        {
            if (_savedItemId == value)
                return;
            _savedItemId = value;
            // bans go by the record, a first save takes the ones this session already made along
            if (IsAuthority)
                Security.BanManager.KeyOf(this);
            Session?.RefreshWorldClaim();
        }
    }
    private string? _savedItemId;

    // published world opened on this machine, id, listing ticket, mature flag
    // local only, never in the save, the id belongs to the record not the file
    public string? PublishedWorldId { get; private set; }
    public string? PublishedWorldTicket { get; private set; }
    public bool PublishedWorldMature { get; private set; }

    public void SetPublishedWorld(string worldId, string ticket, bool mature)
    {
        PublishedWorldId = worldId;
        PublishedWorldTicket = ticket;
        PublishedWorldMature = mature;
        if (IsAuthority)
            Security.BanManager.KeyOf(this);
        Session?.RefreshWorldClaim();
    }

    // 18+ if the published world is mature or the host marked the session. GetComponent on the root, attaches nothing
    public bool SessionMature => PublishedWorldMature || RootSlot?.GetComponent<WorldSettings>()?.Mature.Value == true;

    public string? ListingWorldId => PublishedWorldId ?? (string.IsNullOrEmpty(_savedItemId) ? null : "L-" + _savedItemId);

    // minted locally, never on the wire, so no host can claim another sessions. see AccessWorld
    public string SessionAccessId => _sessionAccessId ??= Networking.Web.AccessWorld.SessionPrefix + Guid.NewGuid().ToString("N");
    private string? _sessionAccessId;

    // a guest's world id as the session directory listed it for the session joined, never what the host says. null
    // when the join came any other way, a LAN find, an invite or a link. see AccessWorld - xlinka
    public string? JoinedWorldId { get; internal set; }

    public string? SavedItemAccount { get; set; }
    public string? SavedItemName { get; set; }
    // name the session was hosted under if it had its own. lasts the session, saves write it and a first save names the
    // item with it
    public string? OwnWorldName { get; set; }
    public string? SavedItemFolder { get; set; }
    // group or sharer owning the item, null when it's the account's own
    public string? SavedItemOwner { get; set; }
    // item version this world stands on, from opening it or this machine's last save. null = unknown, a save goes over
    // whatever is there
    public long? SavedItemVersion { get; set; }

    private DataTreeDictionary SaveWorld(ReferenceTranslator translator)
    {
        // bones a chain swings here go in at rest, a swinging tail isnt an unsaved change either -xlinka
        var control = new SaveControl(RootSlot, translator) { SwungBones = Components.SpringChain.RestForSave(this) };

        // another account's protected objects stay out of this account's save, broken ones too
        Security.ItemSeals.LeaveOutOfWorldSave(this, control);

        // reserve ids for every referenced member before serializing or a plain ref only resolves on load if its target was written first
        control.TrackReferencedAssets();
        control.ReserveSubtreeIdentities(RootSlot);
        var kept = new List<Component>();
        var carried = new List<Slot>();
        control.CollectUnsavedAssets(RootSlot, kept, carried);
        foreach (var slot in carried)
            control.ReserveSubtreeIdentities(slot);
        foreach (var asset in kept)
            control.ReserveWorkerIdentities(asset);

        // tree first so type versions are collected before they're stored
        var rootNode = RootSlot.Save(control);

        DataTreeList? carriedNode = null;
        if (carried.Count > 0)
        {
            carriedNode = new DataTreeList();
            foreach (var slot in carried)
                carriedNode.Add(slot.SaveDetached(control));
        }
        DataTreeList? keptNode = null;
        if (kept.Count > 0)
        {
            keptNode = new DataTreeList();
            foreach (var asset in kept)
                keptNode.Add(WorkerSaveLoad.SaveWorker(asset, control));
        }

        var dictionary = new DataTreeDictionary();
        dictionary.Add("FormatVersion", WorldFormatVersion);
        dictionary.Add("Name", OwnWorldName ?? WorldName.Value);

        var typeVersions = new DataTreeDictionary();
        control.StoreTypeVersions(typeVersions);
        dictionary.Add("TypeVersions", typeVersions);

        dictionary.Add("Root", rootNode);
        if (carriedNode != null)
            dictionary.Add(KeptSlotsKey, carriedNode);
        if (keptNode != null)
            dictionary.Add(KeptAssetsKey, keptNode);
        return dictionary;
    }

    private const string KeptAssetsKey = "Assets";
    private const string KeptSlotsKey = "Dependencies";
    private const string KeptAssetsSlotName = "Kept Assets";

    private void LoadKeptAssets(DataTreeDictionary dictionary, LoadControl control)
    {
        var slots = dictionary.TryGetList(KeptSlotsKey);
        var assets = dictionary.TryGetList(KeptAssetsKey);
        if ((slots?.Children.Count ?? 0) == 0 && (assets?.Children.Count ?? 0) == 0)
            return;
        var holder = RootSlot.FindChildOrAdd(KeptAssetsSlotName);
        if (slots != null)
        {
            foreach (var entry in slots.Children)
                holder.AddSlot(string.Empty).Load(entry, control);
        }
        if (assets != null)
            holder.AttachSavedComponents(assets, control);
    }

    public void LoadWorld(DataTreeDictionary dictionary)
    {
        using var configEdit = WorldConfigEdit.Enter();
        var translator = new ReferenceTranslator();
        var control = new LoadControl(this, translator);

        try
        {
            if (dictionary.TryGetDictionary("TypeVersions") is { } typeVersions)
                control.LoadTypeVersions(typeVersions);

            if (dictionary.ContainsKey("Name"))
                WorldName.Value = dictionary.ExtractOrDefault("Name", WorldName.Value);

            if (dictionary.TryGetNode("Root") is { } rootNode)
                RootSlot.Load(rootNode, control);
            LoadKeptAssets(dictionary, control);

            // loaded into a running authority world so re-apply the modes preset, otherwise StartRunning does it
            if (_state == WorldState.Running && IsAuthority)
            {
                WorldModePermissions.Apply(this, Mode);
                RootSlot?.GetComponent<WorldPermissionConfig>()?.Republish();
            }
        }
        finally
        {
            // always resolve deferred refs and report leftovers, even after a throw, or a partial load leaves dangling waiters
            // the throw still reaches WorldStorage.LoadFromFile so it can fall back to the template
            control.FinishLoad();
        }
    }

    public const double StagedLoadBudgetMs = 6.0;

    public static long StagedBudgetTicks => (long)(StagedLoadBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);

    private Func<bool>? _stagedLoad;
    private Func<int>? _stagedLeft;
    private int _stagedLoadCount;

    public void BeginStagedWork(Func<bool> bite, Func<int>? left = null)
    {
        _stagedLoadCount = 0;
        _stagedLeft = left;
        _stagedLoad = bite;
    }

    // staged work done so far, for the loading line
    public void CountStagedWork(int done) => _stagedLoadCount += done;

    public bool IsStagedLoading => _stagedLoad != null;
    public int StagedLoadCount => _stagedLoadCount;

    public int StagedLoadLeft => _stagedLoad != null && _stagedLeft != null ? _stagedLeft() : -1;

    // one bite, true when nothing is left. a bite that throws ends the load
    public bool StepStagedLoad()
    {
        var bite = _stagedLoad;
        if (bite == null)
            return true;
        bool done = true;
        try
        {
            done = bite();
        }
        finally
        {
            if (done)
            {
                _stagedLoad = null;
                _stagedLeft = null;
            }
        }
        return done;
    }

    public void BeginStagedLoad(DataTreeDictionary dictionary, Action<bool>? whenDone = null)
    {
        var control = new LoadControl(this, new ReferenceTranslator());
        var later = new Queue<(Slot Slot, DataTreeNode Node)>();
        bool started = false;
        BeginStagedWork(() =>
        {
            bool whole = false;
            try
            {
                using var configEdit = WorldConfigEdit.Enter();
                long until = System.Diagnostics.Stopwatch.GetTimestamp() + StagedBudgetTicks;
                if (!started)
                {
                    started = true;
                    if (dictionary.TryGetDictionary("TypeVersions") is { } typeVersions)
                        control.LoadTypeVersions(typeVersions);
                    if (dictionary.ContainsKey("Name"))
                        WorldName.Value = dictionary.ExtractOrDefault("Name", WorldName.Value);
                    if (dictionary.TryGetNode("Root") is { } rootNode)
                        RootSlot.LoadShallow(rootNode, control, later);
                }
                while (later.Count > 0 && System.Diagnostics.Stopwatch.GetTimestamp() < until)
                {
                    var (slot, node) = later.Dequeue();
                    if (!slot.IsDestroyed)
                        slot.LoadShallow(node, control, later);
                    CountStagedWork(1);
                }
                if (later.Count > 0)
                    return false;
                LoadKeptAssets(dictionary, control);
                if (_state == WorldState.Running && IsAuthority)
                {
                    WorldModePermissions.Apply(this, Mode);
                    RootSlot?.GetComponent<WorldPermissionConfig>()?.Republish();
                }
                whole = true;
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"World: loading '{Name}' failed: {ex}");
            }
            // done whole or not, refs resolve and leftovers get reported either way, same as LoadWorld
            control.FinishLoad();
            whenDone?.Invoke(whole);
            return true;
        }, () => later.Count);
    }

    public string GetDiagnostics()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"World: {Name}");
        sb.AppendLine($"State: {State}");
        sb.AppendLine($"SessionID: {SessionID?.Value ?? "N/A"}");
        sb.AppendLine($"IsAuthority: {IsAuthority}");
        sb.AppendLine($"Users: {UserCount}");
        sb.AppendLine($"TotalTime: {TotalTime:F2}s");
        sb.AppendLine($"SyncTick: {SyncTick}");
        sb.AppendLine($"StateVersion: {StateVersion}");
        sb.AppendLine($"Metrics: {_metrics}");
        return sb.ToString();
    }

    internal void UpdateMetrics()
    {
        _metrics.SlotCount = RootSlot?.GetDescendants(true).Count() ?? 0;
        _metrics.ComponentCount = RootSlot?.GetDescendants(true).Sum(s => s.ComponentCount) ?? 0;
        _metrics.RefIDsAllocated = ReferenceController?.ObjectCount ?? 0;
    }

    public event Action<Slot> OnSlotAdded = null!;

    public event Action<Slot> OnSlotRemoved = null!;

    public World()
    {
        WorldName = new Sync<string>(null, "New World");
        SessionID = new Sync<string>(null, Guid.NewGuid().ToString());
        _hookManager = new HookManager(this);
        _trashBin = new TrashBin(this);
        _refIDAllocator = new RefIDAllocator(this);
        _hookTypes = new HookTypeRegistry();
        _updateManager = new UpdateManager(this);
        _dataModelPermissions = new DataModelPermissionController(this);
        _dataModelPermissions.AddRule(new WorldConfigProtectionRule(this));
        _dataModelPermissions.AddRule(new WorldRootProtectionRule(this));
        _dataModelPermissions.AddRule(new UserPartProtectionRule());
        _dataModelPermissions.AddRule(new AvatarEditProtectionRule(this));
        _dataModelPermissions.AddRule(new PackageMarkRule());
        _dataModelPermissions.AddRule(new SimulatedBodyRule(this));
        Audio = new Audio.WorldAudioManager(this);

        int length = Enum.GetValues(typeof(WorldEvent)).Length;
        _worldEventReceivers = new List<IWorldEventReceiver>[length];
        for (int i = 0; i < length; i++)
        {
            _worldEventReceivers[i] = new List<IWorldEventReceiver>();
        }
    }

    // only the userspace bootstrap sets this. names, focus, local slot ids, saves, network data and assigning
    // WorldManager.UserspaceWorld can't grant it
    public bool IsUserspace { get; private init; }

    internal static World CreateUserspace(Engine engine, Action<World> init)
        => CreateLocalWorld(engine, "Userspace", init, userspace: true);

    public static World LocalWorld(Engine engine, string name, Action<World> init = null!)
        => CreateLocalWorld(engine, name, init, userspace: false);

    private static World CreateLocalWorld(Engine engine, string name, Action<World> init, bool userspace)
    {
        var world = new World { IsUserspace = userspace };
        world.WorldName.Value = name;
        world.AuthorityID = -1; // local-only, no authority
        world.LocalID = -1;
        world.IsDestroyed = false;
        world.IsDisposed = false;

        world.Initialize();

        // init callback first so event receivers like UserSpawnPoint are registered
        init?.Invoke(world);

        // fires OnUserJoined, UserSpawnPoint is ready by now
        world.CreateHostUser("LocalUser");

        world.StartRunning();
        LumoraLogger.Log($"Local world '{name}' created and started");

        return world;
    }

    public static World StartSession(Engine engine, string name, ushort port, string hostUserName = null!, Action<World> init = null!)
    {
        return StartSession(engine, name, port, hostUserName, SessionVisibility.Private, 16, init);
    }

    public static World StartSession(
        Engine engine,
        string name,
        ushort port,
        string hostUserName,
        SessionVisibility visibility,
        int maxUsers = 16,
        Action<World> init = null!)
    {
        var world = BeginSession(name, port, hostUserName, visibility, maxUsers);

        // init callback first so event receivers like UserSpawnPoint are registered
        init?.Invoke(world);

        world.CompleteSessionStart(name, port, hostUserName, visibility);
        return world;
    }

    // data model, config and network listener, before any content exists
    // split from StartSession so a saved world's payload can be prepared off-thread before CompleteSessionStart -xlinka
    private static World BeginSession(
        string name,
        ushort port,
        string hostUserName,
        SessionVisibility visibility,
        int maxUsers)
    {
        var world = new World();
        world.WorldName.Value = name;
        world.AuthorityID = 0; // this instance is authority
        world.LocalID = 0;
        world.IsDestroyed = false;
        world.IsDisposed = false;

        world.Initialize();

        // engine path, seeds the config inside the edit scope -xlinka
        using (WorldConfigEdit.Enter())
        {
            world.Configuration.MaxUsers.Value = global::System.Math.Max(1, maxUsers);
            world.Configuration.AllowJoin.Value = true;
            world.Configuration.IsPublic.Value = visibility == SessionVisibility.Public;
            world.Configuration.AccessLevel.Value = visibility switch
            {
                SessionVisibility.LAN => WorldAccessLevel.LAN,
                SessionVisibility.Contacts => WorldAccessLevel.Contacts,
                SessionVisibility.Public => WorldAccessLevel.Anyone,
                _ => WorldAccessLevel.Private,
            };
        }

        var metadata = new SessionMetadata
        {
            Name = name,
            HostUsername = hostUserName ?? Environment.MachineName,
            HostMachineId = Environment.MachineName,
            Visibility = visibility,
            MaxUsers = world.Configuration.MaxUsers.Value
        };

        // creates the LNL listener, no user yet
        world.StartSessionNetwork(port, metadata);

        world.SessionID.Value = world._session?.Metadata?.SessionId ?? SessionIdentifier.Generate();

        return world;
    }

    private void CompleteSessionStart(string name, ushort port, string hostUserName, SessionVisibility visibility)
    {
        // after the content is in, so the hosted name wins over one a loaded save carried -xlinka
        if (!string.IsNullOrWhiteSpace(name) && Configuration is { } config)
        {
            using (WorldConfigEdit.Enter())
                config.SessionName.Value = name;
        }
        // always this session's id, overriding one a loaded save carried from its last host
        if (Configuration is { } settings)
        {
            using (WorldConfigEdit.Enter())
                settings.SessionId.Value = _session?.Metadata?.SessionId ?? string.Empty;
        }

        CreateHostUser(hostUserName);

        StartRunning();
        LumoraLogger.Log($"Session '{name}' started on port {port} with visibility {visibility}");
    }

    // payload runs on a task so no world access in it. world stays pre-Running till it lands -xlinka
    public static World StartSessionDeferred<T>(
        Engine engine,
        string name,
        ushort port,
        string hostUserName,
        SessionVisibility visibility,
        int maxUsers,
        Func<T> prepare,
        Action<World, T> integrate)
    {
        var world = BeginSession(name, port, hostUserName, visibility, maxUsers);
        var payload = Task.Run(prepare);
        bool integrated = false;
        bool loaded = false;

        world._pendingSessionStart = () =>
        {
            if (!integrated)
            {
                if (!payload.IsCompleted)
                    return false;

                T value = default!;
                try
                {
                    value = payload.GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"World: preparing '{name}' failed: {ex}");
                }

                // platform node creation is collected, not run, so integrating the tree costs data model work only
                // nodes get built below a bite per frame with the world held pre-Running. a staged load keeps collecting until
                // its last bite
                world.BeginDeferredHookCreation();
                try
                {
                    integrate(world, value);
                }
                catch (Exception ex)
                {
                    // the world is already registered here, so log and keep an empty live world. bubbling up would leave a zombie -xlinka
                    LumoraLogger.Error($"World: integrating '{name}' failed: {ex}");
                }

                integrated = true;
            }

            if (!loaded)
            {
                bool done;
                try
                {
                    done = world.StepStagedLoad();
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"World: loading '{name}' failed: {ex}");
                    done = true;
                }
                if (!done)
                    return false;
                loaded = true;
                world.EndDeferredHookCreation();
            }

            if (!world.DrainDeferredHookCreations())
                return false;

            // cleared before Running so Running handlers see a fully loaded world
            world._pendingSessionStart = null;
            world.CompleteSessionStart(name, port, hostUserName, visibility);
            return true;
        };

        return world;
    }

    // deferred start still waiting on its payload. no host user yet, so don't focus or tick it
    public bool IsSessionStartPending => _pendingSessionStart != null;

    // the world manager calls it once a frame on the world thread. public like Update, a tick entry point, not for components
    public void TickPendingSessionStart()
    {
        var pending = _pendingSessionStart;
        if (pending == null)
            return;

        if (IsDestroyed || IsDisposed)
        {
            _pendingSessionStart = null;
            return;
        }

        try
        {
            if (pending())
                _pendingSessionStart = null;
        }
        catch (Exception ex)
        {
            _pendingSessionStart = null;
            LumoraLogger.Error($"World: deferred session start failed: {ex}");
        }
    }

    public static World JoinSession(Engine engine, string name, Uri address)
    {
        var world = new World();
        world.WorldName.Value = name;
        world.SessionID.Value = "Unknown"; // will be set by server
        world.AuthorityID = 0; // server is authority
        world.LocalID = -1; // will be assigned by server
        world.IsDestroyed = false;
        world.IsDisposed = false;

        // client init, LOCAL RefID space so ids don't collide with the host's authority ids
        world.Initialize(isAuthority: false);

        world.JoinSession(address);

        // goes Running once the connection succeeds
        LumoraLogger.Log($"Joining session at {address}");

        return world;
    }

    public static async Task<World?> JoinSessionAsync(Engine engine, string name, Uri address)
    {
        var world = new World();
        world.WorldName.Value = name;
        world.SessionID.Value = "Unknown"; // will be set by server
        world.AuthorityID = 0; // server is authority
        world.LocalID = -1; // will be assigned by server
        world.IsDestroyed = false;
        world.IsDisposed = false;

        // client init, LOCAL RefID space so ids don't collide with the host's authority ids
        world.Initialize(isAuthority: false);

        var joined = await world.JoinSessionAsync(address);
        if (!joined)
        {
            return null;
        }

        LumoraLogger.Log($"Joining session at {address}");
        return world;
    }

    public void Initialize(bool isAuthority = true)
    {
        if (_state != WorldState.Created) return;

        _initState = InitializationState.Created;
        InitializationFailureReason = "";
        LumoraLogger.Debug($"World initializing data model (isAuthority={isAuthority})");

        // create reference controller BEFORE anything else
        ReferenceController = new ReferenceController(this);

        // sync controller next, needs no RefID
        SyncController = new SyncController(this);
        LumoraLogger.Debug("SyncController initialized");

        LinkManager = new LinkManager(this);
        LumoraLogger.Debug("LinkManager initialized");

        // needs SyncController up so the type index table registers for replication
        Workers = new WorkerManager(this);

        // replicators get the same RefIDs on client and host
        _slotCollection = new Networking.Sync.ReplicatedSlotCollection();
        _slotCollection.Initialize(this, null);
        _userCollection = new Networking.Sync.ReplicatedUserCollection();
        _userCollection.Initialize(this, null);
        LumoraLogger.Debug($"Network Collection initialized: SlotCollection={_slotCollection.ReferenceID}, UserCollection={_userCollection.ReferenceID}");

        // clients make shared structures like RootSlot in authority RefID space so incoming ParentSlotRef and other refs
        // resolve
        // local-only structures use LocalAllocationBlockBegin where theyre made
        if (!isAuthority)
        {
            LumoraLogger.Debug("Client: Using authority RefID space for shared world structures");
        }

        // authority RefID space on host and client
        RootSlot = new Slot();
        RootSlot.SlotName.Value = "Root";
        RootSlot.Initialize(this);
        // first thing on guest and host, even an empty worlds root cant be disabled, moved or destroyed -xlinka
        RootSlot.MarkAsWorldRoot();
        RegisterSlot(RootSlot);

        // WorldDriver owns scene attachment, World never touches scene nodes - xlinka

        // network starts via StartSession() or JoinSession(), never automatically

        // clients never go Running here, they wait for the full state. only local/authority worlds go Running immediately
        if (_slotCollection != null && _slotCollection.IsInInitPhase)
        {
            _slotCollection.EndInitPhase();
        }
        if (_userCollection != null && _userCollection.IsInInitPhase)
        {
            _userCollection.EndInitPhase();
        }
        LumoraLogger.Log($"World '{WorldName.Value}' initialized successfully - state={_state}, initState={_initState}");
    }

    public Slot GetOrCreateUsersSlot()
    {
        var usersSlot = FindSlotsByTag("UserRoot").FirstOrDefault();

        if (usersSlot == null)
        {
            usersSlot = RootSlot.AddSlot("Users");
            usersSlot.Tag.Value = "UserRoot";
            LumoraLogger.Debug("Created Users container slot in world");
        }

        // no UserRootPart here, the users container is a plain parent. each user gets one from UserSpawnPoint

        return usersSlot;
    }


    internal void RegisterSlot(Slot slot)
    {
        if (slot == null) return;

        // InitializeFromReplicator may have registered it already
        if (!ReferenceController.ContainsObject(slot.ReferenceID))
        {
            ReferenceController?.RegisterObject(slot);
        }
        Metrics.SlotCount++;
        if (_heldReactions is { } held && _heldReactionsThread == Environment.CurrentManagedThreadId)
            held.Slots.Add(slot);

        if (!slot.IsLocalElement && _slotCollection != null && !_slotCollection.ContainsKey(slot.ReferenceID))
        {
            _slotCollection.Add(slot.ReferenceID, slot, isNewlyCreated: true, skipSync: false);
        }

        if (!string.IsNullOrEmpty(slot.Tag.Value))
        {
            if (!_slotsByTag.TryGetValue(slot.Tag.Value, out var slots))
            {
                slots = new List<Slot>();
                _slotsByTag[slot.Tag.Value] = slots;
            }
            slots.Add(slot);
        }

        if (slot.IsRootSlot)
        {
            _rootSlots.Add(slot);
        }

        OnSlotAdded?.Invoke(slot);
    }

    internal void UnregisterSlot(Slot slot)
    {
        if (slot == null) return;

        ReferenceController?.UnregisterObject(slot.ReferenceID);
        Metrics.SlotCount--;

        if (!slot.IsLocalElement)
        {
            var outer = s_leavingSlot;
            s_leavingSlot = slot;
            try
            {
                _slotCollection?.Remove(slot.ReferenceID);
            }
            finally
            {
                s_leavingSlot = outer;
            }
        }

        if (!string.IsNullOrEmpty(slot.Tag.Value))
        {
            if (_slotsByTag.TryGetValue(slot.Tag.Value, out var slots))
            {
                slots.Remove(slot);
            }
        }

        _rootSlots.Remove(slot);
        OnSlotRemoved?.Invoke(slot);
    }

    internal void RegisterComponent(Component component)
    {
        if (component == null) return;
        if (!ReferenceController.ContainsObject(component.ReferenceID))
        {
            ReferenceController?.RegisterObject(component);
        }
        Metrics.ComponentCount++;
    }

    internal void UnregisterComponent(Component component)
    {
        if (component == null) return;
        ReferenceController?.UnregisterObject(component.ReferenceID);
        Metrics.ComponentCount--;
    }

    public IEnumerable<KeyValuePair<RefID, IWorldElement>> GetAllElements()
    {
        return ReferenceController?.AllObjects ?? Array.Empty<KeyValuePair<RefID, IWorldElement>>();
    }

    public IWorldElement FindElement(RefID refID)
    {
        return (ReferenceController?.GetObjectOrNull(refID)) ?? null!;
    }

    public IWorldElement FindElement(ulong refID)
    {
        return FindElement(new RefID(refID));
    }

    public IWorldElement TryRetrieveFromTrash(ulong tick, RefID id)
    {
        return (ReferenceController?.TryRetrieveFromTrash(tick, id)) ?? null!;
    }

    public IEnumerable<Slot> FindSlotsByTag(string tag)
    {
        if (_slotsByTag.TryGetValue(tag, out var slots))
        {
            return slots.ToArray();
        }
        return Array.Empty<Slot>();
    }

    public Slot FindSlotByName(string name)
    {
        return FindSlotByNameRecursive(RootSlot, name);
    }

    private Slot FindSlotByNameRecursive(Slot slot, string name)
    {
        if (slot.SlotName.Value == name)
            return slot;

        foreach (var child in slot.Children)
        {
            var found = FindSlotByNameRecursive(child, name);
            if (found != null) return found;
        }
        foreach (var child in slot.LocalChildren)
        {
            var found = FindSlotByNameRecursive(child, name);
            if (found != null) return found;
        }

        return null!;
    }

    public void DestroyWorld()
    {
        if (_state == WorldState.Destroyed) return;

        LumoraLogger.Log($"Destroying world '{WorldName.Value}'...");

        _state = WorldState.Destroyed;

        foreach (var slot in _rootSlots.ToArray())
        {
            slot.Destroy();
        }

        _slotsByTag.Clear();
        _rootSlots.Clear();
        _users.Clear();
        System.Threading.Volatile.Write(ref _userCount, 0);

        _hookManager?.Dispose();

        ReferenceController?.Reset();

        // WorldDriver owns scene cleanup - xlinka
    }

    public void AddUser(User user)
    {
        if (user == null) return;

        // host rejects banned users, never ban-checks its own user
        if (IsAuthority && LocalUser != null && user != LocalUser
            && Security.BanManager.IsBanned(user.AccountId?.Value, user.MachineID?.Value, this))
        {
            LumoraLogger.Warn($"Rejecting banned user '{user.UserName.Value}'");
            return;
        }

        lock (_users)
        {
            if (!_users.Contains(user))
            {
                _users.Add(user);
                System.Threading.Volatile.Write(ref _userCount, _users.Count);
                _rosterChanges.Enqueue((user, true));
                // the User ctor may have registered it already
                if (!ReferenceController.ContainsObject(user.ReferenceID))
                {
                    ReferenceController?.RegisterObject(user);
                }

                if (_userCollection != null && !_userCollection.ContainsKey(user.ReferenceID))
                {
                    using (EnterUserListScope())
                        _userCollection.Add(user.ReferenceID, user, isNewlyCreated: true, skipSync: false);
                }

                // a peer's user copy exists before its fields decode, so the name can be empty here
                if (string.IsNullOrEmpty(user.UserName.Value))
                    LumoraLogger.Debug($"User added to world: (name still decoding) {user.ReferenceID}");
                else
                    LumoraLogger.Log($"User added to world: {user.UserName.Value} {user.ReferenceID}");

                if (IsAuthority)
                {
                    TriggerUserJoinedEvent(user);
                }

                _session?.OnUserCountChanged(_users.Count);
            }
        }
    }

    internal void AddUserToCollection(User user, RefID id, bool isNewlyCreated)
    {
        if (user == null || _userCollection == null)
        {
            return;
        }

        if (!_userCollection.ContainsKey(id))
        {
            using (EnterUserListScope())
                _userCollection.Add(id, user, isNewlyCreated, skipSync: false);
        }
    }

    // user list sits outside the Social/Event freeze, under it joiners are turned away and leavers never removed
    // only the list operation runs in the scope, joined and left events are queued and run outside it -xlinka
    private IDisposable? EnterUserListScope() => IsAuthority ? _dataModelPermissions?.EnterSystemBypass() : null;

    internal IDisposable? EnterHostRigScope(Slot? under)
    {
        if (HostItemByte == 0 || under == null || under.IsDestroyed || LocalUser is not { } host || !ReferenceEquals(under.ActiveUser, host))
            return null;
        return EnterLocalUserAllocation();
    }

    internal byte HostItemByte => _hostItemByte != 0 && IsAuthority && _dataModelPermissions.SocialLock ? _hostItemByte : (byte)0;

    public void RemoveUser(User user)
    {
        if (user == null) return;

        lock (_users)
        {
            bool removed = _users.Remove(user);
            if (removed)
                _rosterChanges.Enqueue((user, false));
            System.Threading.Volatile.Write(ref _userCount, _users.Count);
            ReferenceController?.UnregisterObject(user.ReferenceID);

            bool listed;
            using (EnterUserListScope())
                listed = _userCollection?.Remove(user.ReferenceID) ?? false;

            // user list calls UnregisterUser back here so a leave arrives twice, only the removing call goes on
            if (!removed && !listed)
                return;

            LumoraLogger.Log($"User removed from world: {user.UserName.Value}");

            // authority only, host handles user lifecycle events
            if (IsAuthority)
            {
                var userByte = user.AllocationID.Value;
                if (!RefIDConstants.IsValidUserByte(userByte))
                    userByte = user.ReferenceID.GetUserByte();

                // the item byte leaves with its user, same as the join byte
                var itemByte = user.ItemAllocationID.Value;
                if (RefIDConstants.IsValidUserByte(itemByte) && itemByte != userByte)
                {
                    ReferenceController?.PurgeUserByte(itemByte);
                    _refIDAllocator?.ReleaseUserAllocation(itemByte);
                    if (itemByte == _hostItemByte)
                        _hostItemByte = 0;
                }

                // purge ALL of this users objects, streams, body slots, from the RefID registry not only the User
                // leftovers stay registered and the next joiner on this byte collides, "RefID collision! User[NNN]:... already
                // registered" -xlinka
                ReferenceController?.PurgeUserByte(userByte);

                // released bytes stay reserved for their session owner and can be reclaimed only by the authority.
                // never reuse another owner's byte while any of their objects remain - xlinka
                if (!HandOnToSameHolder(user, userByte))
                    _refIDAllocator?.ReleaseUserAllocation(userByte);

                LinkManager?.ScheduleGrantRecheck();

                TriggerUserLeftEvent(user);
            }

            _session?.OnUserCountChanged(_users.Count);
        }
    }

    // holder is still here on another visit, a rejoin before this one timed out or a second machine on the same account,
    // with no item byte, so this byte becomes it and what was made in it stays theirs. caller holds _users -xlinka
    private bool HandOnToSameHolder(User leaver, byte userByte)
    {
        var holder = _refIDAllocator?.HolderOf(userByte);
        if (string.IsNullOrEmpty(holder))
            return false;
        for (int i = 0; i < _users.Count; i++)
        {
            var other = _users[i];
            if (ReferenceEquals(other, leaver) || other.IsDestroyed || other.ItemAllocationID.Value != 0
                || RefIDAllocator.HolderKey(other.AccountId.Value, other.MachineID.Value) != holder)
                continue;
            using (EnterUserListScope())
                other.ItemAllocationID.Value = userByte;
            LumoraLogger.Log($"User byte {userByte} stays with '{other.UserName.Value}', the same person on another visit");
            return true;
        }
        return false;
    }

    internal void RegisterUser(User user) => AddUser(user);

    internal void UnregisterUser(User user) => RemoveUser(user);

    public void SetLocalUser(User user)
    {
        if (user == null)
        {
            LumoraLogger.Warn("SetLocalUser(null) ignored.");
            return;
        }

        // one-shot, first valid assignment wins. the SAME user again is a quiet no-op, grant claim and User.Initialize race
        // to set it
        // a DIFFERENT user is a bug, mismatched grant or wrong RefID, rejected loudly, the actor never gets repointed -xlinka
        if (_localUserSet)
        {
            if (!ReferenceEquals(LocalUser, user))
                LumoraLogger.Error($"SetLocalUser called again with a DIFFERENT user " +
                    $"(have '{LocalUser?.UserName.Value}' {LocalUser?.ReferenceID}, got '{user.UserName.Value}' {user.ReferenceID}). Ignoring.");
            return;
        }

        _localUserSet = true;
        LocalUser = user;

        if (user.UserPlatform.Value != Engine.CurrentPlatform)
            user.UserPlatform.Value = Engine.CurrentPlatform;


        // clients decode streams AFTER SetLocalUser during FullBatch, so StartRunning configures them
        if (_state == WorldState.Running)
            user.ConfigureLocalTrackingStreams();

        AddUser(user);
        LumoraLogger.Debug($"Local user set: {user.UserName.Value}");

        // no-op till the allocation byte resolves, the spawn driver retries if AllocationID hasnt synced -xlinka
        InitializeAllocationForLocalUser();

        // client only, the host fires joined for every user through AddUser so firing here too double-fires -xlinka
        if (!IsAuthority)
            TriggerUserJoinedEvent(user);
    }

    private byte ResolveOwnedAllocationByte()
    {
        var u = LocalUser;
        if (IsAuthority)
        {
            byte own = HostItemByte;
            return own != 0 ? own : RefIDConstants.AUTHORITY_BYTE;
        }
        if (u == null)
            return RefIDConstants.AUTHORITY_BYTE;

        var b = u.AllocationID.Value;
        if (RefIDConstants.IsValidUserByte(b))
            return b;

        b = u.ReferenceID.GetUserByte();
        return RefIDConstants.IsValidUserByte(b) ? b : RefIDConstants.AUTHORITY_BYTE;
    }

    // idempotent. must run AFTER LocalUser is set and its byte resolves, BEFORE any per-peer spawn builds the users
    // equipment, or the equipment misses the owned namespace, ffs
    // host returns true straight away, it authors in authority byte 0 -xlinka
    public bool InitializeAllocationForLocalUser()
    {
        if (IsAuthority)
        {
            _localAllocationReady = true;
            return true;
        }

        var u = LocalUser;
        if (u == null)
            return false;

        var b = ResolveOwnedAllocationByte();
        if (!RefIDConstants.IsValidUserByte(b))
        {
            LumoraLogger.Warn($"InitializeAllocationForLocalUser: local user '{u.UserName.Value}' has no valid allocation byte yet");
            return false;
        }

        _localAllocationReady = true;
        return true;
    }

    // true once owned-namespace building is armed, always true on the host -xlinka
    public bool IsLocalAllocationReady => _localAllocationReady || IsAuthority;

    public IDisposable EnterLocalUserAllocation() => new OwnedAllocationScope(this, ResolveOwnedAllocationByte());

    public Slot AddLocalUserSlot(Slot parent, string name = "Slot") => AddSlotIn(parent, name, ResolveOwnedAllocationByte());

    public IDisposable EnterSpawnAllocation() => new OwnedAllocationScope(this, ResolveSpawnAllocationByte());

    public Slot AddSpawnSlot(Slot parent, string name = "Slot") => AddSlotIn(parent, name, ResolveSpawnAllocationByte());

    private byte ResolveSpawnAllocationByte()
    {
        byte own = ResolveOwnedAllocationByte();
        if (IsAuthority && own != RefIDConstants.AUTHORITY_BYTE
            && !_dataModelPermissions.AllowsDomain(LocalUser, DataModelPermissionDomain.Spawn))
            return RefIDConstants.AUTHORITY_BYTE;
        return own;
    }

    private Slot AddSlotIn(Slot parent, string name, byte b)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        if (b == RefIDConstants.AUTHORITY_BYTE)
            return parent.AddSlot(name);

        ReferenceController.OwnedAllocationBlockBegin(b);
        try { return parent.AddSlot(name); }
        finally { ReferenceController.OwnedAllocationBlockEnd(b); }
    }

    // authority byte = no scope, the host owns everything already, so no begin/end and dispose does nothing -xlinka
    private sealed class OwnedAllocationScope : IDisposable
    {
        private readonly World _world;
        private readonly byte _byte;
        private bool _active;

        public OwnedAllocationScope(World world, byte userByte)
        {
            _world = world;
            _byte = userByte;
            if (RefIDConstants.IsValidUserByte(userByte))
            {
                _world.ReferenceController.OwnedAllocationBlockBegin(userByte);
                _active = true;
            }
        }

        public void Dispose()
        {
            if (_active)
            {
                _active = false;
                _world.ReferenceController.OwnedAllocationBlockEnd(_byte);
            }
        }
    }

    public List<User> GetAllUsers()
    {
        lock (_users)
        {
            return new List<User>(_users);
        }
    }

    // user holding this byte, as its join byte or its item byte
    internal User? UserHoldingByte(byte userByte)
    {
        if (!RefIDConstants.IsValidUserByte(userByte))
            return null;
        lock (_users)
        {
            for (int i = 0; i < _users.Count; i++)
            {
                if (_users[i].HoldsByte(userByte))
                    return _users[i];
            }
        }
        return null;
    }

    // same snapshot into the caller's list. the allocating overload is fine for one-off UI, per-frame callers use this -xlinka
    public void GetAllUsers(List<User> target)
    {
        if (target == null)
            return;
        target.Clear();
        lock (_users)
        {
            for (int i = 0; i < _users.Count; i++)
                target.Add(_users[i]);
        }
    }

    public void StartSession(ushort port = 7777, string hostUserName = null!)
    {
        StartSessionNetwork(port);
        CreateHostUser(hostUserName);
    }

    // split out so the init callback runs before user creation
    private void StartSessionNetwork(ushort port, SessionMetadata metadata = null!)
    {
        if (IsUserspace)
            throw new InvalidOperationException("Private userspace cannot be networked.");
        if (_session != null)
        {
            LumoraLogger.Warn("Session already started");
            return;
        }

        try
        {
            NetworkInitStart();

            if (metadata != null)
            {
                _session = Session.NewSession(this, port, metadata);
            }
            else
            {
                _session = Session.NewSession(this, port);
            }
            AuthorityID = -1; // this is the host

            _refIDAllocator.Reset();

            // state stays InitializingNetwork, the StartSession factory sets Running AFTER the init callback
            // so the callback can modify the world before the data model lock check kicks in

            LumoraLogger.Log($"Started session network on port {port}");
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Failed to start session network: {ex.Message}");
            InitializationFailed();
        }
    }

    public User CreateHostUser(string userName = null!)
    {
        var (rangeStart, rangeEnd) = _refIDAllocator.GetAuthorityIDRange();

        // peek the next RefID without advancing, User.InitializeWorker advances it for the user and its members
        var userRefId = ReferenceController.PeekID();
        var hostUser = new User();
        // host names itself the same way it names a joiner, the account its signed into or a guest name from its machine
        // key
        // only a world with no engine behind it keeps the label it was handed -xlinka
        var engine = Engine.Current;
        if (engine != null)
            hostUser.ApplyAccount(engine.LocalAccount, Lumora.Core.Security.MachineIdentity.Local.MachineId);
        else
            hostUser.UserName.Value = string.IsNullOrWhiteSpace(userName) ? System.Environment.MachineName : userName;
        hostUser.UserID.Value = userRefId.ToString();
        // same anonymous id a joiner sends, never the computer name, everyone in the session sees it -xlinka
        hostUser.MachineID.Value = engine != null ? Lumora.Core.Security.MachineIdentity.Local.MachineId : string.Empty;
        hostUser.UserPlatform.Value = Engine.CurrentPlatform;
        hostUser.AllocationIDStart.Value = rangeStart;
        hostUser.AllocationIDEnd.Value = rangeEnd;
        hostUser.AllocationID.Value = userRefId.GetUserByte();

        // same pool as joiners' bytes, so no joiner can ever be handed it. same start and script range -xlinka
        var items = _refIDAllocator.AllocateUserIDRange(hostUser);
        _hostItemByte = items.UserByte;
        ReferenceController.SetOwnedStartPosition(items.UserByte, items.Start.GetPosition());
        ReferenceController.SetScriptFence(items.UserByte, RefIDConstants.ScriptRangeStart(items.Start.GetPosition()));
        hostUser.ItemAllocationID.Value = items.UserByte;
        hostUser.IsPresent.Value = true;
        hostUser.PresentInWorld.Value = true;
        hostUser.IsSilenced.Value = false;

        var inputInterface = Engine.Current?.InputInterface;
        hostUser.HeadDevice.Value = Engine.IsDedicatedServer ? HeadOutputDevice.Server
            : inputInterface?.CurrentHeadOutputDevice ?? HeadOutputDevice.Screen;
        hostUser.VRActive.Value = inputInterface?.IsVRActive ?? false;

        hostUser.UserPlatform.Value = GetCurrentPlatform();

        LocalUser = hostUser;
        _localUserSet = true; // host's local user is final, keep SetLocalUser's one-shot guard consistent -xlinka
        AddUserToCollection(hostUser, userRefId, isNewlyCreated: true);
        hostUser.ConfigureLocalTrackingStreams();
        LumoraLogger.Debug($"Created host user '{hostUser.UserName.Value}' with RefID {userRefId}");
        return hostUser;
    }

    private static Platform GetCurrentPlatform()
    {
        if (OperatingSystem.IsWindows())
            return Platform.Windows;
        if (OperatingSystem.IsLinux())
            return Platform.Linux;
        if (OperatingSystem.IsAndroid())
            return Platform.Android;
        return Platform.Other;
    }

    public void JoinSession(Uri address)
    {
        if (IsUserspace)
            throw new InvalidOperationException("Private userspace cannot join a network session.");
        if (_session != null)
        {
            LumoraLogger.Warn("Session already active");
            return;
        }

        try
        {
            NetworkInitStart();

            _session = Session.JoinSession(this, new[] { address });

            WaitForJoinGrant();

            CreateSessionJoinIndicator();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Failed to join session: {ex.Message}");
            InitializationFailed();
        }
    }

    public Task<bool> JoinSessionAsync(Uri address) => JoinSessionAsync(new[] { address });

    public async Task<bool> JoinSessionAsync(IReadOnlyList<Uri> addresses)
    {
        if (IsUserspace)
            throw new InvalidOperationException("Private userspace cannot join a network session.");
        if (_session != null)
        {
            LumoraLogger.Warn("Session already active");
            return false;
        }

        try
        {
            NetworkInitStart();

            _session = (await Session.JoinSessionAsync(this, addresses))!;
            if (_session == null)
            {
                InitializationFailed();
                return false;
            }

            WaitForJoinGrant();
            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Failed to join session: {ex.Message}");
            InitializationFailed();
            return false;
        }
    }

    // WaitingForJoinGrant to InitializingDataModel. the allocation context switch happens in SessionSyncManager before SetLocalUser
    public void OnJoinGrantReceived()
    {
        lock (_joinGrantGate)
        {
            _joinGrantSeen = true;
            if (_state == WorldState.WaitingForJoinGrant)
                StartDataModelInit();
        }

        // full-state batch can land before this JoinGrant, User.Initialize skipped the match and nothing retries it,
        // leaving no LocalUser. not synced yet, no-op here, User.Initialize catches it on add -xlinka
        TryClaimPendingLocalUser();
    }

    // order-independent twin of the per-user check in User.Initialize()
    private void TryClaimPendingLocalUser()
    {
        if (LocalUser != null)
            return;

        var target = _session?.Sync?.LocalUserRefIDToInit ?? RefID.Null;
        if (target.IsNull)
            return;

        foreach (var user in GetAllUsers())
        {
            if (user != null && user.ReferenceID == target)
            {
                SetLocalUser(user);
                LumoraLogger.Debug($"OnJoinGrantReceived: claimed already-synced local user '{user.UserName.Value}' (RefID: {target})");
                return;
            }
        }
    }

    // InitializingDataModel to Running
    public void OnFullStateReceived()
    {
        if (_state != WorldState.InitializingDataModel)
            return;

        // a client needs an actor before Running. no LocalUser -> no permission actor -> avatar/equipment denied
        // unclaimed user, defer Running a bounded number of pumps and retry. the host never gets here -xlinka
        if (IsAuthority || TryReadyLocalUserForRunning())
        {
            StartRunning();
            return;
        }

        _awaitingLocalUserFrames = 0;
        _awaitingLocalUser = true;
        LumoraLogger.Warn($"OnFullStateReceived: full state in but LocalUser not resolved yet " +
            $"(target {_session?.Sync?.LocalUserRefIDToInit}). Deferring Running, retrying up to {MaxAwaitLocalUserFrames} pumps " +
            $"(t+{TimeSinceDataModelInit:F1}s).");
    }

    private bool TryReadyLocalUserForRunning()
    {
        if (LocalUser != null)
            return true;
        TryClaimPendingLocalUser();
        return LocalUser != null;
    }

    // pumped from the session control drain while Running waits on the local user, goes Running the moment the user
    // lands
    // past the bound it goes Running anyway and logs LOUD, a missing local user must never be silent -xlinka
    private void TickAwaitingLocalUser()
    {
        if (_state != WorldState.InitializingDataModel || IsAuthority)
            return;

        if (TryReadyLocalUserForRunning())
        {
            LumoraLogger.Debug($"Local user resolved after {_awaitingLocalUserFrames} deferred pump(s), going Running.");
            StartRunning();
            return;
        }

        if (++_awaitingLocalUserFrames >= MaxAwaitLocalUserFrames)
        {
            LumoraLogger.Error($"JOIN: LocalUser never resolved after {_awaitingLocalUserFrames} pumps " +
                $"(target {_session?.Sync?.LocalUserRefIDToInit}, t+{TimeSinceDataModelInit:F1}s). Entering world WITHOUT a local " +
                $"actor - avatar/equipment will be permission-denied until it heals. This is a join ordering/decode failure.");
            StartRunning();
        }
    }

    // pumped every session control drain so the join moves while the world is pre-Running -xlinka
    public void PumpJoinProgress()
    {
        if (_state == WorldState.InitializingDataModel && _awaitingLocalUser)
            TickAwaitingLocalUser();
    }

    // a grace window for one frame spawn races, then it keeps retrying a missing or broken user root with a capped
    // backoff and few logs. a bodyless user cant save, leave or respawn from the dash - xlinka
    private void TickMissingRootWatchdog()
    {
        var lu = LocalUser;
        if (lu == null || LocalBodyWatch.IsWhole(lu, lu.Root))
        {
            if (lu != null && _respawnAttempts > 0)
                LumoraLogger.Log($"Missing-root watchdog: local user '{lu.UserName.Value}' has a body in '{Name}' again after {_respawnAttempts} attempt(s)");
            _rootMissing = false;
            _respawnAttempts = 0;
            return;
        }

        double now = TotalTime;
        if (!_rootMissing)
        {
            _rootMissing = true;
            _nextRootTryAt = now + (IsUserspace ? UserspaceRigGraceSeconds : MissingRootGraceSeconds);
            return;
        }
        if (now < _nextRootTryAt)
            return;

        _respawnAttempts++;
        _nextRootTryAt = now + MissingRootGraceSeconds * (1 << global::System.Math.Min(_respawnAttempts, RespawnBackoffSteps));
        if (_respawnAttempts == 1)
            LumoraLogger.Warn($"Missing-root watchdog: local user '{lu.UserName.Value}' ({lu.ReferenceID}) has no body in '{Name}', getting one");
        else if (_respawnAttempts == RespawnLoudAfter)
            LumoraLogger.Error($"Missing-root watchdog: local user '{lu.UserName.Value}' ({lu.ReferenceID}) still has no body in '{Name}' after " +
                $"{_respawnAttempts} attempts, still trying every {MissingRootGraceSeconds * (1 << RespawnBackoffSteps):0}s");
        GetLocalUserABody(lu);
    }

    // straight to a fresh body, never a replayed join. the spawner skips a join for a user it still holds a slot for,
    // and every join handler would fire again for a user already in the world -xlinka
    private void GetLocalUserABody(User user)
    {
        if (IsUserspace)
            Templates.Userspace.RebuildPointerRig(this);
        else if (IsAuthority)
            RespawnUser(user);
        else
            _bodyWatch.AskNow(this, user);
    }

    public void NetworkInitStart()
    {
        var oldState = _state;
        _initState = InitializationState.InitializingNetwork;
        _state = WorldState.InitializingNetwork;
        LumoraLogger.Debug("World entering network initialization");
        OnStateChanged?.Invoke(oldState, _state);
    }

    // grant on sync thread, wait on the join thread, main end of frame, a fast host grants before the wait
    // whichever comes second moves the join on or the wait never fucking ends -xlinka
    private readonly object _joinGrantGate = new();
    private bool _joinGrantSeen;

    public void WaitForJoinGrant()
    {
        if (IsAuthority)
        {
            LumoraLogger.Warn("The authority has nobody to wait on for a join");
            return;
        }

        lock (_joinGrantGate)
        {
            // sync can fail the join before this wait starts so exit immediately instead of waiting for timeout - xlinka
            if (_initState == InitializationState.Failed)
                return;
            if (_joinGrantSeen)
            {
                LumoraLogger.Debug("Join grant already in - straight to data model init");
                StartDataModelInit();
                return;
            }
            var oldState = _state;
            _initState = InitializationState.WaitingForJoinGrant;
            _state = WorldState.WaitingForJoinGrant;
            LumoraLogger.Debug("Join sent, waiting for the host to let us in");
            OnStateChanged?.Invoke(oldState, _state);
        }
    }

    public void StartDataModelInit()
    {
        if (IsAuthority)
        {
            LumoraLogger.Warn("Authority cannot enter data model init");
            return;
        }

        var oldState = _state;
        _initState = InitializationState.InitializingDataModel;
        _state = WorldState.InitializingDataModel;
        _dataModelInitStartTime = TotalTime; // join window opened, clock for bounded local-user wait. -xlinka
        LumoraLogger.Debug("Starting data model initialization");
        OnStateChanged?.Invoke(oldState, _state);
    }

    public void StartRunning()
    {
        if (_state == WorldState.Destroyed)
            return;

        if (!IsAuthority && LocalUser == null)
            LumoraLogger.Error("StartRunning: client going Running with no LocalUser - see prior JOIN error.");

        // once state reads Running a write landing inside a sync cycle gets refused, hold the world from the flip on
        // unless this thread already holds it, client goes Running from its sync cycle, start pumped from an update -xlinka
        var hooks = _hookManager;
        bool hold = hooks != null && !hooks.HeldByCurrentThread;
        if (hold)
            hooks!.ImplementerLock(System.Threading.Thread.CurrentThread);
        try
        {
            StartRunningHeld();
        }
        finally
        {
            if (hold)
                hooks!.ImplementerUnlock();
        }
    }

    private void StartRunningHeld()
    {
        var oldState = _state;
        _initState = InitializationState.Finished;
        using var hold = WorldStepper.HoldPark();
        lock (_stateLock)
        {
            _state = WorldState.Running;
            var running = _whenRunning;
            _whenRunning = null;
            running?.Invoke(this);
        }
        LumoraLogger.Log("World is now running");

        // permission gate for the world mode, authority only. the authority rejects unauthorized client deltas and does the
        // rebroadcast so a client cant dodge it
        if (IsAuthority)
        {
            WorldModePermissions.Apply(this, Mode);

            // mode preset above runs FIRST, config toggles resolve on top of the modes caps -xlinka
            PermissionConfig?.Republish();
        }

        if (!IsAuthority && LocalUser != null)
        {
            LocalUser.ConfigureLocalTrackingStreams();
            LumoraLogger.Debug($"Configured tracking streams for local user '{LocalUser.UserName.Value}' on world Running");
        }

        OnStateChanged?.Invoke(oldState, _state);
    }

    public void InitializationFailed(string? reason = null)
    {
        var oldState = _state;
        _initState = InitializationState.Failed;
        _state = WorldState.Failed;
        InitializationFailureReason = string.IsNullOrWhiteSpace(reason) ? "World initialization failed" : reason;
        LumoraLogger.Log($"World initialization failed: {InitializationFailureReason}");
        OnStateChanged?.Invoke(oldState, _state);
    }

    // thread-safe
    public void RunSynchronously(Action action)
    {
        if (IsDisposed) return;

        var held = _heldReactions;
        if (held != null && _heldReactionsThread == Environment.CurrentManagedThreadId)
        {
            held.Actions.Add(action);
            return;
        }

        lock (_syncLock)
        {
            _synchronousActions.Enqueue(action);
        }
    }

    private volatile HeldReactions? _heldReactions;
    private int _heldReactionsThread;

    // while the sync thread applies part of a delta batch whatever it sets off for the world thread waits in held
    // startups, change passes, world actions. this thread only, until EndReactionHold
    internal void HoldReactions(HeldReactions held)
    {
        _heldReactionsThread = Environment.CurrentManagedThreadId;
        _heldReactions = held;
        _updateManager?.HoldStartups(held.Startups);
        _updateManager?.HoldChanges(held.Changes);
    }

    internal void EndReactionHold()
    {
        _heldReactions = null;
        _updateManager?.EndStartupHold();
        _updateManager?.EndChangeHold();
    }

    // batch is whole so everything it held goes to the world thread in the order it was set off
    internal void ReleaseReactions(HeldReactions held)
    {
        _updateManager?.ReleaseStartups(held.Startups);
        _updateManager?.ReleaseChanges(held.Changes);
        held.Startups.Clear();
        held.Changes.Clear();
        held.Slots.Clear();
        if (held.Actions.Count > 0)
        {
            lock (_syncLock)
            {
                for (int i = 0; i < held.Actions.Count; i++)
                    _synchronousActions.Enqueue(held.Actions[i]);
            }
            held.Actions.Clear();
        }
    }

    // counts real updates, chained RunSynchronously drains its own requeues in the same update, burning the count
    // ticked once per update like the seconds timer
    // per-update work after components, before moved-slot events and hooks, on the world thread
    // for passes over many things at once, AvatarColliderPass -xlinka
    private readonly List<Action> _framePasses = new();

    internal void AddFramePass(Action pass)
    {
        if (pass != null)
            _framePasses.Add(pass);
    }

    // a handful of passes, a clock read each names the slow one next to the frame passes in the slow frame line - xlinka
    private Action? _worstPass;
    private long _worstPassTicks;

    private void RunFramePasses()
    {
        _worstPass = null;
        _worstPassTicks = 0;
        for (int i = 0; i < _framePasses.Count; i++)
        {
            long pauseAt = GC.GetTotalPauseDuration().Ticks;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                _framePasses[i]();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"World: frame pass failed: {ex.Message}");
            }
            long ticks = UpdateManager.OwnTicks(System.Diagnostics.Stopwatch.GetTimestamp() - start, pauseAt);
            if (ticks > _worstPassTicks)
            {
                _worstPassTicks = ticks;
                _worstPass = _framePasses[i];
            }
        }
    }

    private string DescribeWorstPass()
    {
        if (_worstPass is not { } pass)
            return "";
        double ms = _worstPassTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return ms < 0.5 ? "" : $", {pass.Method.DeclaringType?.Name}.{pass.Method.Name} {ms:F0}ms";
    }

    public void RunInUpdates(int updateCount, Action action)
    {
        if (IsDisposed || action == null) return;

        if (updateCount <= 0)
        {
            RunSynchronously(action);
            return;
        }

        lock (_syncLock)
        {
            _updateActions.Add(new UpdateAction { Remaining = updateCount, Action = action });
        }
    }

    // a one-update RunInUpdates armed before UpdateCoroutines burns off same frame, ffs
    // this keys off the clocks update index instead. thread-safe -xlinka
    internal void RunOnNextUpdate(Action action)
    {
        if (IsDisposed || action == null) return;

        lock (_syncLock)
        {
            _nextUpdateActions.Add(new NextUpdateAction { TargetIndex = Time.UpdateIndex + 1, Action = action });
        }
    }

    // scaled world time, thread-safe
    public void RunInSeconds(float seconds, Action action)
    {
        if (IsDisposed || action == null) return;
        if (seconds <= 0f) { RunSynchronously(action); return; }
        lock (_syncLock)
        {
            _delayedActions.Add(new DelayedAction { Remaining = seconds, Action = action });
        }
    }

    // scaled world time, awaitable from a worker task
    public Task DelaySeconds(float seconds)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        RunInSeconds(seconds, () => tcs.TrySetResult(true));
        return tcs.Task;
    }

    public void StartTask(Func<Task> task) => WorldContext.Start(this, null, task);

    // yield null = one update, a number = that many scaled seconds, a Task = until it completes. thread-safe
    public void StartCoroutine(IEnumerator routine)
    {
        if (IsDisposed || routine == null) return;
        lock (_syncLock)
        {
            _coroutinesToAdd.Add(new CoroutineRunner { Routine = routine });
        }
    }

    private sealed class CoroutineRunner
    {
        public IEnumerator Routine = null!;
        public float Wait;
        public Task? WaitTask;
    }

    private sealed class DelayedAction
    {
        public float Remaining;
        public Action Action = null!;
    }

    private sealed class UpdateAction
    {
        public int Remaining;
        public Action Action = null!;
    }

    private sealed class NextUpdateAction
    {
        public ulong TargetIndex;
        public Action Action = null!;
    }

    // drained ahead of the action queue, so anything posted from one lands in the same frame
    private void ProcessNextUpdateActions()
    {
        List<Action>? ready = null;
        lock (_syncLock)
        {
            if (_nextUpdateActions.Count == 0)
                return;

            for (int i = 0; i < _nextUpdateActions.Count; i++)
            {
                var parked = _nextUpdateActions[i];
                if (parked.TargetIndex > Time.UpdateIndex)
                    continue;

                (ready ??= new List<Action>()).Add(parked.Action);
                _nextUpdateActions.RemoveAt(i);
                i--;
            }
        }

        if (ready == null)
            return;

        foreach (var action in ready)
        {
            try { RunTimed(action); }
            catch (Exception ex) { LumoraLogger.Error($"World: next-update action error: {ex}"); }
        }
    }

    // sync phase attribution, few actions per frame so timing each is free, the slowest ones method goes next to the
    // "sync=45" line -xlinka
    private Action? _worstAction;
    private long _worstActionTicks;
    private void RunTimed(Action? action)
    {
        if (action == null)
            return;
        long pauseAt = GC.GetTotalPauseDuration().Ticks;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        action();
        long ticks = UpdateManager.OwnTicks(System.Diagnostics.Stopwatch.GetTimestamp() - start, pauseAt);
        if (ticks > _worstActionTicks)
        {
            _worstActionTicks = ticks;
            _worstAction = action;
        }
    }
    private string DescribeActionCost()
    {
        var action = _worstAction;
        if (action == null)
            return "";
        double ms = _worstActionTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms < 0.5)
            return "";
        var method = action.Method;
        // a canvas finishing its rebuild is one action per canvas, the slot says which one - xlinka
        var at = (action.Target as Component)?.Slot;
        string slot = at?.SlotName?.Value ?? "";
        string parent = at?.Parent?.SlotName?.Value ?? "";
        string where = slot.Length > 0 ? $" on '{slot}'{(parent.Length > 0 ? $" under '{parent}'" : "")}" : "";
        return $"action {method.DeclaringType?.Name}.{method.Name} {ms:F0}ms{where}";
    }
    private void ProcessSynchronousActions()
    {
        // actions run under _syncLock and main takes it to queue more, so nothing in here parks
        using var hold = WorldStepper.HoldPark();
        bool budgeted;
        lock (_syncLock)
        {
            if (_synchronousActions.Count >= BurstDrainThreshold)
                _burstDraining = true;
            else if (_synchronousActions.Count == 0)
                _burstDraining = false;
            budgeted = _startupActionBacklog || _burstDraining;
        }

        long started = budgeted ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        int ran = 0;

        lock (_syncLock)
        {
            while (_synchronousActions.Count > 0)
            {
                try
                {
                    RunTimed(_synchronousActions.Dequeue());
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"World: Error in synchronous action: {ex}");
                }

                if (!budgeted)
                    continue;

                ran++;
                if (ran < StartupDrainMinActions)
                    continue;

                double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (elapsedMs >= StartupDrainBudgetMs || Engine.LoadAllowanceSpent(started, Engine.LoadShareActions))
                {
                    Engine.ChargeLoad(started);
                    return; // rest of the backlog next update
                }
            }

            if (budgeted)
                Engine.ChargeLoad(started);
            _startupActionBacklog = false;
            _burstDraining = false;
        }
    }

    public bool DeferHookCreation => _deferHookDepth > 0;

    // slots still queued, only meaningful while a deferred load is in flight
    public int PendingHookCreations
    {
        get { lock (_syncLock) { return _deferredHookCreations.Count; } }
    }

    private void DrainLoadBacklog()
    {
        if (_deferHookDepth > 0)
            return;
        lock (_syncLock)
        {
            if (_deferredHookCreations.Count == 0)
                return;
        }
        DrainDeferredHookCreations();
    }

    public LocaleText LoadStateDescription
    {
        get
        {
            // order matters, a world can be Running and STILL have platform nodes queued behind a big spawn so never show
            // Ready over a backlog -xlinka
            int pending = PendingHookCreations;
            if (pending > 0)
                return "WorldLoad.Building".AsLocale("Building {0} remaining", pending);

            if (_stagedLoad != null)
                return "WorldLoad.Loading".AsLocale("Loading ({0} so far)", _stagedLoadCount);

            if (IsSessionStartPending)
                return "WorldLoad.Integrating".AsLocale("Integrating");

            if (IsSettling)
                return "WorldLoad.Settling".AsLocale("Finishing up");

            if (_state == WorldState.Running)
                return "WorldLoad.Ready".AsLocale("Ready");

            return _state switch
            {
                WorldState.InitializingNetwork => "WorldLoad.Connecting".AsLocale("Connecting"),
                WorldState.WaitingForJoinGrant => "WorldLoad.Connecting".AsLocale("Connecting"),
                WorldState.InitializingDataModel => "WorldLoad.Integrating".AsLocale("Integrating"),
                WorldState.Created => "WorldLoad.Preparing".AsLocale("Preparing"),
                _ => "WorldLoad.Starting".AsLocale("Starting up")
            };
        }
    }

    // pre-Running, mid-integrate, or platform nodes still queued behind a load scope
    public bool IsLoading => IsSessionStartPending || _state != WorldState.Running || PendingHookCreations > 0;

    public bool IsDrainingArrival
    {
        get
        {
            lock (_syncLock)
            {
                if (_startupActionBacklog || _burstDraining || _synchronousActions.Count >= BurstDrainThreshold
                    || _deferredHookCreations.Count > 0)
                    return true;
            }
            return _updateManager?.IsDrainingBacklog ?? false;
        }
    }

    public bool IsSettling
    {
        get
        {
            if (_state != WorldState.Running || IsDestroyed)
                return false;
            // a change burst ends once a pass drains it, so a join still landing hundreds of objects a frame wont read busy
            // through the burst flag, count them instead. a few a frame from something animating isnt a load -xlinka
            return IsDrainingArrival
                || Assets.AssetRefreshQueue.PendingFor(this) > 0
                || Engine.PlatformWorkPending > 0
                || Assets.ShaderBuildStatus.Pending > 0
                || CountSettle().Objects >= BurstDrainThreshold;
        }
    }

    // queued actions, component startups and changes, hook updates, asset refreshes, platform uploads, shader compiles
    // uploads and shaders count platform-wide, so another world's work shows here too
    public WorldSettleCounts CountSettle()
    {
        int actions;
        lock (_syncLock)
        {
            actions = _synchronousActions.Count + _deferredHookCreations.Count;
        }
        int startups = _updateManager?.StartupQueueCount ?? 0;
        int changes = _updateManager?.QueuedChangeCount ?? 0;
        int hooks = _updateManager?.PendingHookUpdateCount ?? 0;
        int objects = actions + startups + changes + hooks + Assets.AssetRefreshQueue.PendingFor(this);
        return new WorldSettleCounts(objects, Engine.PlatformWorkPending, Assets.ShaderBuildStatus.Pending);
    }

    // one line for the join indicator and load readouts, empty when nothing is left
    public string DescribeSettle()
    {
        var counts = CountSettle();
        var parts = new List<string>(3);
        if (counts.Objects > 0)
            parts.Add("WorldLoad.SettleObjects".AsLocale("{0} objects to set up", counts.Objects.ToString("N0")).Resolve());
        if (counts.Uploads > 0)
            parts.Add("WorldLoad.SettleUploads".AsLocale("{0} uploads", counts.Uploads.ToString("N0")).Resolve());
        if (counts.Shaders > 0)
            parts.Add("WorldLoad.SettleShaders".AsLocale("{0} shaders compiling", counts.Shaders.ToString("N0")).Resolve());
        return string.Join(" · ", parts);
    }

    internal void QueueHookCreation(Action create)
    {
        if (create == null)
            return;
        lock (_syncLock)
        {
            _deferredHookCreations.Enqueue(create);
        }
    }

    // nestable, a nested load keeps the outer scope. scope only picks WHERE creations go. opener owns draining, world
    // must not run until DrainDeferredHookCreations comes up empty
    public void BeginDeferredHookCreation() => _deferHookDepth++;

    public void EndDeferredHookCreation()
    {
        if (_deferHookDepth > 0)
            _deferHookDepth--;
    }

    // one time-boxed bite, true when the backlog is empty
    // creation order is kept, a parent slot initializes and queues before its children so a childs node never looks for
    // an unbuilt parent node -xlinka
    public bool DrainDeferredHookCreations()
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        double ticksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        int ran = 0;

        while (true)
        {
            Action? create;
            lock (_syncLock)
            {
                if (_deferredHookCreations.Count == 0)
                {
                    if (ran > 0)
                        Engine.ChargeLoad(started);
                    return true;
                }
                create = _deferredHookCreations.Dequeue();
            }

            try
            {
                create?.Invoke();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"World: deferred hook creation failed: {ex}");
            }

            ran++;
            if (ran < StartupDrainMinActions)
                continue;
            if ((System.Diagnostics.Stopwatch.GetTimestamp() - started) * ticksToMs >= StartupDrainBudgetMs
                || Engine.LoadAllowanceSpent(started, Engine.LoadShareHookCreations))
                break;
        }

        Engine.ChargeLoad(started);
        lock (_syncLock)
        {
            return _deferredHookCreations.Count == 0;
        }
    }

    public void LeaveSession()
    {
        if (_session != null)
        {
            _session.Dispose();
            _session = null!;
            LumoraLogger.Log("Left session");
        }
    }

    public void IncrementSyncTick()
    {
        SyncTick++;
    }

    // authority only, a non-authority call is a bug
    public void IncrementStateVersion()
    {
        if (!IsAuthority)
        {
            throw new InvalidOperationException("State version moves on the host only");
        }
        StateVersion++;
    }

    public void SetStateVersion(ulong version)
    {
        if (IsAuthority)
        {
            LumoraLogger.Warn("SetStateVersion called on the host - the host increments its own version, it does not adopt one. Ignoring.");
            return;
        }
        if (version < StateVersion)
        {
            LumoraLogger.Debug($"Rejecting a backward state version: have {StateVersion}, asked to set {version}. Ignoring (anti-rewind).");
            return;
        }
        StateVersion = version;
    }

    private const double SlowFrameMs = 25.0;
    private const double StallFrameMs = 250.0;
    private const double SlowReportWindowSeconds = 30.0;
    private const double SlowStartupGraceSeconds = 8.0;
    private int _slowFrameCount;
    private double _slowWindowStart;
    private double _slowWorstMs;
    private string _slowWorstDetail = "";

    private void NoteSlowFrame(double total, double sync, double pre, double scripts, double comp, double change, double hooks, double end)
    {
        if (Time.TotalTime < SlowStartupGraceSeconds)
            return;
        if (_slowFrameCount == 0)
        {
            _slowWindowStart = Time.TotalTime;
            _slowWorstMs = 0;
        }
        _slowFrameCount++;
        string gc = DescribeGcThisFrame();
        if (total > _slowWorstMs)
        {
            _slowWorstMs = total;
            string who = LeadWithCollector(DescribeWorstPhase(sync, comp, change, hooks, pre, scripts),
                System.Math.Max(System.Math.Max(System.Math.Max(sync, pre), System.Math.Max(scripts, comp)), System.Math.Max(change, hooks)));
            _slowWorstDetail = $"sync={sync:F0} pre={pre:F0} scripts={scripts:F0} comp={comp:F0} change={change:F0} hooks={hooks:F0} end={end:F0}"
                + (who.Length > 0 ? $" [{who}]" : "") + gc;
        }
        // never fold a stall away, its only line would wait on a second slow frame that may never come -xlinka
        if (total >= StallFrameMs)
        {
            string lap = scripts >= total * 0.5 && _scripts != null ? $" [{_scripts.DescribeLastFrame()}]" : "";
            LumoraLogger.Log($"World.Update '{Name}' ({Focus}) stalled {total:F0}ms: sync={sync:F0} pre={pre:F0} scripts={scripts:F0} comp={comp:F0} change={change:F0} hooks={hooks:F0} end={end:F0}{lap}{gc}");
        }
        if (Time.TotalTime - _slowWindowStart >= SlowReportWindowSeconds)
            FlushSlowFrameReport();
    }

    // A STOP THAT ISNT OURS. -xlinka
    // a collection stops every thread so whatever was running gets the blame, a capsule collider taking 120 ms is
    // rarely the collider. pause time and counts are process wide and cheap to read, so every frame
    private long _gcPauseTicksAtStart;
    private int _gen0AtStart, _gen1AtStart, _gen2AtStart;

    private void MarkGcAtFrameStart()
    {
        _gcPauseTicksAtStart = GC.GetTotalPauseDuration().Ticks;
        _gen0AtStart = GC.CollectionCount(0);
        _gen1AtStart = GC.CollectionCount(1);
        _gen2AtStart = GC.CollectionCount(2);
    }

    // a stop that took most of the worst phase is named first, the name after it is only what ran when it hit. the
    // 17-12 log blamed a pool table menu, a user list, the avatar collider pass and a mug script for young collections
    // -xlinka
    private string LeadWithCollector(string who, double worstPhaseMs)
    {
        double paused = (GC.GetTotalPauseDuration().Ticks - _gcPauseTicksAtStart) / (double)TimeSpan.TicksPerMillisecond;
        if (paused < 1.0 || paused < worstPhaseMs * 0.5 || who.StartsWith("GC pause", StringComparison.Ordinal))
            return who;
        return who.Length > 0 ? $"GC pause {paused:F0}ms; {who}" : $"GC pause {paused:F0}ms";
    }

    private string DescribeGcThisFrame()
    {
        double pausedMs = (GC.GetTotalPauseDuration().Ticks - _gcPauseTicksAtStart) / (double)TimeSpan.TicksPerMillisecond;
        int gen2 = GC.CollectionCount(2) - _gen2AtStart;
        int gen1 = GC.CollectionCount(1) - _gen1AtStart - gen2;
        int gen0 = GC.CollectionCount(0) - _gen0AtStart - gen1 - gen2;
        if (pausedMs < 1.0 && gen0 + gen1 + gen2 == 0)
            return "";
        string kind = "";
        if (gen2 > 0 && GcCollectionHistory.IsAvailable)
        {
            var last = GC.GetGCMemoryInfo(GCKind.Any);
            if (last.Generation == 2)
                kind = last.Concurrent ? " background" : last.Compacted ? " blocking compacting" : " blocking";
        }
        return $" gc paused {pausedMs:F0}ms ({gen0} young, {gen1} gen1, {gen2}{kind} gen2)";
    }

    private double _compStartupsMs, _compUpdatesMs, _compAudioMs;
    private double _hookPassesMs, _hookMovedMs, _hookQueueMs;

    private string DescribeCompParts()
    {
        if (_compAudioMs >= _compUpdatesMs && _compAudioMs >= _compStartupsMs)
            return $"world audio {_compAudioMs:F0}ms";
        if (_compStartupsMs >= _compUpdatesMs)
            return $"startups {_compStartupsMs:F0}ms";
        return $"component updates {_compUpdatesMs:F0}ms, none timed";
    }

    private string DescribeHookParts(double hooks)
    {
        string named = _updateManager?.DescribeHookCost() ?? "";
        double inHooks = _updateManager?.HookMsThisFrame ?? 0.0;
        double outside = hooks - inHooks - _hookPassesMs - _hookMovedMs - _hookQueueMs;
        double most = System.Math.Max(System.Math.Max(_hookPassesMs, _hookMovedMs), System.Math.Max(_hookQueueMs, outside));
        string rest = most == _hookQueueMs ? $"renderer queue from other threads {_hookQueueMs:F0}ms"
            : most == _hookPassesMs ? $"frame passes {_hookPassesMs:F0}ms{DescribeWorstPass()}"
            : most == _hookMovedMs ? $"moved slots {_hookMovedMs:F0}ms"
            : $"{outside:F0}ms in the flush outside any hook";
        if (inHooks >= hooks * 0.5)
            return named;
        return named.Length > 0 ? $"{named}; {rest}" : rest;
    }

    private const int SlowAttributionFrames = 600;

    private static readonly string[] PrePartNames = { "fetch queue and world events", "streams", "type registration", "input", "coroutines", "physics", "link grants" };
    private readonly double[] _preParts = new double[7];

    private void PrePart(int part, ref long since)
    {
        long now = WorldStepper.Clock();
        _preParts[part] = (now - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        since = now;
    }

    private string DescribePreCost()
    {
        int worst = 0;
        for (int i = 1; i < _preParts.Length; i++)
        {
            if (_preParts[i] > _preParts[worst])
                worst = i;
        }
        return _preParts[worst] < 0.5 ? "" : $"{PrePartNames[worst]} {_preParts[worst]:F0}ms";
    }

    private string DescribeWorstPhase(double sync, double comp, double change, double hooks, double pre = 0, double scripts = 0)
    {
        double top = System.Math.Max(System.Math.Max(System.Math.Max(sync, comp), System.Math.Max(change, hooks)), pre);
        // left out before so a 250 ms scripts lap got named after whatever component happened to be next biggest -xlinka
        if (scripts > top)
            return _scripts?.DescribeLastFrame() ?? "";
        if (top <= 0)
            return "";
        // only the update and change passes are timed per component, a stall anywhere else arming it just put a clock
        // read on every component for 600 frames for nothing -xlinka
        if (top == comp || top == change)
            _updateManager?.ArmAttribution(SlowAttributionFrames);
        if (top == pre)
            return DescribePreCost();
        if (top == hooks)
            return DescribeHookParts(hooks);
        if (top == comp)
        {
            string who = _updateManager?.DescribeUpdateCost() ?? "";
            return who.Length > 0 ? who : DescribeCompParts();
        }
        if (top == change)
            return _updateManager?.DescribeChangeCost() ?? "";
        return DescribeActionCost();
    }
    private void FlushSlowFrameReport()
    {
        if (_slowFrameCount > 0)
            LumoraLogger.Log($"World.Update '{Name}' ({Focus}): {_slowFrameCount} slow frame{(_slowFrameCount == 1 ? "" : "s")} in {Time.TotalTime - _slowWindowStart:F1}s, worst {_slowWorstMs:F0}ms ({_slowWorstDetail})");
        _slowFrameCount = 0;
        _slowWorstMs = 0;
        _slowWorstDetail = "";
    }

    private long _userStateAt;
    private long _userFpsAt;
    private readonly LocalBodyWatch _bodyWatch = new();
    private ulong _trafficReceived, _trafficSent, _downloaded, _uploaded;

    public void RequestLocalRespawn()
    {
        var user = LocalUser;
        if (user != null && !IsUserspace)
            _bodyWatch.AskNow(this, user);
    }

    public void RespawnUser(User user)
    {
        if (!IsAuthority || user == null || user.IsDestroyed || IsUserspace)
            return;
        var spawner = RootSlot?.GetComponentInChildren<Components.UserSpawnPoint>();
        if (spawner == null)
        {
            using (DataModelPermissions?.EnterSystemBypass())
            {
                var slot = RootSlot!.AddSlot("User Spawn");
                spawner = slot.AttachComponent<Components.UserSpawnPoint>();
            }
        }
        spawner.Respawn(user);
    }

    private void UpdateLocalUserState(User user)
    {
        var input = Engine.Current?.InputInterface;
        LocalUserReport.WriteDashState(user, input);
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        bool first = _userStateAt == 0;
        double elapsed = (now - _userStateAt) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (!first && elapsed < 1.0)
            return;
        _userStateAt = now;

        bool vr = input?.IsVRActive ?? false;
        if (user.VRActive.Value != vr)
            user.VRActive.Value = vr;
        bool wearing = vr && (input?.IsHeadsetFocused ?? false);
        if (user.PresentInHeadset.Value != wearing)
            user.PresentInHeadset.Value = wearing;
        var device = Engine.IsDedicatedServer ? HeadOutputDevice.Server : input?.CurrentHeadOutputDevice ?? HeadOutputDevice.Screen;
        if (user.HeadDevice.Value != device)
            user.HeadDevice.Value = device;
        // a focus move sets this as it happens. a world joined or opened behind another never had one and kept the
        // hosts present from the join, so it comes back in line here. no input = nobody in front of anything -xlinka
        bool present = _focus != WorldFocus.Background;
        if (input != null && user.IsPresent.Value != present)
            user.IsPresent.Value = present;
        LocalUserReport.Write(user, input);

        var connections = _session?.Connections;
        if (connections == null)
            return;
        int ping = connections.PingToHost;
        if (user.Ping.Value != ping)
            user.Ping.Value = ping;

        // a guest leaving takes its connection's bytes out of the sum, so count only growth since the last read
        var (received, sent) = connections.TrafficTotals();
        ulong down = received >= _trafficReceived ? received - _trafficReceived : 0;
        ulong up = sent >= _trafficSent ? sent - _trafficSent : 0;
        _trafficReceived = received;
        _trafficSent = sent;
        _downloaded += down;
        _uploaded += up;
        if (user.DownloadedBytes.Value != _downloaded)
            user.DownloadedBytes.Value = _downloaded;
        if (user.UploadedBytes.Value != _uploaded)
            user.UploadedBytes.Value = _uploaded;
        float downRate = first || elapsed <= 0 ? 0f : (float)(down / elapsed);
        float upRate = first || elapsed <= 0 ? 0f : (float)(up / elapsed);
        if (user.DownloadSpeed.Value != downRate)
            user.DownloadSpeed.Value = downRate;
        if (user.UploadSpeed.Value != upRate)
            user.UploadSpeed.Value = upRate;
        if (downRate > user.DownloadSpeedMax.Value)
            user.DownloadSpeedMax.Value = downRate;
        if (upRate > user.UploadSpeedMax.Value)
            user.UploadSpeedMax.Value = upRate;
    }

    public void Update(double delta)
    {
        WorldThreadId = Environment.CurrentManagedThreadId;
        // a late update that never came still lets the sync thread go, a frame late rather than a second
        if (_refreshOwed)
            OweNoRefresh();

        if (_state != WorldState.Running) return;

        _hookManager?.ImplementerLock(System.Threading.Thread.CurrentThread);
        try
        {
            var scaledDelta = delta * TimeScale;
            Time.Advance(scaledDelta);

            // unscaled delta, the correction chases another machines clock so the world time scale doesnt apply
            SessionClock.Advance(delta);

            // replicated FPS for the session UI, the local user writes it, rounded so it doesn't churn sync every frame -xlinka
            var localUser = LocalUser;
            long fpsNow = Environment.TickCount64;
            if (localUser != null && (_userFpsAt == 0 || fpsNow - _userFpsAt >= 500))
            {
                _userFpsAt = fpsNow;
                var metrics = Engine.Current?.Metrics;
                double machine = metrics == null ? 0.0 : metrics.HasViewFrames ? metrics.ViewFPS : metrics.AverageFPS;
                float fps = MathF.Round(machine > 0.0 ? (float)machine : Time.FramesPerSecond);
                if (System.Math.Abs(localUser.FPS.Value - fps) >= 1f)
                    localUser.FPS.Value = fps;
            }

            if (localUser != null)
                UpdateLocalUserState(localUser);
            // a server's own user has no body on purpose, nothing goes and fetches it one - xlinka
            if (localUser != null && !IsUserspace && _state == WorldState.Running && !Engine.IsDedicatedServer)
                _bodyWatch.Update(this, localUser);
            if (localUser != null && !IsUserspace && _state == WorldState.Running && Time.UpdateIndex % 36 == 0)
                Networking.Session.SessionEditConsent.Upkeep(this);
            if (IsAuthority)
                UserLinkStats.Refresh(this);

            _updateManager?.BeginFrameProfiling();
            _updateManager?.BeginFrameAttribution();
            _worstAction = null;
            _worstActionTicks = 0;
            MarkGcAtFrameStart();
            // time parked on the world thread while the view runs ahead isnt this frames work
            long _ts = WorldStepper.Clock();
            double _mspt = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            double Lap() { long n = WorldStepper.Clock(); double ms = (n - _ts) * _mspt; _ts = n; return ms; }

            // poll first so packets dispatch before any world logic
            _session?.Poll();

            ProcessNextUpdateActions();
            ProcessSynchronousActions();
            DrainLoadBacklog();
            double msSync = Lap();

            long _pre = _ts;
            Networking.AssetFetcher.ProcessQueue();
            Assets.AssetLoadOrder.Tick(this);

            RunWorldEvents();
            PrePart(0, ref _pre);

            // streams before anything reads one, their tick lands interpolated values on this frame and resizes audio rings
            // components reading a stream must run after this -xlinka
            _updateManager?.UpdateStreams();
            PrePart(1, ref _pre);

            if (IsAuthority)
            {
                Workers?.RegisterTypes();
            }
            PrePart(2, ref _pre);

            if (_focus == WorldFocus.Focused)
            {
                ProcessInput((float)scaledDelta);
            }
            PrePart(3, ref _pre);

            UpdateCoroutines((float)scaledDelta);
            PrePart(4, ref _pre);

            // before anything reads a pose this frame
            Physics.Step();
            PrePart(5, ref _pre);

            LinkManager?.GrantLinks();
            PrePart(6, ref _pre);
            double msPre = Lap();

            // scripts after grants so they read settled drives, before components so their writes land before anything reads
            // them this frame
            _scripts?.Update((float)scaledDelta);
            double msScripts = Lap();

            UpdateComponents((float)scaledDelta);
            double msComp = Lap();

            _updateManager?.RunChangeApplications();
            double msChange = Lap();

            // the moved pass and the avatar pass place everything that moved up to here, a cast only needs what moves after
            _updateManager?.ForgetMovedColliders();
            RunFramePasses();
            long _passesEnd = WorldStepper.Clock();

            // deferred WorldTransformChanged before hooks, so a handler re-driving a transform reaches the engine this frame
            _updateManager?.ProcessMovedSlots();
            long _movedEnd = WorldStepper.Clock();

            _hookQueueMs = Engine.RendererQueueFlush?.Invoke() ?? 0.0;
            _updateManager?.ProcessHookUpdates((float)scaledDelta);
            _hookPassesMs = (_passesEnd - _ts) * _mspt;
            _hookMovedMs = (_movedEnd - _passesEnd) * _mspt;
            double msHooks = Lap();

            ProcessDestructions();

            _trashBin?.Update();
            double msEnd = Lap();

            double msTotal = msSync + msPre + msScripts + msComp + msChange + msHooks + msEnd;

            // publish the previous late-pass duration because background worlds skip LateUpdate - xlinka
            LastFrameProfile = new FrameProfile(
                Time.UpdateIndex, msTotal, msSync, msPre, msComp, msChange, msHooks, msEnd, _lastLateMs, msScripts);

            Metrics.UpdatesProcessed++;
            Metrics.TotalUpdateMs += msTotal;
            Metrics.PeakUpdateTimeMs = System.Math.Max(Metrics.PeakUpdateTimeMs, msTotal);
            // exponential average, no ring buffer, and it follows a world getting heavier as it loads
            Metrics.AverageUpdateTimeMs = Metrics.AverageUpdateTimeMs <= 0.0
                ? msTotal
                : Metrics.AverageUpdateTimeMs * 0.95 + msTotal * 0.05;

            if (msTotal > SlowFrameMs)
                NoteSlowFrame(msTotal, msSync, msPre, msScripts, msComp, msChange, msHooks, msEnd);
            else if (_slowFrameCount > 0 && Time.TotalTime - _slowWindowStart >= SlowReportWindowSeconds)
                FlushSlowFrameReport();

            // the sync thread waits for this before new-user init, so OnUserJoined has fired and avatars exist. a late
            // update coming this frame sends it instead, see LateUpdateFollows
            if (LateUpdateFollows)
                _refreshOwed = true;
            else
                _session?.Sync?.SignalRefreshFinished();

            // missing-root respawn watchdog, heals a bodyless local user. -xlinka
            if (!Engine.IsDedicatedServer)
                TickMissingRootWatchdog();
        }
        finally
        {
            _hookManager?.ImplementerUnlock();
        }
    }

    public void FixedUpdate(double fixedDelta)
    {
        // physics is on the platform layer and nothing here uses a fixed tick. kept as an entry point for the world
        // manager's pacing loop -xlinka
    }

    public void LateUpdate(double delta)
    {
        WorldThreadId = Environment.CurrentManagedThreadId;

        if (_state != WorldState.Running) return;

        _hookManager?.ImplementerLock(System.Threading.Thread.CurrentThread);
        try
        {
            var scaledDelta = delta * TimeScale;

            long lateStart = WorldStepper.Clock();

            _updateManager?.RunLateUpdates((float)scaledDelta);

            // main pass order, a late components moves fire WorldTransformChanged before the hooks flush -xlinka
            _updateManager?.ProcessMovedSlots();

            _updateManager?.ProcessHookUpdates((float)scaledDelta);

            // the late pass runs a SECOND full hook flush, time it or its cost never shows in the frame numbers -xlinka
            _lastLateMs = (WorldStepper.Clock() - lateStart)
                * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Metrics.TotalUpdateMs += _lastLateMs;
        }
        finally
        {
            _hookManager?.ImplementerUnlock();
            if (_refreshOwed)
                OweNoRefresh();
        }
    }

    private double _lastLateMs;

    // THE SYNC CYCLE STARTS AFTER THE LATE UPDATE. -xlinka
    // told at the end of Update the sync thread took the model for its deltas and its next messages right then, and
    // the late update straight after sat waiting on it every cycle, tens to hundreds of ms a frame while a body or an
    // avatar came in. let go after the late pass its turn runs while this machine draws, and the deltas carry what the
    // late pass moved this frame. the world manager sets this for worlds it late updates this frame
    internal bool LateUpdateFollows { get; set; }

    private bool _refreshOwed;

    private void OweNoRefresh()
    {
        _refreshOwed = false;
        _session?.Sync?.SignalRefreshFinished();
    }

    public readonly struct FrameProfile
    {
        public readonly ulong UpdateIndex;
        public readonly double TotalMs;
        public readonly double SyncMs;
        public readonly double PreMs;
        public readonly double CompMs;
        public readonly double ChangeMs;
        public readonly double HooksMs;
        public readonly double EndMs;
        public readonly double LateMs;
        public readonly double ScriptsMs;

        public FrameProfile(ulong updateIndex, double total, double sync, double pre, double comp,
            double change, double hooks, double end, double late, double scripts)
        {
            UpdateIndex = updateIndex;
            TotalMs = total;
            SyncMs = sync;
            PreMs = pre;
            CompMs = comp;
            ChangeMs = change;
            HooksMs = hooks;
            EndMs = end;
            LateMs = late;
            ScriptsMs = scripts;
        }
    }

    public FrameProfile LastFrameProfile { get; private set; }

    private void ProcessInput(float delta)
    {
    }

    private void UpdateCoroutines(float delta)
    {
        // both lists change under _syncLock from any thread. snapshot ready work under the lock, run it outside so a
        // callback scheduling more doesn't re-enter the lock -xlinka
        List<Action>? readyActions = null;
        lock (_syncLock)
        {
            if (_coroutinesToAdd.Count > 0)
            {
                _coroutines.AddRange(_coroutinesToAdd);
                _coroutinesToAdd.Clear();
            }

            for (int i = _delayedActions.Count - 1; i >= 0; i--)
            {
                var d = _delayedActions[i];
                d.Remaining -= delta;
                if (d.Remaining <= 0f)
                {
                    (readyActions ??= new List<Action>()).Add(d.Action);
                    _delayedActions.RemoveAt(i);
                }
            }

            for (int i = _updateActions.Count - 1; i >= 0; i--)
            {
                var u = _updateActions[i];
                u.Remaining--;
                if (u.Remaining <= 0)
                {
                    (readyActions ??= new List<Action>()).Add(u.Action);
                    _updateActions.RemoveAt(i);
                }
            }
        }

        if (readyActions != null)
        {
            foreach (var action in readyActions)
            {
                try { action(); }
                catch (Exception ex) { LumoraLogger.Error($"World: delayed action error: {ex}"); }
            }
        }

        // one step per coroutine per update. a coroutine started mid-pass is staged and promoted next update, so this pass
        // isn't disturbed
        if (_coroutines.Count == 0)
            return;

        for (int i = _coroutines.Count - 1; i >= 0; i--)
        {
            var c = _coroutines[i];

            if (c.WaitTask != null)
            {
                if (!c.WaitTask.IsCompleted) continue;
                c.WaitTask = null;
            }
            else if (c.Wait > 0f)
            {
                c.Wait -= delta;
                if (c.Wait > 0f) continue;
            }

            bool moved;
            try { moved = c.Routine.MoveNext(); }
            catch (Exception ex)
            {
                LumoraLogger.Error($"World: coroutine error: {ex}");
                _coroutines.RemoveAt(i);
                continue;
            }

            if (!moved)
            {
                _coroutines.RemoveAt(i);
                continue;
            }

            switch (c.Routine.Current)
            {
                case float f: c.Wait = f; break;
                case double d: c.Wait = (float)d; break;
                case int n: c.Wait = n; break;
                case Task t: c.WaitTask = t; break;
                default: c.Wait = 0f; break; // yield null -> resume next update
            }
        }
    }

    private void UpdateComponents(float delta)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        _updateManager?.RunStartups();
        _updateManager?.RunStartupRetries(); // re-drive anything whose startup threw, transient join-window denials
        long startupsEnd = System.Diagnostics.Stopwatch.GetTimestamp();
        _updateManager?.RunUpdates(delta);
        long updatesEnd = System.Diagnostics.Stopwatch.GetTimestamp();

        // after components, an emitter that moved this frame must give the mixer its end position
        Audio?.Update();
        long audioEnd = System.Diagnostics.Stopwatch.GetTimestamp();

        double toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _compStartupsMs = (startupsEnd - started) * toMs;
        _compUpdatesMs = (updatesEnd - startupsEnd) * toMs;
        _compAudioMs = (audioEnd - updatesEnd) * toMs;
    }

    private void ProcessDestructions()
    {
        _updateManager?.RunDestructions();
    }

    public void RegisterEventReceiver(IWorldEventReceiver receiver)
    {
        foreach (WorldEvent eventType in Enum.GetValues(typeof(WorldEvent)))
        {
            if (receiver.HasEventHandler(eventType))
            {
                _worldEventReceivers[(int)eventType].Add(receiver);
            }
        }
    }

    public void UnregisterEventReceiver(IWorldEventReceiver receiver)
    {
        foreach (WorldEvent eventType in Enum.GetValues(typeof(WorldEvent)))
        {
            if (receiver.HasEventHandler(eventType))
            {
                _worldEventReceivers[(int)eventType].Remove(receiver);
            }
        }
    }

    private void TriggerUserJoinedEvent(User user)
    {
        _joinedUsers.Add(user);
        if (user != null && !_awaitingSpawn.Contains(user))
            _awaitingSpawn.Add(user);
    }

    private void TriggerUserLeftEvent(User user)
    {
        _leftUsers.Add(user);
        _awaitingSpawn.Remove(user);
    }

    // OnWorldSaved only for a save that reached disk, never from the serializer, handlers clear dirty flags on this -xlinka
    public void NotifyWorldSaved(string path)
    {
        _savedWorldPaths.Add(path ?? string.Empty);
    }

    // raises OnWorldSaved on success. use this, not the storage API directly, or the event lies
    public bool SaveToFile(string path, bool encrypt = false)
    {
        if (PublishedWorldCopies.Refuses(this, out var copyRefusal))
        {
            LumoraLogger.Warn($"World: refused to write '{Name}' to a file: {copyRefusal}");
            return false;
        }
        if (!Persistence.WorldStorage.SaveToFile(this, path, encrypt))
            return false;
        NotifyWorldSaved(path);
        MarkContentSaved();
        return true;
    }

    // NOT gated on a receiver, startup dispatches events before component startups run
    // so a receiver registering in the frame of a join would miss the spawn -xlinka
    private void ProcessPendingUserSpawns()
    {
        if (_awaitingSpawn.Count == 0)
            return;

        for (int i = _awaitingSpawn.Count - 1; i >= 0; i--)
        {
            var user = _awaitingSpawn[i];
            if (user == null || user.IsDestroyed)
            {
                _awaitingSpawn.RemoveAt(i);
                continue;
            }

            var root = user.UserRootRef?.Target;
            if (root == null || root.IsDestroyed || root.Slot == null || root.HeadSlot == null)
                continue;

            _awaitingSpawn.RemoveAt(i);
            _spawnedUsers.Add(user);
        }
    }

    private void RunWorldEvents()
    {
        while (_rosterChanges.TryDequeue(out var change))
        {
            try
            {
                (change.Added ? UserAdded : UserRemoved)?.Invoke(change.User);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Error in user roster handler: {ex.Message}");
            }
        }

        if (_joinedUsers.Count > 0)
        {
            foreach (var user in _joinedUsers)
            {
                foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnUserJoined])
                {
                    try
                    {
                        receiver.OnUserJoined(user);
                    }
                    catch (Exception ex)
                    {
                        LumoraLogger.Error($"Error in OnUserJoined handler: {ex.Message}");
                    }
                }
            }
            _joinedUsers.Clear();
        }

        if (_leftUsers.Count > 0)
        {
            foreach (var user in _leftUsers)
            {
                foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnUserLeft])
                {
                    try
                    {
                        receiver.OnUserLeft(user);
                    }
                    catch (Exception ex)
                    {
                        LumoraLogger.Error($"Error in OnUserLeft handler: {ex.Message}");
                    }
                }
            }
            _leftUsers.Clear();
        }

        ProcessPendingUserSpawns();

        if (_spawnedUsers.Count > 0)
        {
            foreach (var user in _spawnedUsers)
            {
                foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnUserSpawn])
                {
                    try
                    {
                        receiver.OnUserSpawn(user);
                    }
                    catch (Exception ex)
                    {
                        LumoraLogger.Error($"Error in OnUserSpawn handler: {ex.Message}");
                    }
                }
            }
            _spawnedUsers.Clear();
        }

        if (_savedWorldPaths.Count > 0)
        {
            foreach (var path in _savedWorldPaths)
            {
                foreach (var receiver in _worldEventReceivers[(int)WorldEvent.OnWorldSaved])
                {
                    try
                    {
                        receiver.OnWorldSaved(path);
                    }
                    catch (Exception ex)
                    {
                        LumoraLogger.Error($"Error in OnWorldSaved handler: {ex.Message}");
                    }
                }
            }
            _savedWorldPaths.Clear();
        }
    }

    public Slot AddSlot(string name = "Slot")
    {
        return RootSlot.AddSlot(name);
    }

    // REFERENCE REMAPPING
    // element registry not the slot tree, a tree walk misses references on elements not parented under a slot -xlinka

    public int ReplaceReferenceTargets(IWorldElement currentTarget, IWorldElement newTarget, bool clearIfIncompatible)
    {
        if (currentTarget == null)
            return 0;

        var single = new Dictionary<RefID, IWorldElement>(1) { [currentTarget.ReferenceID] = newTarget };
        return ReplaceReferenceTargets(single, clearIfIncompatible);
    }

    // driven references left alone, the drive would overwrite
    // incompatible target type, not re-aimed, clearIfIncompatible empties it
    public int ReplaceReferenceTargets(IReadOnlyDictionary<RefID, IWorldElement> replacements, bool clearIfIncompatible)
    {
        if (replacements == null || replacements.Count == 0 || ReferenceController == null)
            return 0;

        // snapshot first, a re-aim fires change callbacks that can touch the data model mid-enumeration
        var found = new List<ISyncRef>();
        foreach (var entry in ReferenceController.AllObjects)
        {
            if (entry.Value is ISyncRef syncRef && !syncRef.Value.IsNull && replacements.ContainsKey(syncRef.Value))
                found.Add(syncRef);
        }

        int changed = 0;
        int refused = 0;
        foreach (var syncRef in found)
        {
            if (syncRef is Networking.Sync.SyncElement { IsDestroyed: true } or Networking.Sync.SyncElement { IsBlockedByDrive: true })
                continue;
            if (!replacements.TryGetValue(syncRef.Value, out var replacement))
                continue;

            try
            {
                if (syncRef.TrySet(replacement))
                {
                    changed++;
                }
                else if (clearIfIncompatible)
                {
                    syncRef.Clear();
                    changed++;
                }
            }
            catch (Exception)
            {
                // gate denied or the member refused. count it and keep going, stopping halfway leaves a worse mess -xlinka
                refused++;
            }
        }

        if (refused > 0)
            LumoraLogger.Warn($"World: {refused} reference(s) could not be re-aimed (denied or refused).");

        return changed;
    }

    private void CreateSessionJoinIndicator()
    {
        if (IsAuthority || LocalUser == null || WorldManager?.FocusedWorld == null)
            return;

        try
        {
            var currentWorld = WorldManager.FocusedWorld;

            RunSynchronously(() =>
            {
                SessionJoinIndicator.CreateIndicatorAsync(currentWorld, this, _session!.Sync, indicator =>
                {
                    if (indicator != null)
                    {
                        LumoraLogger.Debug($"Created session join indicator in world '{currentWorld.Name}' for joining '{Name}'");
                    }
                    else
                    {
                        LumoraLogger.Warn("Failed to create session join indicator");
                    }
                });
            });
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Error creating session join indicator: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            LumoraLogger.Warn($"World: Already disposed world '{WorldName.Value}'");
            return;
        }

        LumoraLogger.Log($"World: Disposing world '{WorldName.Value}'");
        using var hold = WorldStepper.HoldPark();

        IsDestroyed = true;
        IsDisposed = true;

        if (_sessionAccessId != null)
            Networking.Web.WebAccess.ForgetSession(_sessionAccessId);

        Action<World>? destroyed;
        lock (_stateLock)
        {
            if (_state != WorldState.Destroyed)
                _state = WorldState.Destroyed;
            destroyed = _whenDestroyed;
            _whenDestroyed = null;
        }
        try { destroyed?.Invoke(this); }
        catch (Exception ex) { LumoraLogger.Error($"World: Error in WhenDestroyed handler during dispose: {ex}"); }

        lock (_syncLock)
        {
            while (_synchronousActions.Count > 0)
            {
                try
                {
                    RunTimed(_synchronousActions.Dequeue());
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"World: Error in disposal synchronous action: {ex}");
                }
            }
        }

        // parked continuations, running these lets a NextUpdate waiter unwind its finally blocks
        // IsDisposed is set so the awaiter cancels the task instead of reentering a dead world -xlinka
        List<Action> parked;
        lock (_syncLock)
        {
            parked = _nextUpdateActions.Select(p => p.Action).ToList();
            _nextUpdateActions.Clear();
        }
        foreach (var action in parked)
        {
            try { action(); }
            catch (Exception ex) { LumoraLogger.Error($"World: Error in disposal next-update action: {ex}"); }
        }

        try
        {
            _session?.Dispose();
            _session = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error disposing session: {ex.Message}");
        }

        try
        {
            SyncController?.Dispose();
            SyncController = null!;
            LinkManager?.Dispose();
            LinkManager = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error disposing sync controller: {ex.Message}");
        }

        foreach (var user in _users.ToList())
        {
            try
            {
                user?.Dispose();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"World: Error disposing user: {ex.Message}");
            }
        }

        try
        {
            RootSlot?.Destroy();
            // Destroy queues OnDestroy callbacks, flush them before managers and the ReferenceController clear so components can unregister
            _updateManager?.RunDestructions();
            RootSlot = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error disposing root slot: {ex.Message}");
        }

        try
        {
            // after the destructions above, each component unregisters its own voices first
            Audio?.Dispose();
            Audio = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error disposing audio manager: {ex.Message}");
        }

        _users?.Clear();
        System.Threading.Volatile.Write(ref _userCount, 0);
        _slotsByTag?.Clear();
        _rootSlots?.Clear();
        _joinedUsers?.Clear();
        _leftUsers?.Clear();
        _awaitingSpawn?.Clear();
        _spawnedUsers?.Clear();
        _savedWorldPaths?.Clear();

        if (_worldEventReceivers != null)
        {
            for (int i = 0; i < _worldEventReceivers.Length; i++)
            {
                _worldEventReceivers[i]?.Clear();
            }
        }

        try
        {
            _hookManager?.Dispose();
            _hookManager = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error disposing hook manager: {ex.Message}");
        }

        try
        {
            _trashBin = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error clearing trash bin: {ex.Message}");
        }

        try
        {
            _updateManager = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error clearing update manager: {ex.Message}");
        }

        try
        {
            _refIDAllocator = null!;
            _hookTypes = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error clearing managers: {ex.Message}");
        }

        try
        {
            ReferenceController?.Dispose();
            ReferenceController = null!;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"World: Error disposing reference controller: {ex.Message}");
        }

        LumoraLogger.Log($"World: Disposed world '{WorldName.Value}'");
        GcPacer.WorldClosed();
    }
>>>>>>> 9e938f44 (Accessibility Menu)
}

