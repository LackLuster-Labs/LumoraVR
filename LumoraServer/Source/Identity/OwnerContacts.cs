// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Session;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Server.Logging;

namespace Lumora.Server.Identity;

// the owner's friends and blocks for the Friends door, read with the host key at sign-in and every minute, once early
// when the door turns away someone the lists don't know. a read that fails keeps the last good lists - xlinka
public sealed class OwnerContacts : IHostContacts
{
    public const double Every = 60;
    public const double EarlyGap = 30;

    private sealed record Lists(HashSet<string> Friends, HashSet<string> Blocked, string Self);

    private readonly Func<Task<ApiResponse<HostFriends>>?> _read;
    private readonly Func<string?> _tokenOwner;
    private readonly Action<ServerLogLevel, string, string> _log;
    private Lists? _lists;
    private Task<ApiResponse<HostFriends>>? _pending;
    private double _next;
    private double _lastEarly = double.NegativeInfinity;
    private int _early;
    private bool _wasReady;
    private bool _toldMissing;
    private bool _failing;

    // tokenOwner = the owner the host token names, the owner until the lists say - xlinka
    public OwnerContacts(Func<Task<ApiResponse<HostFriends>>?> read, Action<ServerLogLevel, string, string> log, Func<string?>? tokenOwner = null)
    {
        _read = read;
        _log = log;
        _tokenOwner = tokenOwner ?? (() => null);
    }

    public bool IsReady => Volatile.Read(ref _lists) != null;
    public string? SelfId => Volatile.Read(ref _lists)?.Self ?? _tokenOwner();
    public bool IsFriend(string userId) => userId != null && Volatile.Read(ref _lists) is { } lists && lists.Friends.Contains(userId);
    public bool IsBlocked(string userId) => userId != null && Volatile.Read(ref _lists) is { } lists && lists.Blocked.Contains(userId);

    // network thread - xlinka
    public void RefusedUnknown(string userId) => Interlocked.Exchange(ref _early, 1);

    // main thread, every frame. keyReady = the host token holds right now - xlinka
    public void Tick(double now, bool keyReady)
    {
        if (_pending != null)
        {
            if (!_pending.IsCompleted)
                return;
            var done = _pending;
            _pending = null;
            Took(done.IsCompletedSuccessfully ? done.Result : null);
        }
        bool signedIn = keyReady && !_wasReady;
        _wasReady = keyReady;
        if (!keyReady)
            return;
        bool early = Volatile.Read(ref _early) == 1 && now - _lastEarly >= EarlyGap;
        if (!signedIn && !early && now < _next)
            return;
        if (early)
        {
            _lastEarly = now;
            Interlocked.Exchange(ref _early, 0);
        }
        _next = now + Every;
        try
        {
            _pending = _read();
        }
        catch (Exception)
        {
            _pending = null;
            Took(null);
        }
    }

    private void Took(ApiResponse<HostFriends>? answer)
    {
        if (answer is { Success: true, Data: { } data } && !string.IsNullOrEmpty(data.SelfId))
        {
            bool first = _lists == null;
            Volatile.Write(ref _lists, new Lists(new HashSet<string>(data.Friends ?? new(), StringComparer.Ordinal),
                new HashSet<string>(data.Blocked ?? new(), StringComparer.Ordinal), data.SelfId));
            if (first || _failing)
                _log(ServerLogLevel.Info, LogCategories.Key, $"owner's friends list read, {data.Friends?.Count ?? 0} friend(s) for Friends worlds");
            _failing = false;
            return;
        }
        string why = answer == null ? "no answer" : $"{(int)answer.Status}";
        _failing = true;
        if (_lists == null)
        {
            if (!_toldMissing)
                _log(ServerLogLevel.Warn, LogCategories.Key, $"couldn't read the owner's friends list ({why}), Friends worlds turn everyone away until it loads");
            _toldMissing = true;
        }
        else
            _log(ServerLogLevel.Debug, LogCategories.Key, $"couldn't read the owner's friends list again ({why}), keeping the last one");
    }
}
