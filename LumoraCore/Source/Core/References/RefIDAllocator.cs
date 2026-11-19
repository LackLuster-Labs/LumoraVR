// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// one byte per user, 1-253, as its ID domain. authority is 0, local objects 254
public class RefIDAllocator
{
    private byte _nextUserByte = RefIDConstants.FIRST_USER_BYTE;
    private readonly World _world;
    private readonly object _lock = new object();

    // latest position per user byte, for save/load
    private readonly ulong[] _latestUserPosition = new ulong[256];

    private readonly Dictionary<byte, User> _userByteToUser = new Dictionary<byte, User>();

    private readonly SortedSet<byte> _freedUserBytes = new SortedSet<byte>();

    // holder per byte this session, account id else machine key. a byte stays with its holder for the whole session so
    // what they made stays theirs after they leave and a rejoin gets the same byte back. ownership IS the byte -xlinka
    private readonly Dictionary<byte, string> _byteHolder = new Dictionary<byte, string>();

    public static string? HolderKey(string? accountId, string? machineId)
        => !string.IsNullOrEmpty(accountId) ? "account:" + accountId
            : !string.IsNullOrEmpty(machineId) ? "machine:" + machineId
            : null;

    private long _totalAllocations;
    private long _authorityAllocations;
    private long _localAllocations;

    public RefIDAllocator(World world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));

        for (int i = 0; i < 256; i++)
        {
            _latestUserPosition[i] = 1;
        }
    }

    #region Allocation

    public RefIDRange AllocateUserIDRange(User user = null!) => AllocateUserIDRange(user, null);

    // holder = HolderKey of the joiner. their own freed byte first, then a never used one, then once every byte has
    // been out a freed byte with nothing alive in it
    // a freed byte still holding another users things never goes to anyone else. past that the pool is full and this
    // throws so the join is refused -xlinka
    public RefIDRange AllocateUserIDRange(User? user, string? holder)
    {
        lock (_lock)
        {
            byte userByte;
            if (!TakeFreedOf(holder, out userByte))
            {
                if (_nextUserByte <= RefIDConstants.MAX_USER_BYTE)
                    userByte = _nextUserByte++;
                else if (!TakeEmptyFreed(out userByte))
                    throw new InvalidOperationException(
                        $"Ran out of user allocation bytes: all {RefIDConstants.MAX_USER_BYTE} have been handed out this session and every free one still holds someone's things.");
            }

            if (!string.IsNullOrEmpty(holder))
                _byteHolder[userByte] = holder!;
            else
                _byteHolder.Remove(userByte);

            // a reused byte resumes past every id it minted, no replay
            var range = new RefIDRange(
                RefID.Construct(userByte, ResumePosition(userByte)),
                RefID.GetRangeEndExclusive(userByte));

            if (user != null)
            {
                _userByteToUser[userByte] = user;
            }

            LumoraLogger.Debug($"Allocated ID range for user byte {userByte}: {range}");

            return range;
        }
    }

    // another freed byte the same holder had this session so its items stay theirs, see World.RemoveUser. 0 if none
    public byte TakeSpareOf(string? holder)
    {
        lock (_lock)
            return TakeFreedOf(holder, out var spare) ? spare : (byte)0;
    }

    private bool TakeFreedOf(string? holder, out byte userByte)
    {
        userByte = 0;
        if (string.IsNullOrEmpty(holder))
            return false;
        foreach (var freed in _freedUserBytes)
        {
            if (_byteHolder.TryGetValue(freed, out var held) && held == holder)
            {
                userByte = freed;
                break;
            }
        }
        return userByte != 0 && _freedUserBytes.Remove(userByte);
    }

    // one registry pass for every byte at once, only hit once the pool has run dry
    private bool TakeEmptyFreed(out byte userByte)
    {
        userByte = 0;
        if (_freedUserBytes.Count == 0)
            return false;
        var alive = _world.ReferenceController?.BytesWithLiveObjects();
        foreach (var freed in _freedUserBytes)
        {
            if (alive == null || !alive[freed])
            {
                userByte = freed;
                break;
            }
        }
        if (userByte == 0 || !_freedUserBytes.Remove(userByte))
            return false;
        LumoraLogger.Log($"RefIDAllocator: every user byte is out; handing on byte {userByte}, nothing of its last holder is left");
        return true;
    }

    public string? HolderOf(byte userByte)
    {
        lock (_lock)
            return _byteHolder.TryGetValue(userByte, out var holder) ? holder : null;
    }

    // fresh byte starts at 1, recycled starts past the last occupants registrations plus USER_JOIN_HEADROOM
    // high-water mark comes from the reference controller since joiners mint client side. position is never re-packed -xlinka
    private ulong ResumePosition(byte userByte)
    {
        ulong seen = System.Math.Max(
            _world.ReferenceController?.GetLatestPosition(userByte) ?? 0UL,
            _latestUserPosition[userByte]);

        if (seen <= 1)
        {
            return 1;
        }

        ulong resume = seen + 1;
        // 2^56 positions per byte, no session runs long enough to recycle one that far. clamping beats wrapping into
        // ids already handed out
        if (resume > RefID.MaxPosition - RefIDConstants.USER_JOIN_HEADROOM)
        {
            LumoraLogger.Warn($"RefIDAllocator: user byte {userByte} is out of position space, restarting it at 1.");
            resume = 1;
        }

        _latestUserPosition[userByte] = resume;
        return resume;
    }

    public (RefID start, RefID end) AllocateUserIDRangeTuple(User user = null!)
    {
        var range = AllocateUserIDRange(user);
        return (range.Start, range.End);
    }

    public RefIDRange GetAuthorityIDRange()
    {
        return RefIDRange.Authority;
    }

    public RefIDRange GetLocalIDRange()
    {
        return RefIDRange.Local;
    }

    // byte goes back to the free pool. the position counter is left alone on purpose so a reused byte never replays old ids
    public void ReleaseUserAllocation(byte userByte)
    {
        lock (_lock)
        {
            _userByteToUser.Remove(userByte);

            // only recycle bytes we handed out, never add one twice -xlinka
            if (RefIDConstants.IsValidUserByte(userByte) && userByte < _nextUserByte)
            {
                _freedUserBytes.Add(userByte);
            }

            LumoraLogger.Debug($"Released allocation for user byte {userByte}");
        }
    }

    #endregion

    #region Position Tracking

    public void UpdateLatestPosition(RefID id)
    {
        byte userByte = id.GetUserByte();
        ulong position = id.GetPosition();

        lock (_lock)
        {
            if (position > _latestUserPosition[userByte])
            {
                _latestUserPosition[userByte] = position;
            }

            _totalAllocations++;
            if (userByte == RefIDConstants.AUTHORITY_BYTE)
                _authorityAllocations++;
            else if (userByte == RefIDConstants.LOCAL_BYTE)
                _localAllocations++;
        }
    }

    public ulong GetLatestPosition(byte userByte)
    {
        lock (_lock)
        {
            return _latestUserPosition[userByte];
        }
    }

    public void SetLatestPosition(byte userByte, ulong position)
    {
        lock (_lock)
        {
            _latestUserPosition[userByte] = position;
        }
    }

    public RefID PeekNextID(byte userByte)
    {
        lock (_lock)
        {
            return RefID.Construct(userByte, _latestUserPosition[userByte] + 1);
        }
    }

    #endregion

    #region Query Methods

    public int AllocatedUserCount
    {
        get
        {
            lock (_lock)
            {
                // high-water mark minus the free pool = live users -xlinka
                return (_nextUserByte - RefIDConstants.FIRST_USER_BYTE) - _freedUserBytes.Count;
            }
        }
    }

    public int MaxUserCount => RefIDConstants.MAX_USERS;

    public int RemainingUserSlots => MaxUserCount - AllocatedUserCount;

    public bool CanAllocateMoreUsers => RemainingUserSlots > 0;

    public User GetUserForByte(byte userByte)
    {
        lock (_lock)
        {
            return (_userByteToUser.TryGetValue(userByte, out var user) ? user : null) ?? null!;
        }
    }

    public User GetOwner(RefID refId)
    {
        if (refId.IsNull || refId.IsLocalID || refId.IsAuthorityID)
            return null!;

        return GetUserForByte(refId.GetUserByte());
    }

    public bool BelongsToUser(RefID refId, User user)
    {
        if (user == null || refId.IsNull)
            return false;

        byte userByte = refId.GetUserByte();
        lock (_lock)
        {
            return _userByteToUser.TryGetValue(userByte, out var owner) && owner == user;
        }
    }

    public ulong GetAllocationCount(byte userByte)
    {
        lock (_lock)
        {
            return _latestUserPosition[userByte];
        }
    }

    public double GetUtilization(byte userByte)
    {
        lock (_lock)
        {
            return (double)_latestUserPosition[userByte] / RefID.MaxPosition * 100.0;
        }
    }

    #endregion

    #region Statistics

    public long TotalAllocations
    {
        get { lock (_lock) return _totalAllocations; }
    }

    public long AuthorityAllocations
    {
        get { lock (_lock) return _authorityAllocations; }
    }

    public long LocalAllocations
    {
        get { lock (_lock) return _localAllocations; }
    }

    public string GetDiagnostics()
    {
        lock (_lock)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"RefIDAllocator Diagnostics:");
            sb.AppendLine($"  Users allocated: {AllocatedUserCount}/{MaxUserCount}");
            sb.AppendLine($"  Total allocations: {_totalAllocations}");
            sb.AppendLine($"  Authority allocations: {_authorityAllocations}");
            sb.AppendLine($"  Local allocations: {_localAllocations}");
            sb.AppendLine($"  Authority position: {_latestUserPosition[RefIDConstants.AUTHORITY_BYTE]}");
            sb.AppendLine($"  Local position: {_latestUserPosition[RefIDConstants.LOCAL_BYTE]}");

            foreach (var kvp in _userByteToUser)
            {
                sb.AppendLine($"  User byte {kvp.Key}: {kvp.Value?.UserName ?? "Unknown"} (pos: {_latestUserPosition[kvp.Key]})");
            }

            return sb.ToString();
        }
    }

    #endregion

    #region Lifecycle

    public void Reset()
    {
        lock (_lock)
        {
            _nextUserByte = RefIDConstants.FIRST_USER_BYTE;
            _userByteToUser.Clear();
            _freedUserBytes.Clear();
            _byteHolder.Clear();
            _totalAllocations = 0;
            _authorityAllocations = 0;
            _localAllocations = 0;

            for (int i = 0; i < 256; i++)
            {
                _latestUserPosition[i] = 1;
            }

            LumoraLogger.Debug("RefIDAllocator reset");
        }
    }

    #endregion
}

