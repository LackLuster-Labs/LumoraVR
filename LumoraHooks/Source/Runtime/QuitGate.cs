// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;
using System.Threading;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// a quit while a world or the shader files were still loading killed the game on its way out: a loading thread called
// into the engine after the engine had let go of the script side. threads go through here around their engine calls,
// once the game is quitting they get told no, and the quit waits for the ones already in, up to 10 s. the quit waits
// on main, so never hold this across a call that waits for main, a resource load off main does - xlinka
public static class QuitGate
{
    private const int WaitMs = 10_000;
    private static volatile bool _quitting;
    private static int _inside;

    public static bool Quitting => _quitting;

    // true = go ahead and Leave after, false = the game is quitting, stay out
    public static bool TryEnter()
    {
        // counted before the flag is read, so the quit either sees this thread inside or this thread sees the quit
        Interlocked.Increment(ref _inside);
        if (!_quitting)
            return true;
        Interlocked.Decrement(ref _inside);
        return false;
    }

    public static void Leave() => Interlocked.Decrement(ref _inside);

    public static void Shutdown()
    {
        _quitting = true;
        Interlocked.MemoryBarrier();
        long until = Stopwatch.GetTimestamp() + WaitMs * Stopwatch.Frequency / 1000;
        while (Volatile.Read(ref _inside) > 0)
        {
            if (Stopwatch.GetTimestamp() >= until)
            {
                LumoraLogger.Warn($"QuitGate: {Volatile.Read(ref _inside)} loading thread(s) still in the engine after {WaitMs / 1000} s of quitting, it goes anyway");
                return;
            }
            Thread.Sleep(1);
        }
    }
}
