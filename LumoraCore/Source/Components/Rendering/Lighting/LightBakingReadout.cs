// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components;

[HideInInspector]
[ComponentCategory("Utility/Inspectors")]
public sealed class LightBakingReadout : Component
{
    public readonly SyncRef<Light> Light;
    public readonly SyncRef<Text> Label;
    public readonly LocalShowDrive<string> Shown;
    private double _next;
    private double _nextLookup;
    private Light? _source;
    private BakedLighting? _bake;

    public LightBakingReadout()
    {
        Light = new(this); Label = new(this); Shown = new(this);
    }

    public override void OnUpdate(float delta)
    {
        if (Light.Target is not { IsDestroyed: false } light || Label.Target is not { IsDestroyed: false }) return;
        double now = World?.Time?.TotalTime ?? 0;
        if (now < _next || !Shown.IsLinkValid) return;
        _next = now + 0.25;
        // finding the bake walks the hierarchy, so poll it less often than progress - xlinka
        if (_source != light || now >= _nextLookup || _bake?.IsDestroyed == true)
        {
            _source = light;
            _bake = LightBakingWizard.FindBake(light);
            _nextLookup = now + 2;
        }
        var bake = BakedLight.For(light)?.Lighting.Target ?? _bake;
        string text = bake == null ? LightBakingLocale.NoSetup.Resolve()
            : bake.IsBaking ? $"{bake.Progress:P0} — {bake.Status}" : bake.Status;
        Shown.Stored = text;
        Shown.SetValue(text);
    }
}
