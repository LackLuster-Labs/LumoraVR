// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// lumora:rt function indices a module imports, -1 when not needed. Failed is a global not a function, every action call
// sets it and it is read right after
internal readonly record struct RuntimeImports(int Timer, int Now, int EachCount, int EachItem, int EachQuery, int Live = -1, int Word = -1,
    int CallOpen = -1, int CallEnd = -1, int Argument = -1, int Failed = -1, int FlagGet = -1, int FlagSet = -1, int TimerFrames = -1,
    int RandomBelow = -1, int LoopOpen = -1, int LoopTurn = -1, int LoopPark = -1, int LoopClose = -1, int LoopInt = -1, int LoopOf = -1,
    int LoopParent = -1, int Ambient = -1, int WatchDo = -1, int WatchTime = -1, int WatchRunning = -1)
{
    public static readonly RuntimeImports None = new(-1, -1, -1, -1, -1);
}
