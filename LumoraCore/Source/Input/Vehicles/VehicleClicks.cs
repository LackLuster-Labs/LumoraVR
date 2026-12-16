// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Input.Vehicles;

// the fire button is also the click button. a press that hit something to click or pick up is ignored until it
// comes up, one that hit nothing goes to the vehicle. the hands only know what a press hit after they handled
// it, so a button waits one pass for the answer - xlinka
internal sealed class VehicleClicks
{
    // a released trigger can rest a bit above 0
    private const float LetGo = 0.1f;

    private enum Press
    {
        // just pressed, the hands havent answered yet
        Asking,
        Ours,
        Theirs,
        // released before the answer came, still has to fire once
        Late,
    }

    private readonly record struct Shared(ControlRef Control, Chirality Side, bool Grip);

    private readonly InputInterface _input;
    private readonly InputBindingMap _map;
    private readonly VehicleSetup _setup;
    private readonly List<Shared> _shared = new();
    private readonly HashSet<ControlRef> _down = new();
    private readonly Dictionary<ControlRef, Press> _presses = new();
    private int _version = -1;

    internal VehicleClicks(InputInterface input, InputBindingMap map, VehicleSetup setup)
    {
        _input = input;
        _map = map;
        _setup = setup;
    }

    // has to run before the actions are read
    internal void Step()
    {
        if (_version != _setup.Version)
            Collect();
        for (int i = 0; i < _shared.Count; i++)
        {
            var shared = _shared[i];
            var source = _map.Resolve(shared.Control);
            bool down = source is { IsAvailable: true } && source.ReadDigital(shared.Control);
            bool was = _down.Contains(shared.Control);
            if (down && !was)
            {
                _down.Add(shared.Control);
                _presses[shared.Control] = Press.Asking;
                continue;
            }
            if (!down && was)
                _down.Remove(shared.Control);
            if (!_presses.TryGetValue(shared.Control, out var press))
                continue;
            if (press == Press.Asking)
            {
                bool theirs = WasTaken(shared.Side, shared.Grip);
                _presses[shared.Control] = theirs ? Press.Theirs : down ? Press.Ours : Press.Late;
            }
            // a trigger that clicked is ignored until its fully released, or easing off would count as gas
            else if (!down && (press != Press.Theirs || source == null || InputControlCatalog.IsGrip(shared.Control) || source.ReadAnalog(shared.Control) <= LetGo))
                _presses.Remove(shared.Control);
        }
    }

    // nothing is cast again here, all three already know what the press was on
    private bool WasTaken(Chirality side, bool grip)
        => _input.IsUserspaceLaserActive(side) || CanvasTouchSource.FingerIsOn(side) || _map.HandTookPress(side, grip);

    // our controls that also click or grab, on desktop those are the right hand's
    private void Collect()
    {
        _version = _setup.Version;
        _shared.Clear();
        foreach (var set in _setup.Sets)
        {
            foreach (var action in set.Actions)
            {
                foreach (var binding in action.Bindings)
                {
                    var control = _map.PhysicalControl(binding.Control);
                    if (_shared.Exists(shared => shared.Control == control))
                        continue;
                    foreach (var hand in new[] { _map.Right, _map.Left })
                    {
                        bool clicks = Uses(hand.Primary, control), grabs = Uses(hand.Grab, control);
                        if (!clicks && !grabs)
                            continue;
                        _shared.Add(new Shared(control, hand.Side, grabs && !clicks));
                        break;
                    }
                }
            }
        }
        foreach (var control in new List<ControlRef>(_presses.Keys))
        {
            if (!_shared.Exists(shared => shared.Control == control))
                _presses.Remove(control);
        }
    }

    private bool Uses(InputAction action, in ControlRef control)
    {
        foreach (var binding in action.Bindings)
        {
            if (_map.PhysicalControl(binding.Control) == control)
                return true;
        }
        return false;
    }

    // false = the action cant read this control this pass
    internal bool Lets(InputAction action, in ControlRef control)
    {
        if (_presses.Count == 0 || !_presses.TryGetValue(_map.PhysicalControl(control), out var press))
            return true;
        switch (press)
        {
            case Press.Theirs:
                return false;
            case Press.Asking:
                // analog actions keep reading while the answer is out, half a trigger was already gas before the click
                return action is not DigitalAction;
            case Press.Late:
                (action as DigitalAction)?.PressOnce();
                return false;
            default:
                return true;
        }
    }
}
