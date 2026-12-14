// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class AvatarReferencePoint : Component
{
    public readonly Sync<AvatarReferenceKind> Kind = new();

    // view points only, draws the draggable eyes marker, off unless ticked
    [NonPersistent]
    public readonly Sync<bool> ShowEyes = new();

    private AvatarViewMarker? _viewMarker;

    public override void OnInit()
    {
        base.OnInit();
        Kind.Value = AvatarReferenceKind.None;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (ShowEyes.Value)
            AvatarViewMarker.Keep(Slot, ref _viewMarker);
    }
}
