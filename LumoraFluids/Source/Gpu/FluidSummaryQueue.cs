// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Fluids;

// readback lands during godots frame draw outside the world update, copy bytes only and dont fucking touch the world here - xlinka
// FluidSpaceDriver takes them next update, at most three wait and a stopped world drops the oldest - xlinka
public sealed class FluidSummaryQueue
{
    private const int MaxWaiting = 3;

    private readonly object _lock = new();
    private readonly Queue<FluidSummaryView> _waiting = new();
    private readonly Stack<byte[]> _free = new();

    public int Dropped { get; private set; }

    public int Count
    {
        get
        {
            lock (_lock)
                return _waiting.Count;
        }
    }

    // callback side, copies and never keeps the binding's array
    public void Push(ReadOnlySpan<byte> data)
    {
        int length = Math.Min(data.Length, FluidLayout.SummaryBytes);
        lock (_lock)
        {
            if (_waiting.Count >= MaxWaiting)
            {
                var old = _waiting.Dequeue();
                if (old.Buffer != null)
                    _free.Push(old.Buffer);
                Dropped++;
            }
            var buffer = _free.Count > 0 ? _free.Pop() : new byte[FluidLayout.SummaryBytes];
            data[..length].CopyTo(buffer);
            _waiting.Enqueue(new FluidSummaryView(buffer, length));
        }
    }

    public bool TryTake(out FluidSummaryView view)
    {
        lock (_lock)
            return _waiting.TryDequeue(out view);
    }

    public void Return(FluidSummaryView view)
    {
        if (view.Buffer is not { Length: FluidLayout.SummaryBytes } buffer)
            return;
        lock (_lock)
            _free.Push(buffer);
    }

    public void Clear()
    {
        lock (_lock)
        {
            while (_waiting.TryDequeue(out var view))
            {
                if (view.Buffer != null)
                    _free.Push(view.Buffer);
            }
        }
    }
}
