// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

// authority runs it, not during world close, as the maker so it takes only what that user could destroy by hand
// inert once the maker has left -xlinka
[ComponentCategory("Utility/Spawning")]
public sealed class DestroyAlongside : Component
{
    public readonly SyncRef<IWorldElement> Target;

    public DestroyAlongside()
    {
        Target = new SyncRef<IWorldElement>(this);
    }

    public override void OnDestroy()
    {
        if (World is { IsAuthority: true, IsDestroyed: false, IsDisposed: false } world)
        {
            byte madeIn = ReferenceID.GetUserByte();
            bool worlds = madeIn == RefIDConstants.AUTHORITY_BYTE || world.LocalUser?.HoldsByte(madeIn) == true;
            var author = worlds ? null : world.UserHoldingByte(madeIn);
            var permissions = world.DataModelPermissions;
            using (worlds ? permissions?.EnterAuthoredContentScope(this) : permissions?.EnterActor(author))
            {
                switch (Target.Target)
                {
                    case Slot { IsDestroyed: false, IsRootSlot: false } slot when worlds || (author != null && slot.MayBeDestroyedBy(author)):
                        slot.Destroy();
                        break;
                    case Component { IsDestroyed: false } component when !ReferenceEquals(component, this)
                        && (worlds || (author != null && component.Slot is { } owner && owner.MayRemoveComponentBy(component, author))):
                        component.Destroy();
                        break;
                }
            }
        }
        base.OnDestroy();
    }
}
