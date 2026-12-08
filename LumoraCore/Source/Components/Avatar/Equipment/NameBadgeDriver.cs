// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class NameBadgeDriver : Component, IAvatarEquipReceiver
{
    public readonly SyncRefList<TextRenderer> LabelTargets;
    private readonly List<TextRenderer> _hiddenLabels = new();

    public NameBadgeDriver()
    {
        LabelTargets = new SyncRefList<TextRenderer>(this);
    }

    public void OnPreEquip(AvatarSocket slot) { }

    public override void OnStart()
    {
        base.OnStart();
        UpdateVisibility();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        UpdateVisibility();
    }

    public override void OnDisabled()
    {
        ReleaseHiddenLabels();
        base.OnDisabled();
    }

    public override void OnDestroy()
    {
        ReleaseHiddenLabels();
        base.OnDestroy();
    }

    private void UpdateVisibility()
    {
        var root = Slot?.ActiveUserRoot;
        if (!Enabled.Value || root == null || root.IsDestroyed || NameplateVisibility.Shows(root.ActiveUser))
        {
            ReleaseHiddenLabels();
            return;
        }

        for (int i = _hiddenLabels.Count - 1; i >= 0; i--)
        {
            var target = _hiddenLabels[i];
            if (!target.IsDestroyed && LabelTargets.Contains(target))
                continue;
            if (!target.IsDestroyed)
                target.SetHiddenBy(this, false);
            _hiddenLabels.RemoveAt(i);
        }
        foreach (var target in LabelTargets)
        {
            if (target == null || target.IsDestroyed || _hiddenLabels.Contains(target))
                continue;
            _hiddenLabels.Add(target);
            target.SetHiddenBy(this, true);
        }
    }

    private void ReleaseHiddenLabels()
    {
        foreach (var target in _hiddenLabels)
            if (!target.IsDestroyed)
                target.SetHiddenBy(this, false);
        _hiddenLabels.Clear();
    }

    public void OnEquip(AvatarSocket slot)
    {
        var manager = OwnParts.Above<AvatarEquipManager>(Slot)
                      ?? Slot?.ActiveUserRoot?.GetRegisteredComponent<AvatarEquipManager>();
        if (manager != null)
            UpdateBadge(manager);
    }

    public void OnUnequip(AvatarSocket slot)
    {
        ReleaseHiddenLabels();
        foreach (var target in LabelTargets)
        {
            if (target != null && !target.IsDestroyed)
                target.Text.Value = string.Empty;
        }
    }

    public void UpdateBadge(AvatarEquipManager manager)
    {
        // synced fields, authority writes only, peers get it through sync
        if (World?.IsAuthority != true || manager == null)
            return;

        foreach (var target in LabelTargets)
        {
            if (target == null || target.IsDestroyed)
                continue;

            target.Text.Value = manager.BadgeText.Value ?? string.Empty;
            target.Color.Value = manager.BadgeColor.Value;
            var o = manager.BadgeOutline.Value;
            target.OutlineColor.Value = new colorHDR(o.r, o.g, o.b, o.a);
        }
    }
}
