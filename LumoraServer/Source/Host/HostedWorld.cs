// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Server.Config;

namespace Lumora.Server.Host;

// one numbered place for a world. the number stays when the world restarts, commands go by it, never by the world -
// xlinka
public sealed class HostedWorld
{
    public int Number { get; init; }
    public WorldEntry Entry { get; set; } = new();
    // started from the console, not the config - xlinka
    public bool AdHoc { get; init; }

    public SlotState State { get; set; } = SlotState.Waiting;
    public IWorldHandle? Handle { get; set; }
    public string? Note { get; set; }

    public double StartAt { get; set; }
    public double OpenedAt { get; set; }
    public double RunningSince { get; set; }
    public DateTime? RunningSinceUtc { get; set; }
    public double NextAutosaveAt { get; set; }
    public double EmptySince { get; set; } = -1;
    public bool HadPeople { get; set; }

    // what happens once the save in hand is done - xlinka
    public bool ReopenAfterClose { get; set; }
    // closed because the owner may not host right now, it waits for the key instead of staying closed - xlinka
    public bool HoldForKey { get; set; }
    public SaveJob? PendingSave { get; set; }
    public SaveJob? LastSave { get; set; }
    public DateTime? LastSavedUtc { get; set; }
    public double CloseAskedAt { get; set; }

    public int RecentCrashes { get; set; }
    public double FirstCrashAt { get; set; }
    public int StartFailures { get; set; }

    public string Name => Entry.DisplayName;

    public bool IsUp => State is SlotState.Running or SlotState.Saving;

    // anything that is or will be running again by itself - xlinka
    public bool IsAlive => State != SlotState.Closed;
}
