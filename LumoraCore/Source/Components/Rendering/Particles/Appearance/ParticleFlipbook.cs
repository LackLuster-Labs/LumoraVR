// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleFlipbook : ParticleModuleBase
{
    [Group("Sheet")]
    public readonly Sync<int> Columns = new();
    public readonly Sync<int> Rows = new();

    // 0 = whole grid, set it when the last row is partly empty
    public readonly Sync<int> FrameCount = new();

    [Group("Playback")]
    public readonly Sync<FlipbookDrive> Drive = new();

    public readonly Sync<FlipbookLoopMode> LoopMode = new();

    // Rate drive only
    public readonly Sync<float> FramesPerSecond = new();

    // Lifetime drive only, passes through the sheet per particle life
    public readonly Sync<float> CycleCount = new();

    [Group("Start")]
    public readonly Sync<int> StartFrame = new();

    // random start frame so a burst doesn't animate in lockstep
    public readonly Sync<bool> RandomStartFrame = new();

    // WholeSheet plays every frame, SingleRow plays one row as its own sequence, RandomTile gives each particle one fixed tile
    [Group("Layout")]
    public readonly Sync<FlipbookFrames> Layout = new();

    // SingleRow, the row played, 0 = top
    public readonly Sync<int> Row = new();

    // SingleRow, each particle gets a random row at birth
    public readonly Sync<bool> RandomRow = new();

    public override void OnInit()
    {
        base.OnInit();
        Columns.Value = 4;
        Rows.Value = 4;
        FramesPerSecond.Value = 12f;
        CycleCount.Value = 1f;
        LoopMode.Value = FlipbookLoopMode.Loop;
        Drive.Value = FlipbookDrive.Lifetime;
    }

    internal override ParticleSimModule CreateSimModule() => new ParticleFlipbookModule();

    internal override void PushParameters(ParticleSimModule module)
    {
        var flipbook = (ParticleFlipbookModule)module;
        flipbook.Columns = Columns.Value;
        flipbook.Rows = Rows.Value;
        flipbook.FrameCount = FrameCount.Value;
        flipbook.Drive = Drive.Value;
        flipbook.LoopMode = LoopMode.Value;
        flipbook.FramesPerSecond = FramesPerSecond.Value;
        flipbook.CycleCount = CycleCount.Value;
        flipbook.StartFrame = StartFrame.Value;
        flipbook.RandomStartFrame = RandomStartFrame.Value;
        flipbook.Layout = Layout.Value.ToSim();
        flipbook.Row = Row.Value;
        flipbook.RandomRow = RandomRow.Value;
    }
}
