// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public abstract class ImplementableComponent : ImplementableComponent<IHook>
{
}

public abstract class ImplementableComponent<C> : Component, IImplementable<C> where C : class, IHook
{
    public C Hook { get; private set; } = null!;

    IHook IImplementable.Hook => Hook;

    // hook init is after Initialize(), not here
    protected ImplementableComponent()
    {
    }

    private void InitializeHook()
    {
        Hook = InstantiateHook();
        Hook?.AssignOwner(this);
    }

    protected virtual C InstantiateHook()
    {
        if (World == null)
        {
            Logging.Logger.Warn($"ImplementableComponent.InstantiateHook: World is NULL for {GetType().Name}!");
            return null!;
        }

        Type componentType = GetType();
        Type hookType = World.HookTypes.GetHookType(componentType);

        if (hookType == null)
        {
            if (!World.HookTypes.LeftOut(componentType))
                Logging.Logger.Warn($"ImplementableComponent.InstantiateHook: No hook registered for {componentType.FullName}!");
            return null!;
        }

        var hook = (C)Activator.CreateInstance(hookType)!;
        return hook!;
    }

    // hook exists from OnAwake but only gets Initialize() at OnStart. a component attached mid-update like a menu
    // build or
    // text renderer spawn hits ProcessHookUpdates before its startup runs so ApplyChanges has to wait till then -xlinka
    private bool _hookReady;

    public int ApplyRequests { get; private set; }

    internal void RunApplyChanges()
    {
        ApplyRequests++;
        if (Hook != null && _hookReady && World != null)
        {
            World.UpdateManager?.RegisterHookUpdate(this);
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();

        InitializeHook();
    }

    public override void OnStart()
    {
        base.OnStart();
        try
        {
            if (Hook != null)
            {
                // the slots platform node might still be queued in a load scope and a component hook needs it in Initialize
                Slot?.EnsureHookCreated();
                Hook.Initialize();
                _hookReady = true;
                // flush state written before startup into the hook
                World?.UpdateManager?.RegisterHookUpdate(this);
            }
            else if (World == null || !World.HookTypes.LeftOut(GetType()))
            {
                Logging.Logger.Warn($"ImplementableComponent.OnStart: Hook is NULL for {GetType().Name}!");
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Exception initializing hook for {GetType().Name}: {ex}");
            throw;
        }
    }

    // queued for the next drain, a hook firing mid-decode reads half decoded sync state and goes to shit -xlinka
    public override void OnChanges()
    {
        base.OnChanges();
        RunApplyChanges();
    }

    public override void OnDestroy()
    {
        DisposeHook();
        base.OnDestroy();
    }

    private void DisposeHook()
    {
        if (Hook != null)
        {
            _hookReady = false;
            Hook.Destroy(World?.IsDisposed ?? false);
            Hook.RemoveOwner();
            Hook = null!;
        }
    }
}
