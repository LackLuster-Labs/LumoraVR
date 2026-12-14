// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// Legacy save migration only: writes stored nodes onto the object, then removes itself. Executes no script.
[ComponentCategory("Hidden")]
public sealed class ScriptHost : Component
{
    private const float LookSeconds = 0.25f;

    public readonly AssetRef<ScriptGraphAsset> Graph = new();
    public readonly SyncRefList<IWorldElement> Bindings = new();

    [HideInInspector]
    public readonly Sync<float3> GraphAt = new();
    [HideInInspector]
    public readonly Sync<floatQ> GraphTurn = new(default(floatQ));

    private float _nextLook;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _nextLook -= delta;
        if (_nextLook > 0f)
            return;
        _nextLook = LookSeconds;
        ScriptGraphMigration.Step(this);
    }
}
