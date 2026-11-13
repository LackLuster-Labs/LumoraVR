// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

public sealed class FlowShape
{
    public FlowShapeKind Kind { get; }
    public int Input { get; }
    public int[] Exits { get; }
    public int Output { get; }
    public int Item { get; }
    public EachSource Source { get; }
    public int[] Query { get; }
    public int Reverse { get; init; } = -1;
    public int Start { get; init; } = -1;
    public int End { get; init; } = -1;
    public int Step { get; init; } = -1;
    public string? Enter { get; init; }
    public string? Leave { get; init; }
    public string? Helper { get; init; }
    public bool PreviousFirst { get; init; }
    public int Speed { get; init; } = -1;
    public float SpeedScale { get; init; } = 1f;
    public int Stages { get; init; } = 1;
    public int Target { get; init; } = -1;
    // drive's on input, the field is released while it's false
    public int Switch { get; init; } = -1;
    public int Heard { get; init; } = -1;
    public int HeardCount { get; init; } = -1;
    // per flow input in order, the exits flow from it can leave by. null = one input, every exit
    public int[][]? EntryExits { get; init; }

    // one bool every machine shares, kept by the host with the object, instead of this machine's alone
    public bool Shared { get; init; }

    // one arrival per frame by the world clock instead of one every so many seconds
    public bool PerFrame { get; init; }

    public bool InFrames { get; init; }

    // a sequence whose next step waits for the last one's Delays and awaits
    public bool Waits { get; init; }

    // a loop's bool setting saying whether its turns wait for what they start, -1 for a loop without one. off for a card
    // saved before it existed, so its turns still run back to back
    public int WaitInput { get; internal set; } = -1;

    // a Stopwatch's bool setting saying every machine shares it, -1 for none. off = this machine's own
    public int ShareInput { get; internal set; } = -1;

    public bool Random { get; init; }

    internal FlowShape(FlowShapeKind kind, int input, int[] exits, int output, int item = -1, EachSource source = default,
        int[]? query = null)
    {
        Kind = kind;
        Input = input;
        Exits = exits;
        Output = output;
        Item = item;
        Source = source;
        Query = query ?? Array.Empty<int>();
    }
}
