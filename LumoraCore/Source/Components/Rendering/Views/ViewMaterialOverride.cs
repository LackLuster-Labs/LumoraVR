// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Components;

// one override per renderer and scope, a duplicate draws an extra copy
// the hook owns the renderer instance override
[ComponentCategory("Rendering")]
public class ViewMaterialOverride : ImplementableComponent
{
    public readonly Sync<ViewMaterialScope> View;
    // a MeshRenderer or a SkinnedMeshRenderer
    public readonly SyncRef<ImplementableComponent> Renderer;
    public readonly SyncList<ViewMaterialSlot> Overrides;

    private bool _external;

    public ViewMaterialOverride()
    {
        View = new Sync<ViewMaterialScope>(this, ViewMaterialScope.OtherViews);
        Renderer = new SyncRef<ImplementableComponent>(this);
        Overrides = new SyncList<ViewMaterialSlot>();
    }

    public ImplementableComponent? Target
        => Renderer.Target is { IsDestroyed: false, Slot: not null } target && target is MeshRenderer or SkinnedMeshRenderer
            ? Renderer.Target : null;

    // the wearer's own view only counts under their own user
    public bool AppliesHere => View.Value switch
    {
        ViewMaterialScope.OwnEyes => Slot?.IsUnderLocalUser == true && !LocalViewOverride.ExternalViewShowsHead,
        ViewMaterialScope.ThirdPerson => LocalViewOverride.ExternalViewShowsHead,
        _ => true,
    };

    // the last listed slot wins
    public IAssetProvider<MaterialAsset>? OverrideFor(int index)
    {
        IAssetProvider<MaterialAsset>? found = null;
        foreach (var slot in Overrides)
        {
            if (slot.Index.Value == index && slot.Material.Target != null)
                found = slot.Material.Target;
        }
        return found;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (Slot != null)
            Slot.ActiveUserRootChanged += OnUserRootChanged;
        Overrides.ElementsAdded += (_, _, _) => MarkChangeDirty();
        Overrides.ElementsRemoved += (_, _, _) => MarkChangeDirty();
    }

    private void OnUserRootChanged(Slot _) => MarkChangeDirty();

    // the platform rechecks when the outside view comes or goes, nothing else here is per frame
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (View.Value is not (ViewMaterialScope.OwnEyes or ViewMaterialScope.ThirdPerson))
            return;
        bool external = LocalViewOverride.ExternalViewShowsHead;
        if (external == _external)
            return;
        _external = external;
        MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveUserRootChanged -= OnUserRootChanged;
        base.OnDestroy();
    }
}
