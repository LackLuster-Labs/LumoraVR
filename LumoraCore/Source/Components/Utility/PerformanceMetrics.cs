// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Utility")]
public class PerformanceMetrics : Component
{
    public readonly Sync<float> FPS;
    [OldName("ImmediateFPS")]
    public readonly Sync<float> InstantFPS;
    public readonly Sync<float> AverageFPS;
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> FrameTime;

    public PerformanceMetrics()
    {
        FPS = new Sync<float>(this, 0f);
        InstantFPS = new Sync<float>(this, 0f);
        AverageFPS = new Sync<float>(this, 0f);
        FrameTime = new Sync<float>(this, 0f);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var metrics = Engine.Current?.Metrics;
        if (metrics == null)
            return;

        double frameTime = metrics.HasViewFrames ? metrics.ViewFrameTime : metrics.LastFrameTime;
        double average = metrics.HasViewFrames ? metrics.ViewFPS : metrics.AverageFPS;
        InstantFPS.Value = (float)(frameTime > 0 ? 1.0 / frameTime : 0);
        AverageFPS.Value = (float)average;
        FrameTime.Value = (float)frameTime;
        FPS.Value = (float)average;
    }
}
