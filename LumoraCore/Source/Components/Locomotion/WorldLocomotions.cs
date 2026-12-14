// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion")]
public sealed class WorldLocomotions : Component
{
    public readonly SyncRef<Slot> Modules = new();

    public readonly SyncRef<LocomotionModule> Default = new();

    public readonly Sync<bool> KeepPreferred = new();

    private LocomotionController? _installedOn;
    private Slot? _copy;

    public override void OnInit()
    {
        base.OnInit();
        KeepPreferred.Value = true;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var templates = Modules.Target;
        if (templates == null || templates.IsDestroyed)
        {
            Withdraw();
            return;
        }
        var controller = World?.LocalUser?.Root?.Slot?.GetComponent<LocomotionController>();
        // runs after the controller picks its own default so the world's default wins
        if (controller == null || controller.IsDestroyed || controller.UserRoot == null || controller.ActiveModule == null)
            return;
        if (ReferenceEquals(controller, _installedOn) && _copy is { IsDestroyed: false })
            return;

        Withdraw();
        _copy = controller.InstallCopy(templates, clearExisting: false);
        _installedOn = controller;
        if (_copy != null)
            PutOnDefault(controller, templates, _copy);
    }

    public override void OnDestroy()
    {
        Withdraw();
        base.OnDestroy();
    }

    private void Withdraw()
    {
        var copy = _copy;
        _copy = null;
        _installedOn = null;
        if (copy == null || copy.IsDestroyed)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            copy.Destroy();
    }

    private void PutOnDefault(LocomotionController controller, Slot templates, Slot copy)
    {
        var wanted = Default.Target;
        if (wanted == null || wanted.IsDestroyed)
            return;
        if (KeepPreferred.Value && !string.IsNullOrEmpty(EngineSettings.PreferredLocomotion))
        {
            foreach (var module in controller.Modules)
            {
                if (string.Equals(module.DisplayName, EngineSettings.PreferredLocomotion, System.StringComparison.OrdinalIgnoreCase)
                    && controller.IsModuleUsable(module))
                    return;
            }
        }
        var originals = templates.GetComponentsInChildren<LocomotionModule>();
        var copies = copy.GetComponentsInChildren<LocomotionModule>();
        int index = -1;
        int at = 0;
        foreach (var module in originals)
        {
            if (ReferenceEquals(module, wanted))
            {
                index = at;
                break;
            }
            at++;
        }
        at = 0;
        foreach (var module in copies)
        {
            if (at++ != index)
                continue;
            if (controller.IsModuleUsable(module))
            {
                using (World?.DataModelPermissions?.EnterSystemBypass())
                    controller.ActivateModule(module);
            }
            return;
        }
    }
}
