// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Input.Actions;

public sealed class InputActionSet
{
    // first half of every action path and persistence key
    public string Name { get; }

    public string Label { get; }

    // higher wins, a control it holds or takes reads untouched in every set below it
    public int Priority { get; }

    public Chirality Side { get; }

    // while asserting it takes the controls its own actions are bound to from every lower set, nothing else
    // a whole lower set going dark would stop the body dead every time a menu opens -xlinka
    public bool BlocksLower { get; }

    // whole devices it takes from every lower set while asserting
    public IReadOnlyList<InputDeviceKind> TakesDevices { get; }

    // sits over the menu for its other controls but a key that types still goes to the open dash's search
    public bool TypingKeysYieldToMenu { get; internal set; }

    public bool Enabled { get; set; } = true;

    // recomputed by the evaluator before every pass
    public bool GateOpen { get; internal set; } = true;

    // set by the owner while its feature is on screen, drives BlocksLower
    public bool Asserting { get; set; }

    public bool IsLive => Enabled && GateOpen;

    private readonly List<InputAction> _actions = new();
    public IReadOnlyList<InputAction> Actions => _actions;

    public InputActionSet(string name, string label, int priority, Chirality side, bool blocksLower, params InputDeviceKind[] takesDevices)
    {
        Name = name;
        Label = label;
        Priority = priority;
        Side = side;
        BlocksLower = blocksLower;
        TakesDevices = takesDevices ?? System.Array.Empty<InputDeviceKind>();
    }

    public T Add<T>(T action) where T : InputAction
    {
        action.Set = this;
        _actions.Add(action);
        return action;
    }

    public InputAction? Find(string name)
    {
        foreach (var action in _actions)
        {
            if (action.Name == name)
                return action;
        }
        return null;
    }

    // analog overlaps are fine on purpose, the wheel means different things by whats held, only digital collisions count
    public List<InputAction> FindConflicts(InputAction action, in ControlRef control)
    {
        var conflicts = new List<InputAction>();
        if (action.Kind != InputActionKind.Digital)
            return conflicts;

        foreach (var other in _actions)
        {
            if (ReferenceEquals(other, action) || other.Kind != InputActionKind.Digital)
                continue;
            foreach (var binding in other.Bindings)
            {
                if (binding.Control == control)
                {
                    conflicts.Add(other);
                    break;
                }
            }
        }
        return conflicts;
    }

    public override string ToString() => $"{Name} (priority {Priority}, live {IsLive})";
}
