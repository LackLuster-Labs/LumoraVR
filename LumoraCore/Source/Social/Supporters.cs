// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Social;

// memory only. a failed fetch keeps the last good list, offline or a missing route reads as nobody
public static class Supporters
{
    private const long FreshMs = 10 * 60 * 1000;
    private const long RetryMs = 30 * 1000;

    private static readonly IReadOnlyList<SupporterInfo> Nobody = Array.Empty<SupporterInfo>();
    private static readonly object Gate = new();

    private static IReadOnlyList<SupporterInfo>? _list;
    private static long _fetchedAt;
    private static long? _failedAt;
    private static Task<IReadOnlyList<SupporterInfo>>? _inFlight;

    public static IReadOnlyList<SupporterInfo>? Cached
    {
        get
        {
            lock (Gate)
                return _list;
        }
    }

    public static Task<IReadOnlyList<SupporterInfo>> GetAsync()
    {
        lock (Gate)
        {
            if (_inFlight != null)
                return _inFlight;
            long now = Environment.TickCount64;
            if (_list != null && now - _fetchedAt < FreshMs)
                return Task.FromResult(_list);
            if (_failedAt is { } failed && now - failed < RetryMs)
                return Task.FromResult(_list ?? Nobody);
            // on the pool so the finally below cant clear the slot before its even been set
            _inFlight = Task.Run(FetchAsync);
            return _inFlight;
        }
    }

    private static async Task<IReadOnlyList<SupporterInfo>> FetchAsync()
    {
        List<SupporterInfo>? got = null;
        try
        {
            var client = Engine.Current?.CDNClient;
            if (client != null)
            {
                var response = await client.GetSupporters().ConfigureAwait(false);
                if (response.Success && response.Data != null)
                {
                    got = new List<SupporterInfo>(response.Data.Count);
                    foreach (var entry in response.Data)
                    {
                        if (entry != null)
                            got.Add(entry);
                    }
                }
            }
        }
        catch (Exception)
        {
            got = null;
        }

        lock (Gate)
        {
            _inFlight = null;
            long now = Environment.TickCount64;
            if (got != null)
            {
                _list = got.AsReadOnly();
                _fetchedAt = now;
                _failedAt = null;
            }
            else
            {
                _failedAt = now;
            }
            return _list ?? Nobody;
        }
    }
}
