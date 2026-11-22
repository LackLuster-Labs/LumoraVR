// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Physics;

// keep the previous shape until a build finishes, or no shape before the first; allow one build per collider
// apply completed work even if inputs changed, then build the latest request; share matching builds
// main thread only except callbacks, which request apply from the worker - xlinka
public sealed class ShapeBuildTrack
{
    private static readonly Dictionary<object, ShapeBuildJob> _sharing = new();

    private readonly Action _ready;
    private ShapeBuildJob? _job;
    private object? _jobWants;
    private object? _jobShare;
    private bool _shown;
    private object? _shownWants;

    // any thread, once a build this collider waits on is done. ask for an apply, nothing more
    public ShapeBuildTrack(Action ready)
    {
        _ready = ready;
    }

    public object? Shape { get; private set; }

    // what came back with Shape from the worker
    public object? Extra { get; private set; }

    public bool Building => _job != null;

    public bool Shows(object wants) => _shown && Equals(_shownWants, wants);

    internal static int Sharing => _sharing.Count;

    // every apply. capture runs here only when a build starts and returns what the worker runs, make turns a ticket into
    // the engine shape the first time anyone lands it. true when Shape changed
    public bool Update(object wants, object? share, Func<Func<ShapeBuildData?>> capture, Func<long, object?, object?> make)
    {
        // back to what's already up, the build for something else is for nothing
        if (_job != null && _shown && Equals(_shownWants, wants) && !Equals(_jobWants, wants))
        {
            DropJob();
            return false;
        }

        bool changed = false;
        if (_job != null && _job.IsDone)
            changed = Land(make);
        if (_shown && Equals(_shownWants, wants))
            return changed;
        if (_job != null)
            return changed;

        if (share != null && _sharing.TryGetValue(share, out var shared))
        {
            if (shared.Hold(_ready))
            {
                _job = shared;
                _jobWants = wants;
                _jobShare = null;
                if (shared.IsDone)
                    changed |= Land(make);
                return changed;
            }
            _sharing.Remove(share);
        }

        var prepare = capture();
        if (!NoteStart())
        {
            var made = prepare;
            prepare = () =>
            {
                var data = made();
                if (data != null)
                    data.Lasting = false;
                return data;
            };
        }
        _job = ShapeBuildQueue.Start(prepare, _ready);
        _jobWants = wants;
        _jobShare = share;
        if (share != null)
            _sharing[share] = _job;
        return changed;
    }

    // A COLLIDER THAT KEEPS CHANGING SKIPS THE SHAPE CACHE
    // a third build inside this long is a mesh rewritten as it goes or a size sweeping through, every shape a one off
    // nothing loads again. a world loading builds each collider once or twice and still keeps its files -xlinka
    private const double ChurnSeconds = 2.0;
    private long _startedBefore;
    private long _startedLast;

    private bool NoteStart()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        bool lasting = _startedBefore == 0 || now - _startedBefore > (long)(ChurnSeconds * System.Diagnostics.Stopwatch.Frequency);
        _startedBefore = _startedLast;
        _startedLast = now;
        return lasting;
    }

    public void Clear()
    {
        DropJob();
        Shape = null;
        Extra = null;
        _shown = false;
        _shownWants = null;
    }

    private bool Land(Func<long, object?, object?> make)
    {
        var job = _job!;
        Shape = job.Shape(make);
        Extra = job.Extra;
        _shownWants = _jobWants;
        _shown = true;
        DropJob();
        return true;
    }

    private void DropJob()
    {
        var job = _job;
        if (job == null)
            return;
        if (_jobShare != null && _sharing.TryGetValue(_jobShare, out var registered) && ReferenceEquals(registered, job))
            _sharing.Remove(_jobShare);
        _job = null;
        _jobWants = null;
        _jobShare = null;
        job.Release(_ready);
    }
}
