// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Server.Host;

// one save, polled by the host on the main thread. the backend moves it along from wherever its work finishes - xlinka
public sealed class SaveJob
{
    private volatile SaveState _state = SaveState.Saving;

    public string Where { get; set; } = string.Empty;
    public string? Problem { get; private set; }
    public double StartedAt { get; init; }
    public double SavedAt { get; private set; }
    public double SyncedAt { get; private set; }
    public bool Announced { get; set; }
    public bool SyncAnnounced { get; set; }

    public SaveState State => _state;

    public bool Done => _state is SaveState.Synced or SaveState.Failed;

    public void MarkSaved(double now, string where)
    {
        Where = where;
        SavedAt = now;
        if (_state == SaveState.Saving)
            _state = SaveState.Saved;
    }

    public void MarkSynced(double now)
    {
        if (SavedAt <= 0)
            SavedAt = now;
        SyncedAt = now;
        _state = SaveState.Synced;
    }

    public void Fail(string problem)
    {
        Problem = problem;
        _state = SaveState.Failed;
    }

    public static SaveJob Refused(double now, string problem)
    {
        var job = new SaveJob { StartedAt = now };
        job.Fail(problem);
        return job;
    }
}
