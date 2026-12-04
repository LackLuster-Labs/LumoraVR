// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class PoseModeWidgetPreset : ToggleWidgetPreset
{
    public const float CardHeight = 54f;

    protected override string Title => "Widget.PoseMode.Title".AsLocale("Pose mode").Resolve();
    protected override string? Icon => "pose";
    protected override color IconTint => ActionColour.Of(ActionColour.Pose);
    protected override bool StateLine => true;

    protected override int StateRevision
        => (int)PoseMode.Refusal | ((Engine.Current?.InputInterface?.IsVRActive == true) ? 16 : 0);

    protected override bool Value
    {
        get => PoseMode.Enabled;
        set => PoseMode.SetEnabled(value);
    }

    protected override string StateText(bool on)
    {
        if (on)
        {
            return (Engine.Current?.InputInterface?.IsVRActive == true
                ? "Widget.PoseMode.GrabBalls".AsLocale("Grab the balls to move your legs")
                : "Widget.PoseMode.DragBalls".AsLocale("Drag the balls, hold E to turn one")).Resolve();
        }
        return (PoseMode.Refusal switch
        {
            PoseRefusal.NoWorld => WidgetLocale.NoWorld,
            PoseRefusal.NoAvatar => "Widget.PoseMode.NoAvatar".AsLocale("Wear an avatar first"),
            PoseRefusal.NotHumanoid => "Widget.PoseMode.NotHumanoid".AsLocale("This body can't be posed yet"),
            PoseRefusal.Seated => "Widget.PoseMode.Seated".AsLocale("Stand up first"),
            PoseRefusal.Calibrating => "Widget.PoseMode.Calibrating".AsLocale("Finish calibration first"),
            _ => "Widget.PoseMode.TurnOn".AsLocale("Lie down, sit or kneel anywhere"),
        }).Resolve();
    }
}
