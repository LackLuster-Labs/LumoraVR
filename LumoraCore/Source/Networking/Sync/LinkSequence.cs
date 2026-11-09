// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Sync;

public enum LinkSequenceVerdict
{
    Unsequenced,
    Apply,
    Duplicate,
    Gap
}

// FULL-WORLD batch moves the cursor. PARTIAL full batch carries 0 and mustnt
// or in-flight deltas for every other element read as duplicates and get binned -xlinka
public sealed class LinkSequenceState
{
    // 0 = nothing applied yet
    public ulong LastApplied;

    // authority, set when a peers delta stream gapped, its deltas get refused till it confirms it rebased on the
    // pushed full state
    public bool AwaitingResync;

    public int DuplicatesSinceLog;

    public bool LoggedDuplicate;

    public LinkSequenceVerdict Classify(ulong sequence)
    {
        if (sequence == 0)
            return LinkSequenceVerdict.Unsequenced;

        // nothing applied yet, first arrival sets the base. the join snapshot normally sets the cursor before any
        // delta
        // so this only covers a link starting mid-stream, refusing there would desync every join for nothing
        if (LastApplied == 0)
            return LinkSequenceVerdict.Apply;

        if (sequence <= LastApplied)
            return LinkSequenceVerdict.Duplicate;

        if (sequence == LastApplied + 1)
            return LinkSequenceVerdict.Apply;

        return LinkSequenceVerdict.Gap;
    }

    public ulong MissingBefore(ulong sequence)
        => sequence > LastApplied + 1 ? sequence - LastApplied - 1 : 0;

    public void Advance(ulong sequence)
    {
        if (sequence > LastApplied)
            LastApplied = sequence;
        LoggedDuplicate = false;
        DuplicatesSinceLog = 0;
    }

    public void AcceptFull(ulong tag)
    {
        if (tag > LastApplied)
            LastApplied = tag;
        AwaitingResync = false;
        LoggedDuplicate = false;
        DuplicatesSinceLog = 0;
    }

    // after a peer acks it restarted from full state, its own counter keeps running across the repair
    public void Rebase()
    {
        LastApplied = 0;
        AwaitingResync = false;
        LoggedDuplicate = false;
        DuplicatesSinceLog = 0;
    }
}

public class ElementResyncRequiredException : Exception
{
    public RefID TargetID { get; }

    public ElementResyncRequiredException(RefID targetID, string message)
        : base(message)
    {
        TargetID = targetID;
    }
}
