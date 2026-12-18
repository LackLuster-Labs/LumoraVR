// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public class ReferenceController : IDisposable
{
    public bool BlockAllocations { get; set; }

    private int _allocationBlockCount;

    // hard block throws, the OnAwake soft block only warns
    public bool AllocationsBlocked => BlockAllocations;

    public bool InSoftBlockContext => _allocationBlockCount > 0;

    // slots and components defer full init while a batch decodes
    public bool IsDecodingBatch { get; private set; }

    // nests. wraps OnAwake, creating objects in there only warns
    public void BlockAllocationsStart()
    {
        _allocationBlockCount++;
    }

    public void BlockAllocationsEnd()
    {
        if (_allocationBlockCount > 0)
            _allocationBlockCount--;
    }

    public void BeginBatchDecode()
    {
        IsDecodingBatch = true;
    }

    public void EndBatchDecode()
    {
        IsDecodingBatch = false;
    }

    private readonly RefIdMap<IWorldElement> _objects = new();

    // bumped by every object registered or let go, so a reader can tell nothing came or went since it last looked
    public long ElementChanges { get; private set; }
    
    private readonly Dictionary<RefID, List<IWorldElementReceiver>> _pendingRequests = new();
    
    private readonly Stack<AllocationContext> _allocationStack = new();
    private AllocationContext _currentAllocation;
    
    private ulong _localAllocationPosition = 1;
    private int _localAllocationDepth;

    // per user byte high-water position for owned allocation blocks. seeded from the join grant via
    // SetOwnedStartPosition, carried across re-entry so an owned block always mints fresh ids -xlinka
    private readonly ulong[] _ownedAllocationPosition = new ulong[256];
    private ulong GetOwnedPosition(byte b) => _ownedAllocationPosition[b] == 0 ? 1UL : _ownedAllocationPosition[b];

    // joiners mint client side so registrations are the only high-water mark. a recycled byte starts past it
    // never clear in PurgeUserByte, a rejoin would collide with in-flight references to the old objects -xlinka
    private readonly ulong[] _latestUserPosition = new ulong[256];

    // per user byte, start of the hosts range for that users scripts from the join grant. zero = no range
    // that users machine never mints at or past the fence, the authority refuses it if tried -xlinka
    private readonly ulong[] _scriptFence = new ulong[256];
    private readonly ulong[] _scriptPosition = new ulong[256];
    
    private readonly Dictionary<RefID, TrashEntry> _trashedObjects = new();
    
    public World World { get; }
    
    public IEnumerable<KeyValuePair<RefID, IWorldElement>> AllObjects => _objects;
    
    public int ObjectCount => _objects.Count;

    
    public int PendingRequestCount => _pendingRequests.Count;
    
    public string AllocationContextInfo => 
        $"User:{_currentAllocation.UserByte} Pos:{_currentAllocation.Position} Depth:{_allocationStack.Count}";
    
    public ReferenceController(World world)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        
        _currentAllocation = new AllocationContext
        {
            UserByte = RefIDConstants.AUTHORITY_BYTE,
            Position = 1,
            NestedDepth = 0
        };
    }
    
    #region Object Registration
    
    public void RegisterObject(IWorldElement element)
    {
        if (element == null)
            throw new ArgumentNullException(nameof(element));
        
        RefID id = element.ReferenceID;
        
        if (id.IsNull)
            throw new ArgumentException("Cannot register element with null RefID", nameof(element));
        
        if (_objects.ContainsKey(id))
        {
            var existing = _objects[id];
            throw new InvalidOperationException(
                $"RefID collision! {id} already registered to {existing.GetType().Name}, " +
                $"cannot register {element.GetType().Name}");
        }
        
        _objects[id] = element;
        ElementChanges++;

        ulong position = id.GetPosition();
        byte userByte = id.GetUserByte();
        if (position > _latestUserPosition[userByte])
            _latestUserPosition[userByte] = position;

        if (_taken != null && _taken.Remove(id))
            QueueReattach();

        if (_pendingRequests.TryGetValue(id, out var receivers))
        {
            _pendingRequests.Remove(id);
            foreach (var receiver in receivers)
            {
                try
                {
                    receiver.OnWorldElementAvailable(element);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"Exception in OnWorldElementAvailable: {ex}");
                }
            }
        }
    }
    
    public void UnregisterObject(IWorldElement element)
    {
        if (element == null) return;
        _objects.Remove(element.ReferenceID);
        ElementChanges++;
    }
    
    public void UnregisterObject(in RefID id)
    {
        _objects.Remove(id);
        ElementChanges++;
    }

    // purge user records without removing surviving spawned objects or host references break
    // allocation reuse must begin beyond surviving IDs - xlinka
    public int PurgeUserByte(byte userByte)
    {
        if (!RefIDConstants.IsValidUserByte(userByte))
            return 0;

        List<RefID> toRemove = null!;
        foreach (var pair in _objects)
        {
            if (pair.Key.GetUserByte() == userByte && ObjectBoundary.SlotOf(pair.Value) is not { IsDestroyed: false })
                (toRemove ??= new List<RefID>()).Add(pair.Key);
        }

        if (toRemove == null)
            return 0;

        foreach (var key in toRemove)
            _objects.Remove(key);
        ElementChanges++;

        LumoraLogger.Log($"ReferenceController: purged {toRemove.Count} leftover objects for user byte {userByte}");
        return toRemove.Count;
    }

    // user bytes that still have something alive, in one pass. same set PurgeUserByte would keep
    public bool[] BytesWithLiveObjects()
    {
        var alive = new bool[256];
        foreach (var pair in _objects)
        {
            byte userByte = pair.Key.GetUserByte();
            if (!alive[userByte] && RefIDConstants.IsValidUserByte(userByte) && ObjectBoundary.SlotOf(pair.Value) is { IsDestroyed: false })
                alive[userByte] = true;
        }
        return alive;
    }
    
    #endregion
    
    #region Object Lookup
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IWorldElement GetObjectOrNull(in RefID id)
    {
        _objects.TryGetValue(id, out var element);
        return element!;
    }
    
    public IWorldElement GetObjectOrThrow(in RefID id)
    {
        if (_objects.TryGetValue(id, out var element))
            return element;
        
        throw new KeyNotFoundException($"No object found with RefID {id}");
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetObject<T>(in RefID id, out T element) where T : class, IWorldElement
    {
        if (_objects.TryGetValue(id, out var obj) && obj is T typed)
        {
            element = typed;
            return true;
        }
        element = null!;
        return false;
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsObject(in RefID id)
    {
        return _objects.ContainsKey(id);
    }
    
    #endregion
    
    #region Async Reference Resolution
    
    // calls back inline if the object exists, else once it registers
    public void RequestObject(in RefID id, IWorldElementReceiver receiver)
    {
        if (id.IsNull)
            return;
        
        if (receiver == null)
            throw new ArgumentNullException(nameof(receiver));
        
        if (_objects.TryGetValue(id, out var element))
        {
            receiver.OnWorldElementAvailable(element);
            return;
        }
        
        if (!_pendingRequests.TryGetValue(id, out var list))
        {
            list = new List<IWorldElementReceiver>();
            _pendingRequests[id] = list;
        }
        list.Add(receiver);
    }
    
    public void CancelRequest(in RefID id, IWorldElementReceiver receiver)
    {
        if (_pendingRequests.TryGetValue(id, out var list))
        {
            list.Remove(receiver);
            if (list.Count == 0)
            {
                _pendingRequests.Remove(id);
            }
        }
    }
    
    #endregion

    #region Taken And Back

    // GUEST. what this machine took out and the host can still refuse. a refusal sends it back under the same id as a
    // new object, and a ref here still holding the removed one stays empty, a renderer undrawn. id, taken at - xlinka
    private Dictionary<RefID, double>? _taken;
    private bool _reattachQueued;
    private const int MostTaken = 4096;
    private const double TakenSeconds = 30.0;

    public void NoteTaken(in RefID id)
    {
        if (id.IsNull)
            return;
        double now = World?.TotalTime ?? 0.0;
        _taken ??= new Dictionary<RefID, double>();
        if (_taken.Count >= MostTaken)
        {
            List<RefID>? old = null;
            foreach (var pair in _taken)
            {
                if (pair.Value < now - TakenSeconds)
                    (old ??= new List<RefID>()).Add(pair.Key);
            }
            if (old == null)
                _taken.Clear();
            else
            {
                foreach (var key in old)
                    _taken.Remove(key);
            }
        }
        _taken[id] = now;
    }

    private void QueueReattach()
    {
        if (_reattachQueued || World == null)
            return;
        _reattachQueued = true;
        World.RunSynchronously(Reattach);
    }

    // once the batch that brought it back is in, a ref still holding a removed object whose id lives again takes the
    // new one, through its usual events so drives and renderers pick it up. one walk, only after a refusal - xlinka
    private void Reattach()
    {
        _reattachQueued = false;
        List<(IWorldElementReceiver Ref, IWorldElement Back)>? back = null;
        foreach (var pair in _objects)
        {
            if (pair.Value is not ISyncRef { RawTarget: { IsDestroyed: true } } held || pair.Value is not IWorldElementReceiver receiver)
                continue;
            if (_objects.TryGetValue(held.Value, out var live) && !live.IsDestroyed)
                (back ??= new List<(IWorldElementReceiver, IWorldElement)>()).Add((receiver, live));
        }
        if (back == null)
            return;
        foreach (var (receiver, live) in back)
        {
            try
            {
                receiver.OnWorldElementAvailable(live);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Exception re-attaching a ref: {ex}");
            }
        }
    }

    #endregion
    
    #region Allocation Block Management
    
    // for network decode and save load
    public void AllocationBlockBegin(in RefID id)
    {
        CheckAllocation();
        byte userByte = id.GetUserByte();
        ulong position = id.GetPosition();

        if (_currentAllocation.UserByte == userByte && _currentAllocation.Position == position)
        {
            _currentAllocation.NestedDepth++;
            return;
        }

        _allocationStack.Push(_currentAllocation);

        _currentAllocation = new AllocationContext
        {
            UserByte = userByte,
            Position = position,
            NestedDepth = 0
        };
    }
    
    public void AllocationBlockEnd()
    {
        if (_currentAllocation.NestedDepth > 0)
        {
            _currentAllocation.NestedDepth--;
            return;
        }

        if (_allocationStack.Count == 0)
        {
            throw new InvalidOperationException("Allocation stack is empty, cannot end block!");
        }
        
        _currentAllocation = _allocationStack.Pop();
    }
    
    // allocation contexts must unwind through using even on exceptions or later objects inherit the wrong ID domain - xlinka
    public readonly struct AllocationScope : IDisposable
    {
        internal enum Kind : byte { None, Local, Block, Owned, Script }

        private readonly ReferenceController? _controller;
        private readonly Kind _kind;
        private readonly byte _userByte;

        internal AllocationScope(ReferenceController controller, Kind kind, byte userByte = 0)
        {
            _controller = controller;
            _kind = kind;
            _userByte = userByte;
        }

        public void Dispose()
        {
            if (_controller == null)
                return;

            switch (_kind)
            {
                case Kind.Local:
                    _controller.LocalAllocationBlockEnd();
                    break;
                case Kind.Block:
                    _controller.AllocationBlockEnd();
                    break;
                case Kind.Owned:
                    _controller.OwnedAllocationBlockEnd(_userByte);
                    break;
                case Kind.Script:
                    _controller.ScriptAllocationBlockEnd(_userByte);
                    break;
            }
        }
    }

    public AllocationScope LocalAllocationScope()
    {
        LocalAllocationBlockBegin();
        return new AllocationScope(this, AllocationScope.Kind.Local);
    }

    public AllocationScope AllocationScopeAt(in RefID id)
    {
        AllocationBlockBegin(id);
        return new AllocationScope(this, AllocationScope.Kind.Block);
    }

    public AllocationScope OwnedAllocationScope(byte userByte)
    {
        OwnedAllocationBlockBegin(userByte);
        return new AllocationScope(this, AllocationScope.Kind.Owned, userByte);
    }

    // without an explicit allocation context, inherit the host-item byte under host content
    // on the authority, active guest content uses that guest byte's host script range, retaining its ownership domain - xlinka
    public AllocationScope InheritedAllocationScope(in RefID parentId)
    {
        if (_allocationStack.Count != 0 || _currentAllocation.UserByte != RefIDConstants.AUTHORITY_BYTE)
            return default;
        byte parentByte = parentId.GetUserByte();
        if (!RefIDConstants.IsValidUserByte(parentByte))
            return default;
        byte own = World.HostItemByte;
        if (own != 0 && parentByte == own)
            return OwnedAllocationScope(own);
        if (!World.IsAuthority || World.LocalUser?.HoldsByte(parentByte) != false || !HasScriptRoom(parentByte)
            || World.UserHoldingByte(parentByte) == null)
            return default;
        return ScriptAllocationScope(parentByte);
    }

    private bool HasScriptRoom(byte userByte)
        => _scriptFence[userByte] != 0 && _scriptPosition[userByte] < RefID.MaxPosition - RefIDConstants.USER_JOIN_HEADROOM;

    public void SetScriptFence(byte userByte, ulong position)
    {
        if (!RefIDConstants.IsValidUserByte(userByte))
            return;
        _scriptFence[userByte] = position;
        _scriptPosition[userByte] = position;
    }

    public ulong GetScriptFence(byte userByte) => _scriptFence[userByte];

    // below the byte's script fence = minted by that byte's own user
    public bool BelowScriptFence(in RefID id)
    {
        ulong fence = _scriptFence[id.GetUserByte()];
        return fence == 0 || id.GetPosition() < fence;
    }

    // host only, everything minted inside lands in the users script range and the range moves past it on close no
    // matter what happened inside - xlinka
    public AllocationScope ScriptAllocationScope(byte userByte)
    {
        if (!RefIDConstants.IsValidUserByte(userByte) || _scriptFence[userByte] == 0)
            throw new InvalidOperationException($"user byte {userByte} has no script range");
        ulong position = _scriptPosition[userByte];
        if (position >= RefID.MaxPosition - RefIDConstants.USER_JOIN_HEADROOM)
            throw new InvalidOperationException($"user byte {userByte} has run out of script range");
        AllocationBlockBegin(RefID.Construct(userByte, position));
        return new AllocationScope(this, AllocationScope.Kind.Script, userByte);
    }

    private void ScriptAllocationBlockEnd(byte userByte)
    {
        if (_currentAllocation.UserByte == userByte && _currentAllocation.NestedDepth == 0
            && _currentAllocation.Position > _scriptPosition[userByte])
            _scriptPosition[userByte] = _currentAllocation.Position;
        AllocationBlockEnd();
    }

    // for an element with an assigned id or a local parent. with neither it allocates in the caller's context and the
    // scope does nothing -xlinka
    public AllocationScope ElementAllocationScope(in RefID id, bool local)
    {
        if (id != RefID.Null)
            return AllocationScopeAt(id);
        if (local)
            return LocalAllocationScope();
        return default;
    }

    // prefer LocalAllocationScope -xlinka
    public void LocalAllocationBlockBegin()
    {
        CheckAllocation();
        if (_currentAllocation.UserByte == RefIDConstants.LOCAL_BYTE)
        {
            _localAllocationDepth++;
            return;
        }

        _allocationStack.Push(_currentAllocation);
        _currentAllocation = new AllocationContext
        {
            UserByte = RefIDConstants.LOCAL_BYTE,
            Position = _localAllocationPosition,
            NestedDepth = 0
        };
        _localAllocationDepth = 1;
    }
    
    public void LocalAllocationBlockEnd()
    {
        if (_currentAllocation.UserByte != RefIDConstants.LOCAL_BYTE)
        {
            throw new InvalidOperationException("Not in local allocation block!");
        }

        if (_localAllocationDepth > 1)
        {
            _localAllocationDepth--;
            return;
        }

        _localAllocationDepth = 0;

        _localAllocationPosition = _currentAllocation.Position;

        if (_allocationStack.Count == 0)
        {
            throw new InvalidOperationException("Allocation stack is empty!");
        }

        _currentAllocation = _allocationStack.Pop();
    }

    public void OwnedAllocationBlockBegin(byte userByte)
    {
        CheckAllocation();
        if (!RefIDConstants.IsValidUserByte(userByte))
            throw new ArgumentOutOfRangeException(nameof(userByte), "Owned block requires a real user byte (1-253)");

        // never resume a context at or past the script fence, thats a decode of host-made script objects and minting
        // from there nicks ids the host is about to use - xlinka
        if (_currentAllocation.UserByte == userByte
            && (_scriptFence[userByte] == 0 || _currentAllocation.Position < _scriptFence[userByte]))
        {
            _currentAllocation.NestedDepth++;
            return;
        }

        _allocationStack.Push(_currentAllocation);
        _currentAllocation = new AllocationContext
        {
            UserByte = userByte,
            Position = OwnedStart(userByte),
            NestedDepth = 0
        };
    }

    // two cursors mint this byte from one granted position, the default context and the owned blocks
    // block starts past every context and moves them past its take on close or ids repeat. script fence up = hosts -xlinka
    private ulong OwnedStart(byte userByte)
    {
        ulong start = GetOwnedPosition(userByte);
        foreach (var context in _allocationStack)
        {
            if (context.UserByte == userByte && BelowFence(userByte, context.Position) && context.Position > start)
                start = context.Position;
        }
        return start;
    }

    private void CatchUp(byte userByte, ulong reached)
    {
        if (!BelowFence(userByte, reached))
            return;
        if (_currentAllocation.UserByte == userByte && _currentAllocation.Position < reached)
            _currentAllocation.Position = reached;

        bool behind = false;
        foreach (var context in _allocationStack)
        {
            if (context.UserByte == userByte && context.Position < reached)
            {
                behind = true;
                break;
            }
        }
        if (!behind)
            return;
        // contexts are structs, rebuild the stack with them moved. ToArray is top first
        var contexts = _allocationStack.ToArray();
        _allocationStack.Clear();
        for (int i = contexts.Length - 1; i >= 0; i--)
        {
            var context = contexts[i];
            if (context.UserByte == userByte && context.Position < reached)
                context.Position = reached;
            _allocationStack.Push(context);
        }
    }

    private bool BelowFence(byte userByte, ulong position) => _scriptFence[userByte] == 0 || position < _scriptFence[userByte];

    // saves the high-water position so a later block in the same byte resumes above it -xlinka
    public void OwnedAllocationBlockEnd(byte userByte)
    {
        if (_currentAllocation.UserByte != userByte)
            throw new InvalidOperationException("Not in the matching owned allocation block!");

        if (_currentAllocation.NestedDepth > 0)
        {
            _currentAllocation.NestedDepth--;
            return;
        }

        ulong reached = _currentAllocation.Position;
        _ownedAllocationPosition[userByte] = reached;
        if (_allocationStack.Count == 0)
            throw new InvalidOperationException("Allocation stack is empty!");
        _currentAllocation = _allocationStack.Pop();
        CatchUp(userByte, reached);
    }

    // 0 when the byte was never used
    public ulong GetLatestPosition(byte userByte) => _latestUserPosition[userByte];

    // takes a BARE position already GetPosition()-decoded, never a packed RefID. see the JoinGrant handler -xlinka
    public void SetOwnedStartPosition(byte userByte, ulong position)
    {
        if (!RefIDConstants.IsValidUserByte(userByte))
            return;
        _ownedAllocationPosition[userByte] = position == 0 ? 1UL : position;
    }

    public RefID AllocateID()
    {
        CheckAllocation();
        RefID id = RefID.Construct(_currentAllocation.UserByte, _currentAllocation.Position);
        _currentAllocation.Position++;
        return id;
    }
    
    public RefID PeekID()
    {
        CheckAllocation();
        return RefID.Construct(_currentAllocation.UserByte, _currentAllocation.Position);
    }
    
    // for RefIDAllocator's user ranges
    public void SetAllocationContext(byte userByte, ulong position)
    {
        CheckAllocation();
        _currentAllocation = new AllocationContext
        {
            UserByte = userByte,
            Position = position,
            NestedDepth = 0
        };
    }
    
    public byte CurrentUserByte => _currentAllocation.UserByte;
    
    public ulong CurrentPosition => _currentAllocation.Position;
    
    public bool IsInLocalAllocation => _currentAllocation.UserByte == RefIDConstants.LOCAL_BYTE;
    
    #endregion
    
    #region Trash Integration
    
    // for a delete confirmation that needs a rollback
    public IWorldElement TryRetrieveFromTrash(ulong tick, RefID id)
    {
        if (_trashedObjects.TryGetValue(id, out var entry) && entry.TrashTick <= tick)
        {
            _trashedObjects.Remove(id);
            return entry.Element;
        }
        return null!;
    }
    
    // held until the delete is confirmed
    public void MoveToTrash(IWorldElement element, ulong tick)
    {
        if (element == null) return;
        
        _trashedObjects[element.ReferenceID] = new TrashEntry
        {
            Element = element,
            TrashTick = tick
        };
        
        UnregisterObject(element);
    }
    
    public void DeleteFromTrash(RefID id)
    {
        _trashedObjects.Remove(id);
    }
    
    // for a rejected delete
    public bool RestoreFromTrash(RefID id)
    {
        if (_trashedObjects.TryGetValue(id, out var entry))
        {
            _trashedObjects.Remove(id);
            RegisterObject(entry.Element);
            return true;
        }
        return false;
    }
    
    #endregion
    
    #region Cleanup
    
    // on world shutdown
    public void ClearPendingRequests()
    {
        _pendingRequests.Clear();
    }
    
    public void Reset()
    {
        _objects.Clear();
        _pendingRequests.Clear();
        _trashedObjects.Clear();
        _taken = null;
        _allocationStack.Clear();
        _localAllocationPosition = 1;
        _localAllocationDepth = 0;
        for (int i = 0; i < _ownedAllocationPosition.Length; i++)
        {
            _ownedAllocationPosition[i] = 1;
            _latestUserPosition[i] = 0;
        }
        BlockAllocations = false;
        _allocationBlockCount = 0;
        IsDecodingBatch = false;

        _currentAllocation = new AllocationContext
        {
            UserByte = RefIDConstants.AUTHORITY_BYTE,
            Position = 1,
            NestedDepth = 0
        };
    }
    
    public void Dispose()
    {
        Reset();
    }
    
    #endregion

    private void CheckAllocation()
    {
        // warn on OnAwake allocations but don't throw, some components really do create sync members there
        if (_allocationBlockCount > 0)
        {
            LumoraLogger.Warn(
                "RefID allocation during OnAwake context. This may indicate a component " +
                "creating new objects during initialization. Consider deferring to OnInit.");
        }

        if (BlockAllocations)
        {
            throw new InvalidOperationException(
                "No new reference IDs are handed out right now. Something is being " +
                "made in the wrong place");
        }
    }
    
    #region Internal Types
    
    private struct AllocationContext
    {
        public byte UserByte;
        public ulong Position;
        public int NestedDepth;
    }
    
    private struct TrashEntry
    {
        public IWorldElement Element;
        public ulong TrashTick;
    }
    
    #endregion
}

