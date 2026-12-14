// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace Lumora.Core.Assets;

// unload in frame-budgeted slices
// off-thread frees otherwise accumulate and stall the next renderer call - xlinka
internal static class AssetUnloads
{
    internal const double BudgetMs = 1.5;

    private static readonly ConcurrentQueue<LoadableAsset> _queue = new();
    private static int _pumped;

    internal static int Pending => _queue.Count;

    // nothing pumps before the engine runs its first frame, unloads stay inline till then
    internal static bool Pumped => Volatile.Read(ref _pumped) != 0;

    internal static void Enqueue(LoadableAsset asset) => _queue.Enqueue(asset);

    // at least one a frame so a backlog always moves, then what fits the budget
    internal static int Pump(double budgetMs = BudgetMs)
    {
        Volatile.Write(ref _pumped, 1);
        if (_queue.IsEmpty)
            return 0;
        long started = Stopwatch.GetTimestamp();
        long budget = (long)(budgetMs * Stopwatch.Frequency / 1000.0);
        int done = 0;
        while (_queue.TryDequeue(out var asset))
        {
            asset.FinishUnload();
            done++;
            if (Stopwatch.GetTimestamp() - started >= budget)
                break;
        }
        return done;
    }

    // shutdown, everything left goes now and later unloads run inline again
    internal static void Drain()
    {
        while (_queue.TryDequeue(out var asset))
            asset.FinishUnload();
        Volatile.Write(ref _pumped, 0);
    }
}
