// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script;

// what a flow had before a Delay, held as the things themselves while it waits, plus the host's own mark for the flow
// rides in a due timer's mark, a host resumes the flow with ScriptContextBase.Resume which hands the mark back
public sealed class ScriptCarry
{
    private readonly IReadOnlyList<ScriptCarried> _ports;
    private readonly object?[] _values;

    public object? Mark { get; }

    // the run the flow's Local Values live in, null for a graph with none
    internal ScriptRun? Run { get; }

    internal ScriptCarry(object? mark, IReadOnlyList<ScriptCarried> ports, object?[] values, ScriptRun? run = null)
    {
        Mark = mark;
        _ports = ports;
        _values = values;
        Run = run;
    }

    internal object? ValueFor(in ScriptCarried port)
    {
        for (int i = 0; i < _ports.Count && i < _values.Length; i++)
        {
            if (_ports[i].Key == port.Key && _ports[i].Type == port.Type)
                return _values[i];
        }
        return null;
    }
}
