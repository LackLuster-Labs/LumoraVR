// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Nexus.Cloud.Cdn;

// lower goes first. lookups are the tiny lists and sidecars every load needs before anything, first look is what
// gets a thing on screen at all, refine and final are better copies of something already showing
public enum ContentUrgency
{
    Lookup = 0,
    FirstLook = 1,
    Refine = 2,
    Final = 3,
}

// read every time a turn goes out so a queued download moves up when its object gets nearer, lower first
public interface IContentRank
{
    double Rank { get; }
}

// AsyncLocal preserves download priority through nested asynchronous work and Task.Run. - xlinka
public readonly struct ContentAsk
{
    private static readonly AsyncLocal<ContentAsk?> _current = new();

    public ContentUrgency Urgency { get; }
    public IContentRank? Rank { get; }

    // bytes, 0 when nobody knows
    public long Size { get; }

    public ContentAsk(ContentUrgency urgency, IContentRank? rank, long size = 0)
    {
        Urgency = urgency;
        Rank = rank;
        Size = size;
    }

    public static ContentAsk Current => _current.Value ?? new ContentAsk(ContentUrgency.FirstLook, null);

    // keeps the rank already in scope unless given one
    public static Scope Use(ContentUrgency urgency, IContentRank? rank = null, long size = 0)
    {
        var was = _current.Value;
        _current.Value = new ContentAsk(urgency, rank ?? was?.Rank, size);
        return new Scope(was);
    }

    public readonly struct Scope : IDisposable
    {
        private readonly ContentAsk? _was;
        internal Scope(ContentAsk? was) => _was = was;
        public void Dispose() => _current.Value = _was;
    }
}
