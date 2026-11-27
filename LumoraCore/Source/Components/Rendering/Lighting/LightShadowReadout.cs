// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Shadow budgets are local and change with the view; inspector readouts must use local drives.
[HideInInspector]
[ComponentCategory("Utility/Inspectors")]
public class LightShadowReadout : Component
{
    private const double Interval = 0.25;

    public readonly SyncRef<Light> Light;
    public readonly SyncRef<Text> Label;
    public readonly LocalShowDrive<string> Shown;

    private double _next;

    public LightShadowReadout()
    {
        Light = new SyncRef<Light>(this);
        Label = new SyncRef<Text>(this);
        Shown = new LocalShowDrive<string>(this);
    }

    public override void OnUpdate(float delta)
    {
        var light = Light.Target;
        var label = Label.Target;
        if (light == null || light.IsDestroyed || label == null || label.IsDestroyed)
        {
            Slot?.RemoveComponent(this);
            return;
        }

        double now = World?.Time?.TotalTime ?? 0;
        if (now < _next)
            return;
        _next = now + Interval;

        if (!Shown.IsLinkValid)
            return;
        var value = light.DescribeShadow();
        Shown.Stored = LocaleManager.ResolveEnglish(in value);
        Shown.SetValue(value.Resolve());
    }
}
