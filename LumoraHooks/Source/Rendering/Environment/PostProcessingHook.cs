// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// the world's grade goes through SkyEnvironment, which lays it on whatever environment draws the focused world and
// puts the plain stack back when this goes - xlinka
[ImplementableHook(typeof(PostProcessing))]
public sealed class PostProcessingHook : ComponentHook<PostProcessing>
{
    private bool _claimed;

    public static IHook<PostProcessing> Constructor() => new PostProcessingHook();

    public override void Initialize()
    {
        base.Initialize();
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null)
            return;
        if (Owner.IsActivePost && Owner.Enabled && Owner.Slot?.IsActive == true)
        {
            _claimed = true;
            SkyEnvironment.GradeClaimed(this, Owner.World, GradeOf(Owner), attachedNode);
        }
        else if (_claimed)
        {
            _claimed = false;
            SkyEnvironment.GradeReleased(this);
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        SkyEnvironment.GradeReleased(this);
        _claimed = false;
        base.Destroy(destroyingWorld);
    }

    private static SkyEnvironment.WorldGrade GradeOf(PostProcessing post) => new()
    {
        Tonemap = post.Tonemap.Value switch
        {
            TonemapCurve.Reinhard => global::Godot.Environment.ToneMapper.Reinhardt,
            TonemapCurve.Filmic => global::Godot.Environment.ToneMapper.Filmic,
            TonemapCurve.Aces => global::Godot.Environment.ToneMapper.Aces,
            TonemapCurve.AgX => global::Godot.Environment.ToneMapper.Agx,
            _ => global::Godot.Environment.ToneMapper.Linear,
        },
        Exposure = Finite(post.Exposure.Value, 1f, 0f, 16f),
        White = Finite(post.WhitePoint.Value, 1f, 0.01f, 64f),
        Brightness = Finite(post.Brightness.Value, 1f, 0f, 8f),
        Contrast = Finite(post.Contrast.Value, 1f, 0f, 8f),
        Saturation = Finite(post.Saturation.Value, 1f, 0f, 8f),
    };

    // a NaN from a drive would black out the whole view
    private static float Finite(float value, float fallback, float min, float max)
        => float.IsFinite(value) ? System.Math.Clamp(value, min, max) : fallback;
}
