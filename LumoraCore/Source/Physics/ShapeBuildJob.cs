// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Physics;

// release after the last collider reference and return unclaimed build tickets
// worker callbacks may race release so they only request main-thread apply - xlinka
public sealed class ShapeBuildJob
{
    private enum State { Queued, Running, Done, Dropped }

    private readonly object _gate = new();
    private readonly Func<ShapeBuildData?> _prepare;
    private readonly List<Action> _waiting = new();
    private State _state;
    private int _holders;
    private long _ticket;
    private bool _made;
    private object? _shape;
    private object? _extra;

    internal ShapeBuildJob(Func<ShapeBuildData?> prepare)
    {
        _prepare = prepare;
    }

    public bool IsDone
    {
        get { lock (_gate) return _state == State.Done; }
    }

    public bool IsDropped
    {
        get { lock (_gate) return _state == State.Dropped; }
    }

    public int Holders
    {
        get { lock (_gate) return _holders; }
    }

    // read once done
    public object? Extra
    {
        get { lock (_gate) return _extra; }
    }

    // any thread. ready runs on the worker once the shape is built, never after Release. false once dropped
    public bool Hold(Action ready)
    {
        lock (_gate)
        {
            if (_state == State.Dropped)
                return false;
            _holders++;
            if (_state != State.Done)
                _waiting.Add(ready);
            return true;
        }
    }

    public void Release(Action ready)
    {
        long free = 0;
        lock (_gate)
        {
            _waiting.Remove(ready);
            if (_holders == 0 || --_holders > 0 || _state == State.Dropped)
                return;
            if (_state == State.Done)
            {
                free = _ticket;
                _ticket = 0;
            }
            _state = State.Dropped;
            _shape = null;
        }
        if (free != 0)
            ShapeBuildQueue.FreeTicket(free);
    }

    // main thread, done only. the first caller turns the ticket into the engine shape with make, everyone after
    // shares that one. null when nothing collides or make refused it
    public object? Shape(Func<long, object?, object?> make)
    {
        long ticket;
        object? extra;
        lock (_gate)
        {
            if (_state != State.Done)
                return null;
            if (_made)
                return _shape;
            _made = true;
            ticket = _ticket;
            _ticket = 0;
            extra = _extra;
        }
        if (ticket == 0)
            return null;
        object? shape = null;
        try
        {
            shape = make(ticket, extra);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ShapeBuildJob: handing a built shape over threw: {ex.Message}");
        }
        lock (_gate)
        {
            if (_state == State.Done)
                _shape = shape;
        }
        return shape;
    }

    // worker. no backend any more still finishes the job, empty, so whoever waits hears back and builds the old way
    internal void Run(IShapeBuildBackend? backend)
    {
        lock (_gate)
        {
            if (_state != State.Queued)
                return;
            _state = State.Running;
        }

        ShapeBuildData? data = null;
        long ticket = 0;
        try
        {
            if (backend != null)
            {
                data = _prepare();
                if (data != null && !IsDropped)
                    ticket = ShapeBuildQueue.Produce(backend, data, () => IsDropped);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ShapeBuildJob: building a collider shape threw: {ex.Message}");
        }

        Action[]? notify = null;
        long free = 0;
        lock (_gate)
        {
            if (_state == State.Dropped)
            {
                free = ticket;
            }
            else
            {
                _state = State.Done;
                _ticket = ticket;
                _extra = data?.Extra;
                notify = _waiting.ToArray();
                _waiting.Clear();
            }
        }
        if (free != 0)
            ShapeBuildQueue.FreeTicket(free);
        if (notify == null)
            return;
        foreach (var ready in notify)
        {
            try
            {
                ready();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"ShapeBuildJob: a collider waiting on its shape threw: {ex.Message}");
            }
        }
    }
}
