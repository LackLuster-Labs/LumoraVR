// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// a manual locomotion change overrides flight control until the next flight starts - xlinka
public sealed class AvatarFlightSwitch
{
    private LocomotionController? _controller;
    private LocomotionModule? _before, _fly;
    private bool _theirs;

    public bool Holding => _fly != null && !_theirs;

    public void Hold(bool flying, UserRoot? root)
    {
        if (!flying || root == null || root.IsDestroyed)
        {
            LetGo();
            return;
        }
        var controller = root.Slot.GetComponent<LocomotionController>();
        if (controller == null || controller.IsDestroyed)
        {
            LetGo();
            return;
        }
        if (_theirs)
            return;
        if (_fly != null)
        {
            if (!ReferenceEquals(controller.ActiveModule, _fly))
                _theirs = true;
            return;
        }
        var fly = OwnFly(controller);
        if (fly == null || !controller.IsModuleUsable(fly))
            return;
        _controller = controller;
        _before = controller.ActiveModule;
        _fly = fly;
        if (!ReferenceEquals(_before, fly))
            controller.ActivateModule(fly);
    }

    public void LetGo()
    {
        var controller = _controller;
        if (_fly != null && !_theirs && controller is { IsDestroyed: false } && ReferenceEquals(controller.ActiveModule, _fly)
            && _before is { IsDestroyed: false } before && !ReferenceEquals(before, _fly) && controller.IsModuleUsable(before))
            controller.ActivateModule(before);
        _controller = null;
        _before = _fly = null;
        _theirs = false;
    }

    // the wearer's own fly, carried on the body, not one a world installed
    private static LocomotionModule? OwnFly(LocomotionController controller)
    {
        foreach (var module in controller.Modules)
            if (module is PhysicalLocomotion { IsDestroyed: false, IsInstalled: false } walk && walk.Fly.Value)
                return walk;
        return null;
    }
}
