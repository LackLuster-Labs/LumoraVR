// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public class GrabSpawnMark : GrabEventBehaviour, ICustomInspectorUI
{
    public readonly SyncRef<GrabSpawnerBase> Source;

    // copy root, what a put-back removes
    public readonly SyncRef<Slot> Instance;

    private GrabSpawnerBase? _registered;

    public GrabSpawnMark()
    {
        Source = new SyncRef<GrabSpawnerBase>(this);
        Instance = new SyncRef<Slot>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // OnAwake runs on network-decoded instances too, unlike OnInit
        // on a remote peer the ref usually resolves after this exists, so join the count on the change, not only at start
        Source.OnTargetChange += _ => Rejoin();
    }

    public override void OnStart()
    {
        base.OnStart();
        Rejoin();
    }

    public override void OnDestroy()
    {
        Leave();
        base.OnDestroy();
    }

    private void Rejoin()
    {
        var source = Source.Target;
        if (ReferenceEquals(source, _registered))
            return;
        Leave();
        if (source == null || source.IsDestroyed)
            return;
        source.RegisterInstance(this);
        _registered = source;
    }

    private void Leave()
    {
        _registered?.UnregisterInstance(this);
        _registered = null;
    }

    protected override void OnReleased(Grabbable carrier)
    {
        var source = Source.Target;
        if (source == null || source.IsDestroyed || !source.DestroyOnReturn.Value)
            return;

        // two updates, magnet resolve runs in the update after release and a socket or drop target claim keeps the copy
        RunInUpdates(2, ResolveReturn);
    }

    private void ResolveReturn()
    {
        var source = Source.Target;
        var root = Instance.Target ?? Slot;
        if (source == null || source.IsDestroyed || root == null || root.IsDestroyed)
            return;
        if (Carrier?.IsGrabbed == true)
            return;
        if (MagnetHelper.IsSocketed(root) || MagnetHelper.IsSocketed(Slot))
            return;

        var home = source.Slot;
        if (home == null || home.IsDestroyed)
            return;

        float radius = source.ReturnRadius.Value;
        if (radius <= 0f)
            return;
        if (float3.DistanceSquared(root.GlobalPosition, home.GlobalPosition) > radius * radius)
            return;

        root.Destroy();
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var source = Source.Target;
        InspectorStats.AddRow(ui, GrabLocale.Dispenser, source?.Slot?.SlotName.Value is { } dispenser ? dispenser : GrabLocale.Orphaned);
        InspectorStats.AddRow(ui, GrabLocale.Counted, _registered != null ? GrabLocale.Yes : GrabLocale.No);
        InspectorStats.AddRow(ui, GrabLocale.PutBack,
            source == null ? GrabLocale.NotApplicable : source.DestroyOnReturn.Value ? GrabLocale.Within(source.ReturnRadius.Value) : GrabLocale.Off);
    }
}
