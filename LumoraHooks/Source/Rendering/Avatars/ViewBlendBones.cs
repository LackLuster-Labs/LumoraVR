// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// the glide of a skeletons changed bones each view frame, see SkeletonHook.ViewBlend. first among the skeletons
// modifiers so the latch on your own hands works from the glided pose -xlinka
internal sealed partial class ViewBlendBones : SkeletonModifier3D
{
    private SkeletonHook? _source;

    public void Bind(SkeletonHook source) => _source = source;

    public override void _ProcessModificationWithDelta(double delta)
    {
        var source = _source;
        var skeleton = GetSkeleton();
        if (source == null || skeleton == null || !ViewBlend.On || source.ViewBonesGliding == 0)
            return;
        source.ApplyViewBlend(skeleton, ViewBlend.Now());
    }

    // active view modifiers must advance the skeleton every view frame or bones lag their interpolated renderers - xlinka
    internal static void Follow(Skeleton3D? skeleton, Node? leaving = null)
    {
        if (skeleton == null || !GodotObject.IsInstanceValid(skeleton))
            return;
        bool wanted = false;
        int count = skeleton.GetChildCount();
        for (int i = 0; i < count && !wanted; i++)
        {
            var child = skeleton.GetChild(i);
            if (ReferenceEquals(child, leaving) || child.IsQueuedForDeletion())
                continue;
            wanted = child is ViewBlendBones { Active: true } or ViewLatchHands { Active: true };
        }
        var mode = wanted ? Skeleton3D.ModifierCallbackModeProcessEnum.Idle : Skeleton3D.ModifierCallbackModeProcessEnum.Manual;
        if (skeleton.ModifierCallbackModeProcess != mode)
            skeleton.ModifierCallbackModeProcess = mode;
    }
}
