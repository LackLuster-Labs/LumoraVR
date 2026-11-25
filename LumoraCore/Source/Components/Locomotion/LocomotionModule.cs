// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion")]
public abstract class LocomotionModule : Component
{
    protected LocomotionController Owner { get; private set; } = null!;

    public bool IsActive => Owner != null && Owner.ActiveModule == this;

    // InputBlocked = module does nothing. excludes a focused text field (keyboard only), context menu (one stick)
    // MovementBlocked = a seat. translation off, turn still serviced, blink still aims -xlinka
    protected bool InputBlocked
    {
        get
        {
            var state = Owner?.InputState;
            return (state?.FreeCamActive ?? false) || (state?.DesktopInputSuppressed ?? false);
        }
    }

    protected bool MovementBlocked => InputBlocked || (Owner?.InputState?.MovementSuppressed ?? false);

    public virtual bool CanActivate() => true;

    // menu name = Label, else the slot name when installed, else StockName
    public readonly Sync<string> Label = new();
    public string DisplayName => !string.IsNullOrEmpty(Label.Value) ? Label.Value!
        : IsInstalled && !string.IsNullOrEmpty(Slot?.Name.Value) ? Slot!.Name.Value! : StockName;
    protected virtual string StockName => GetType().Name;

    // installed from a locomotion set not one of the users own, sits on its own slot
    public bool IsInstalled => Slot != null && Slot.GetComponent<UserRoot>() == null;

    public virtual LocomotionKind Kind => LocomotionKind.Other;

    public virtual bool AllowsSelfScale => true;

    // only a body the world's pull acts on gets put back at spawn when it falls out, a module that moves the rig itself
    // (noclip, pulling the world) goes wherever it's taken
    public virtual bool FallsWithWorld => false;

    public void ActivateInternal(LocomotionController owner)
    {
        Owner = owner;
        OnActivated();
    }

    public void DeactivateInternal()
    {
        OnDeactivated();
        Owner = null!;
    }

    protected virtual void OnActivated() { }
    protected virtual void OnDeactivated() { }
    public abstract void OnModuleUpdate(float delta);

    public override void OnDestroy()
    {
        Owner?.UnregisterModule(this);
        base.OnDestroy();
    }
}
