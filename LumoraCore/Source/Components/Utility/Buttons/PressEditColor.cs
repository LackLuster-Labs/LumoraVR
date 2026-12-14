// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

// Picker state is local; field edits are live.
[ComponentCategory("Utility/Buttons")]
public sealed class PressEditColor : Component, IPressReceiver
{
    // color or colorHDR field
    public readonly SyncRef<IField> Target;

    private ColorPickerPanel? _open;

    public PressEditColor()
    {
        Target = new SyncRef<IField>(this);
    }

    public bool RunsOnPresser => true;

    // a physical control hands the press to the toucher's machine, see TouchControl.TouchedHere. the picker is a local
    // panel there and writes the colour as a press on the control would
    public void OnPressed(in PressEvent press)
    {
        if (press.Actor != null && !ReferenceEquals(press.Actor, World?.LocalUser))
            return;
        if (_open is { IsDestroyed: false } open)
        {
            _open = null;
            if (open.Slot is { IsDestroyed: false } panel)
                panel.Destroy();
            return;
        }
        var field = Target.Target;
        var world = World;
        if (field == null || field.IsDestroyed || world == null
            || (field.ValueType != typeof(color) && field.ValueType != typeof(colorHDR)))
            return;
        _open = ColorPickerPanel.Spawn(world, field, "", null, press.Source, press.Actor ?? world.LocalUser);
    }

    public override void OnDestroy()
    {
        _open = null;
        base.OnDestroy();
    }
}
