// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Godot;

namespace Lumora.Fluids.Hooks;

// dependent kernels each open a compute list, no barriers inside a list so only independent kernels share one
// live and awake counts are GPU-only, particle kernels dispatch from the last kernel's indirect args, no read-back
// no-substep frame runs commands, sort, frame end D's count pass so the summary still reports -xlinka
public sealed class FluidGpuStep
{
    private readonly byte[] _push = new byte[FluidPushConstants.Size];
    private FluidGpuBuffers _buffers = null!;
    private FluidGpuPipelines _pipelines = null!;
    private FluidUniformSets _sets = null!;
    private FluidGpuTimers _timers = null!;

    public FluidGpuStep(RenderingDevice device)
    {
        Device = device;
    }

    public RenderingDevice Device { get; }

    public int Dispatches { get; private set; }

    public int Lists { get; private set; }

    public void Bind(FluidGpuBuffers buffers, FluidGpuPipelines pipelines, FluidUniformSets sets, FluidGpuTimers timers)
    {
        _buffers = buffers;
        _pipelines = pipelines;
        _sets = sets;
        _timers = timers;
    }

    public void Record(int substeps, int resortAt, int viscousPairs, int bondPairs, int gridTable, uint spawnTotal, uint contactVertices,
        uint poolCap, int growFrom, int growBy, int capacity, bool commandsOnly = false,
        Action<FluidGpuSolver>? ledger = null, Action<FluidGpuSolver>? surface = null, FluidGpuSolver? solver = null,
        Action<FluidGpuSolver, int>? afterCollide = null)
    {
        Dispatches = 0;
        Lists = 0;
        _timers.Begin();

        uint cells = (uint)(2 * gridTable + 1);
        _buffers.Clear(FluidGpuBuffers.Stats, FluidConstants.StatsWords * 4);

        if (growBy > 0)
            Direct(FluidGpuPipelines.Commands, 2, (uint)growFrom, (uint)growBy, Groups((uint)growBy));

        long list = Begin();
        Add(list, FluidGpuPipelines.Commands, 0, 0, 0, indirect: FluidConstants.ArgsLive);
        Add(list, FluidGpuPipelines.Commands, 1, 0, spawnTotal, groups: Groups(Math.Max(spawnTotal, 1u)));
        if (contactVertices > 0)
            Add(list, FluidGpuPipelines.Skin, 0, 0, 0, groups: Groups(contactVertices));
        Device.ComputeListEnd();

        Sort(cells, Groups((uint)capacity), first: true);
        for (int s = 0; s < substeps; s++)
        {
            if (s > 0 && s == resortAt)
                Sort(cells, Groups((uint)capacity), first: false);
            uint sub = (uint)s;
            Indirect(FluidGpuPipelines.PredictCollide, 0, sub, 0, FluidConstants.ArgsAwakeLanes);
            Indirect(FluidGpuPipelines.PredictCollide, 1, sub, 0, FluidConstants.ArgsAwake);
            if (afterCollide != null && solver != null)
                afterCollide(solver, s);
            Indirect(FluidGpuPipelines.Density, 0, sub, 0, FluidConstants.ArgsAwakeLanes);
            Indirect(FluidGpuPipelines.Correct, 0, sub, 0, FluidConstants.ArgsAwakeLanes);
            Indirect(FluidGpuPipelines.Correct, 1, sub, 0, FluidConstants.ArgsAwake);
            for (int v = 0; v < 2 * bondPairs; v++)
                Indirect(FluidGpuPipelines.Viscous, FluidConstants.PassPositions | (uint)v, sub, 0, FluidConstants.ArgsAwakeLanes);
            Indirect(FluidGpuPipelines.Update, 0, sub, 0, FluidConstants.ArgsAwakeLanes);
            for (int v = 0; v < 2 * viscousPairs; v++)
                Indirect(FluidGpuPipelines.Viscous, (uint)v, sub, 0, FluidConstants.ArgsAwakeLanes);
        }

        if (commandsOnly)
            Indirect(FluidGpuPipelines.FrameEndD, 1, 0, 0, FluidConstants.ArgsLive);
        else
        {
            Indirect(FluidGpuPipelines.FrameEndA, 0, 0, poolCap, FluidConstants.ArgsAwake);
            Indirect(FluidGpuPipelines.FrameEndB, 0, 0, poolCap, FluidConstants.ArgsAwake);
            Direct(FluidGpuPipelines.FrameEndC, 0, 0, poolCap, 1);
            Indirect(FluidGpuPipelines.FrameEndD, 0, 0, 0, FluidConstants.ArgsLive);
        }
        if (ledger != null && solver != null)
            ledger(solver);
        Direct(FluidGpuPipelines.Summary, 0, 0, 0, 1);
        if (surface != null && solver != null)
            surface(solver);
        _timers.End();
    }

    // first three passes run before this frame could write their args so they dispatch over capacity and stop at a
    // counter
    // lists dispatch from the awake args the scatter just wrote
    private void Sort(uint cells, uint capacityGroups, bool first)
    {
        _buffers.Clear(FluidGpuBuffers.Grid, cells * FluidGridCell.Size);
        _buffers.Clear(FluidGpuBuffers.Cursor, cells * 4);
        uint countWord = first ? (uint)FluidConstants.CounterPresort : (uint)FluidConstants.CounterLive;
        uint pass = first ? 0u : 1u;
        uint blocks = (cells + (uint)FluidConstants.ScanBlock - 1) / (uint)FluidConstants.ScanBlock;
        Direct(FluidGpuPipelines.SortCount, pass, 0, countWord, capacityGroups);
        Direct(FluidGpuPipelines.SortScan, 0, 0, 0, blocks);
        Direct(FluidGpuPipelines.SortScatter, pass, 0, countWord, capacityGroups);
        Direct(FluidGpuPipelines.SortCell, 0, 0, countWord, capacityGroups);
        Indirect(FluidGpuPipelines.SortCell, 1, 0, 0, FluidConstants.ArgsAwakeLanes);
    }

    private static uint Groups(uint threads) => (threads + (uint)FluidLayout.GroupSize - 1) / (uint)FluidLayout.GroupSize;

    private long Begin()
    {
        Lists++;
        return Device.ComputeListBegin();
    }

    private void Push(long list, uint pass, uint substep, uint arg)
    {
        var pc = new FluidPushConstants { Pass = pass, Substep = substep, Parity = 0, Arg = arg };
        MemoryMarshal.Write(_push.AsSpan(), in pc);
        Device.ComputeListSetPushConstant(list, (ReadOnlySpan<byte>)_push, (uint)_push.Length);
    }

    private void Add(long list, int kernel, uint pass, uint substep, uint arg, uint groups = 0, int indirect = -1)
    {
        Device.ComputeListBindComputePipeline(list, _pipelines.Pipeline(kernel));
        Device.ComputeListBindUniformSet(list, _sets[kernel], 0);
        Push(list, pass, substep, arg);
        if (indirect >= 0)
            Device.ComputeListDispatchIndirect(list, _buffers[FluidGpuBuffers.Args], (uint)(indirect * 4));
        else
            Device.ComputeListDispatch(list, Math.Max(groups, 1u), 1, 1);
        Dispatches++;
    }

    private void Direct(int kernel, uint pass, uint substep, uint arg, uint groups)
    {
        long list = Begin();
        Add(list, kernel, pass, substep, arg, groups: groups);
        Device.ComputeListEnd();
    }

    private void Indirect(int kernel, uint pass, uint substep, uint arg, int argsWord)
    {
        long list = Begin();
        Add(list, kernel, pass, substep, arg, indirect: argsWord);
        Device.ComputeListEnd();
    }
}
