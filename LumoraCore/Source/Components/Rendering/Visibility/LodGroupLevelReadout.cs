// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

[HideInInspector]
[ComponentCategory("Utility/Inspectors")]
public class LodGroupLevelReadout : Component
{
    private const double Interval = 0.25;

    public readonly SyncRef<LodGroup> Group;
    public readonly SyncRef<Text> Label;
    // the level is from each viewer's own head so the row is a local drive, never the synced text
    public readonly LocalShowDrive<string> Shown;

    private double _next;

    public LodGroupLevelReadout()
    {
        Group = new SyncRef<LodGroup>(this);
        Label = new SyncRef<Text>(this);
        Shown = new LocalShowDrive<string>(this);
    }

    public override void OnUpdate(float delta)
    {
        var group = Group.Target;
        var label = Label.Target;
        if (group == null || group.IsDestroyed || label == null || label.IsDestroyed)
        {
            // panel closed or group gone, remove ourselves, don't idle on the update list
            Slot?.RemoveComponent(this);
            return;
        }

        double now = World?.Time?.TotalTime ?? 0;
        if (now < _next)
            return;
        _next = now + Interval;

        if (!Shown.IsLinkValid)
            return;
        var value = LodGroupStats.Describe(group);
        Shown.Stored = LocaleManager.ResolveEnglish(in value);
        Shown.SetValue(value.Resolve());
    }
}
