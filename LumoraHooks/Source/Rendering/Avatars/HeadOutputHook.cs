// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(HeadOutput))]
public class HeadOutputHook : ComponentHook<HeadOutput>
{
    private Camera3D _camera = null!;
    private bool _isInitialized = false;
    private bool _loggedMissingUserRoot = false;

    public override void Initialize()
    {
        base.Initialize();

        TryInitializeCamera();
    }

    public override void ApplyChanges()
    {
        if (!_isInitialized)
        {
            TryInitializeCamera();
        }

        if (!_isInitialized || _camera == null || !GodotObject.IsInstanceValid(_camera))
            return;

        var userRoot = Owner.Slot.GetComponent<UserRoot>();
        if (userRoot?.ActiveUser != Owner.World.LocalUser)
            return;

        // bootstrap HeadOutput owns the active desktop/XR cameras, stop this legacy head camera nicking the viewport
        // on mode switches
        if (_camera.Current)
            _camera.Current = false;
    }

    private void TryInitializeCamera()
    {
        if (_isInitialized)
            return;

        var userRoot = Owner.Slot.GetComponent<UserRoot>();
        if (userRoot == null)
        {
            if (!_loggedMissingUserRoot)
            {
                LumoraLogger.Warn($"HeadOutputHook: No UserRoot found on slot '{Owner.Slot.SlotName.Value}'");
                _loggedMissingUserRoot = true;
            }
            return;
        }

        if (userRoot.ActiveUser != Owner.World.LocalUser)
            return;

        _camera = new Camera3D
        {
            Name = "UserCamera",
            Current = false,
            Fov = 90f,
            Near = 0.05f,
            Far = 1000f,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off
        };
        // never current, but if it were it isnt one of the two eyes so no eyes-only twin
        _camera.CullMask &= ~(uint)Helpers.RenderHelper.EYES_ONLY_LAYER;

        Node3D targetNode = attachedNode;
        if (userRoot.HeadSlot != null && userRoot.HeadSlot.Hook != null)
        {
            var headHook = userRoot.HeadSlot.Hook as SlotHook;
            if (headHook != null)
            {
                targetNode = headHook.RequestNode3D();
                LumoraLogger.Debug($"HeadOutputHook: Attaching camera to head slot");
            }
        }

        if (targetNode != null && GodotObject.IsInstanceValid(targetNode))
        {
            targetNode.AddChild(_camera);
            _isInitialized = true;
            LumoraLogger.Debug($"HeadOutputHook: Created camera for local user '{userRoot.ActiveUser.UserName.Value}'");
        }
        else
        {
            LumoraLogger.Error($"HeadOutputHook: Failed to find valid node to attach camera");
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld && _camera != null && GodotObject.IsInstanceValid(_camera))
        {
            _camera.QueueFree();
        }

        _camera = null!;
        _isInitialized = false;

        base.Destroy(destroyingWorld);
    }
}

