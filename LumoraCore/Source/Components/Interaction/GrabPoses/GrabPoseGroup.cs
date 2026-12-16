// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.Interaction;

// poses blended by one number on top of whatever pose holds the item, 0 is the first step and 1 the last. a step only
// touches the fingers it poses, so a trigger finger and a thumb can each have a group of their own -xlinka
[ComponentCategory("Interaction/Grabbables")]
public sealed class GrabPoseGroup : Component, ICustomInspectorUI, IInspectorActionHandler
{
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Blend = new();

    public readonly SyncList<GrabPose> Steps = new();

    // anything but Nothing ignores Blend and reads the hand holding the item
    public readonly Sync<GrabPoseFollow> Follows = new();

    internal float At(float trigger, float grip) => Follows.Value switch
    {
        GrabPoseFollow.Trigger => trigger,
        GrabPoseFollow.Grip => grip,
        _ => Blend.Value,
    };

    public bool InspectorBodyFirst => true;

    public void BuildInspectorBody(UIBuilder ui) => GrabPosesInspector.Build(ui, this);

    public void HandleInspectorAction(string argument) => GrabPosesInspector.Act(this, argument);
}
