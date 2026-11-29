// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using Helio.UI;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Scripting;

// Authority rebuilds on state changes, at most 4/s. Pack/Unpack invalidates the body.
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class ScriptGraphReadout : Component
{
    private const double Interval = 0.25;

    public readonly SyncRef<Component> Host = new();

    private double _next;
    private string? _shown;

    internal static void Watch<T>(UIBuilder ui, T host) where T : Component, ILiveInspectorBody
    {
        var body = ui.Root;
        if (body == null || body.IsDestroyed || host == null)
            return;
        var readout = body.GetComponent<ScriptGraphReadout>();
        if (readout == null)
        {
            readout = body.AttachComponent<ScriptGraphReadout>();
            readout.Persistent = false;
            readout.Host.Target = host;
        }
        readout._shown = host.InspectorState();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World?.IsAuthority != true || Host.State == ReferenceState.Waiting)
            return;
        var body = Slot;
        if (Host.Target is not ILiveInspectorBody host || Host.Target.IsDestroyed || body == null || body.IsDestroyed)
        {
            using var dropping = World.DataModelPermissions?.EnterUiUpkeep(this);
            Slot?.RemoveComponent(this);
            return;
        }
        double now = World.Time.TotalTime;
        if (now < _next)
            return;
        _next = now + Interval;
        if (host.InspectorState() == _shown)
            return;

        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        foreach (var child in body.Children.ToList())
            child.Destroy();
        var ui = new UIBuilder(body);
        InspectorUI.ApplyTheme(ui, body);
        try
        {
            host.BuildInspectorBody(ui);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ScriptGraphReadout: the section could not be built again: {ex.Message}");
            _shown = host.InspectorState();
        }
    }
}
