// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Assets.Interop.Unity;

// detect local flight from collider-toggle states in the compiled graph rather than names - xlinka
public sealed class UnityFlightStates
{
    private static readonly HashSet<int> ColliderClasses = new() { 64, 65, 135, 136 };

    // cache absent flight results too so each wearer does not repeat the graph search - xlinka
    private sealed class Answer { public UnityFlightStates? States; }
    private static readonly ConditionalWeakTable<UnityAnimatorGraph, Answer> Answers = new();

    public int Layer { get; private init; } = -1;
    private bool[] _flying = Array.Empty<bool>();
    private readonly HashSet<string> _platforms = new(StringComparer.Ordinal);

    // the platforms' object paths, as clip paths name them
    public IReadOnlyCollection<string> Platforms => _platforms;

    public bool Flying(UnityAnimatorRuntime runtime)
    {
        if (Layer < 0 || Layer >= runtime.Layers.Length)
            return false;
        int state = runtime.Layers[Layer].Current;
        return state >= 0 && state < _flying.Length && _flying[state];
    }

    public static UnityFlightStates? Of(UnityAnimatorGraph graph)
        => Answers.GetValue(graph, static g => new Answer { States = Find(g) }).States;

    public static UnityFlightStates? Find(UnityAnimatorGraph graph)
    {
        if (!graph.ParameterIndex.TryGetValue("IsLocal", out int isLocal))
            return null;
        var search = new Search(graph);
        if (search.Switches.Count == 0)
            return null;
        for (int layer = 0; layer < graph.Layers.Count; layer++)
        {
            int root = graph.Layers[layer].Machine;
            if (root < 0 || root >= graph.Machines.Count)
                continue;
            foreach (int local in search.LocalMachines(root, isLocal))
                if (search.Read(layer, local) is { } found)
                    return found;
        }
        return null;
    }

    // scan each clip once for all switches rather than walking it again per switch - xlinka
    private sealed class Search
    {
        private readonly UnityAnimatorGraph _graph;
        public readonly List<int> Switches = new();
        private readonly int[] _switchOf;
        private readonly List<int>?[] _statesOf;
        private readonly bool[]?[] _clipOn;
        private readonly bool[] _none;

        public Search(UnityAnimatorGraph graph)
        {
            _graph = graph;
            _switchOf = new int[graph.Bindings.Count];
            for (int b = 0; b < graph.Bindings.Count; b++)
            {
                var key = graph.Bindings[b].Key;
                if (ColliderClasses.Contains(key.ClassId) && key.Attribute == "m_Enabled")
                {
                    _switchOf[b] = Switches.Count;
                    Switches.Add(b);
                }
                else
                    _switchOf[b] = -1;
            }
            _none = new bool[Switches.Count];
            _clipOn = new bool[]?[graph.Clips.Count];
            _statesOf = new List<int>?[graph.Machines.Count];
            if (Switches.Count == 0)
                return;
            for (int s = 0; s < graph.States.Count; s++)
                if (graph.States[s].Machine is var machine && machine >= 0 && machine < _statesOf.Length)
                    (_statesOf[machine] ??= new List<int>()).Add(s);
        }

        // machines the root machine goes into only on the wearer's own machine, straight on IsLocal or through a
        // state of the root that only IsLocal leads to. newer controllers wait, load on IsLocal, then go in -xlinka
        public List<int> LocalMachines(int root, int isLocal)
        {
            var found = new List<int>();
            bool OnLocal(UnityAnimatorGraph.Transition t) => Array.Exists(t.Conditions, c => c.Parameter == isLocal && c.Mode == 1);
            void Look(int[] transitions, bool gate)
            {
                foreach (int id in transitions)
                {
                    var t = _graph.Transitions[id];
                    if (t.DestinationMachine < 0 || t.DestinationMachine == root || found.Contains(t.DestinationMachine))
                        continue;
                    if (gate ? !Array.Exists(t.Conditions, c => c.Parameter == isLocal && c.Mode == 2) : OnLocal(t))
                        found.Add(t.DestinationMachine);
                }
            }
            var states = _statesOf[root];
            Look(_graph.Machines[root].Entry, false);
            if (states != null)
                foreach (int s in states)
                    Look(_graph.States[s].Transitions, false);
            if (states == null)
                return found;
            foreach (int gate in states)
            {
                if (gate == _graph.Machines[root].DefaultState)
                    continue;
                bool any = false, onlyLocal = true;
                void Into(int[] transitions)
                {
                    foreach (int id in transitions)
                    {
                        var t = _graph.Transitions[id];
                        if (t.DestinationMachine >= 0 || t.Destination != gate)
                            continue;
                        any = true;
                        onlyLocal &= OnLocal(t);
                    }
                }
                Into(_graph.Machines[root].Entry);
                foreach (int s in states)
                    if (s != gate)
                        Into(_graph.States[s].Transitions);
                if (any && onlyLocal)
                    Look(_graph.States[gate].Transitions, true);
            }
            return found;
        }

        public UnityFlightStates? Read(int layer, int local)
        {
            var graph = _graph;
            int count = Switches.Count;
            var on = new bool[]?[graph.States.Count];
            for (int s = 0; s < graph.States.Count; s++)
                if (Under(graph.States[s].Machine, local))
                    on[s] = Holds(graph.States[s].Motion, 0);
            int rest = graph.Machines[local].DefaultState;
            var resting = rest >= 0 ? Holds(graph.States[rest].Motion, 0) : _none;
            var platform = new bool[count];
            bool any = false;
            for (int k = 0; k < count; k++)
            {
                if (resting[k])
                    continue;
                for (int s = 0; s < on.Length; s++)
                    if (on[s] is { } held && held[k])
                    {
                        platform[k] = any = true;
                        break;
                    }
            }
            if (!any)
                return null;
            var result = new UnityFlightStates { Layer = layer, _flying = new bool[graph.States.Count] };
            for (int k = 0; k < count; k++)
                if (platform[k])
                    result._platforms.Add(graph.Bindings[Switches[k]].Key.Path);
            for (int s = 0; s < on.Length; s++)
                if (on[s] is { } held)
                    for (int k = 0; k < count && !result._flying[s]; k++)
                        result._flying[s] = platform[k] && held[k];
            return result;
        }

        private bool Under(int machine, int local)
        {
            for (int depth = 0; machine >= 0 && depth < 64; depth++)
            {
                if (machine == local)
                    return true;
                machine = _graph.Machines[machine].Parent;
            }
            return false;
        }

        // the switches the motion, or any clip under it, holds on at some key
        private bool[] Holds(int motion, int depth)
        {
            if (motion < 0 || depth > 32)
                return _none;
            if (_graph.IsClip(motion))
                return _clipOn[motion] ??= ClipHolds(_graph.Clips[motion]);
            bool[]? merged = null;
            bool own = false;
            foreach (int child in _graph.TreeOf(motion).Children)
            {
                var held = Holds(child, depth + 1);
                if (ReferenceEquals(held, _none) || ReferenceEquals(held, merged))
                    continue;
                if (merged == null)
                {
                    merged = held;
                    continue;
                }
                // a clips answer is kept for the next state asking, so it gets copied before anything ors into it -xlinka
                if (!own)
                {
                    merged = (bool[])merged.Clone();
                    own = true;
                }
                for (int k = 0; k < merged.Length; k++)
                    merged[k] |= held[k];
            }
            return merged ?? _none;
        }

        private bool[] ClipHolds(UnityAnimatorGraph.Clip clip)
        {
            bool[]? held = null;
            foreach (var track in clip.Tracks)
            {
                int k = track.Binding >= 0 && track.Binding < _switchOf.Length ? _switchOf[track.Binding] : -1;
                if (k < 0 || held != null && held[k] || !Array.Exists(track.Values, v => v >= 0.5f))
                    continue;
                (held ??= new bool[_none.Length])[k] = true;
            }
            return held ?? _none;
        }
    }
}
