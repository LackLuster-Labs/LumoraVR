// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components;

// headers are shared but gizmos are per viewer drive the tint locally on every peer or everyone gets the builders bloody colour - xlinka
[ComponentCategory("Utility/Inspectors")]
public sealed class ComponentGizmoLight : Component
{
    public readonly SyncRef<Component> Target = new();
    public readonly SyncRef<Text> Label = new();

    private LocalDriveSet? _shown;
    private int _lit = -1;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Label.Target is not { IsDestroyed: false } label)
            return;
        int lit = Gizmos.GizmoHelper.HasComponentGizmo(Target.Target) ? 1 : 0;
        if (lit == _lit)
            return;
        if ((_shown ??= new LocalDriveSet(this)).Set(label.Color, lit == 1 ? InspectorUI.CyanColor : InspectorUI.MutedColor))
            _lit = lit;
    }

    public override void OnDestroy()
    {
        _shown?.Dispose();
        _shown = null;
        base.OnDestroy();
    }
}
