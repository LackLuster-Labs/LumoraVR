// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// SH coefficients are band-ordered with counts 4/9/16/25 for orders 1/2/3/4
// missing values are black and coefficient 0 at 3.545 gives white
// switching to Coefficients preserves the current fitted values - xlinka
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorHarmonics : ParticleModuleBase
{
    public readonly Sync<ParticleDirectionSource> Source = new();

    // Facing only, particle-local axis that counts as its pointing direction
    public readonly Sync<float3> Axis = new();

    public readonly Sync<ParticleHarmonicsMode> Mode = new();

    [Range(1, 4)]
    public readonly Sync<int> Order = new();

    [Group("Directions")]
    public readonly Sync<colorHDR> Up = new();
    public readonly Sync<colorHDR> Down = new();
    public readonly Sync<colorHDR> Left = new();
    public readonly Sync<colorHDR> Right = new();
    public readonly Sync<colorHDR> Front = new();
    public readonly Sync<colorHDR> Back = new();

    [Group("Sky Horizon Ground")]
    public readonly Sync<colorHDR> Sky = new();
    public readonly Sync<colorHDR> Horizon = new();
    public readonly Sync<colorHDR> Ground = new();

    [Group("Coefficients")]
    public readonly SyncFieldList<colorHDR> Coefficients = new();

    // 1 / Y00, so a single first coefficient of this much tints by exactly that colour
    internal const float WhiteCoefficient = 3.5449077f;

    private readonly colorHDR[] _values = new colorHDR[SphericalHarmonics.MaxCoefficients];
    private readonly colorHDR[] _fit = new colorHDR[SphericalHarmonics.MaxCoefficients];
    private readonly colorHDR[] _fitInputs = new colorHDR[HarmonicColorFit.MaxInputs];
    private ParticleHarmonicsMode _fitMode;
    private int _fitOrder;
    private ParticleHarmonicsMode? _modeSeen;
    private ParticleHarmonicsMode? _bakeFrom;
    private bool _loading;

    public override void OnInit()
    {
        base.OnInit();
        Source.Value = ParticleDirectionSource.Velocity;
        Axis.Value = float3.Forward;
        Mode.Value = ParticleHarmonicsMode.SkyHorizonGround;
        Order.Value = 2;
        Up.Value = new colorHDR(0.45f, 0.75f, 1f);
        Down.Value = new colorHDR(1f, 0.5f, 0.2f);
        Left.Value = new colorHDR(1f, 0.45f, 0.75f);
        Right.Value = new colorHDR(0.45f, 1f, 0.6f);
        Front.Value = new colorHDR(1f, 0.85f, 0.35f);
        Back.Value = new colorHDR(0.65f, 0.5f, 1f);
        Sky.Value = new colorHDR(0.4f, 0.65f, 1f);
        Horizon.Value = new colorHDR(1f, 0.93f, 0.82f);
        Ground.Value = new colorHDR(1f, 0.45f, 0.15f);
    }

    // saves from before Mode hold raw coefficients only. OnInit runs before a load too, so it has to be put back here
    public override void Load(DataTreeNode node, LoadControl control)
    {
        _loading = true;
        try
        {
            base.Load(node, control);
            if (!Mode.ValueCameFromData)
                Mode.Value = ParticleHarmonicsMode.Coefficients;
        }
        finally
        {
            _loading = false;
        }
        _modeSeen = Mode.Value;
    }

    public override void OnStart()
    {
        base.OnStart();
        _modeSeen = Mode.Value;
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        if (ReferenceEquals(member, Mode))
            ModeChanged();
        base.OnSyncMemberChanged(member);
    }

    // only the machine whose own edit made the switch writes the list, the rest get it over the wire with the switch.
    // a load, a network apply or a drive never writes it, or every peer would add its own copy -xlinka
    private void ModeChanged()
    {
        var previous = _modeSeen;
        var now = Mode.Value;
        _modeSeen = now;
        if (now != ParticleHarmonicsMode.Coefficients || previous is null or ParticleHarmonicsMode.Coefficients)
            return;
        if (!IsStarted || _loading || Mode.IsLoading || Mode.IsDriven)
            return;
        _bakeFrom = previous;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (_bakeFrom is not { } from)
            return;
        _bakeFrom = null;
        if (Mode.Value != ParticleHarmonicsMode.Coefficients)
            return;
        int order = global::System.Math.Clamp(Order.Value, 1, 4);
        int used = (order + 1) * (order + 1);
        var fit = Fitted(from, order);
        while (Coefficients.Count > used)
            Coefficients.RemoveAt(Coefficients.Count - 1);
        for (int i = 0; i < used; i++)
        {
            if (i < Coefficients.Count)
                Coefficients[i] = fit[i];
            else
                Coefficients.Add(fit[i]);
        }
    }

    internal override ParticleSimModule CreateSimModule() => new ColorByDirectionHarmonics();

    internal override void PushParameters(ParticleSimModule module)
    {
        var harmonics = (ColorByDirectionHarmonics)module;
        harmonics.Source = Source.Value;
        harmonics.Axis = Axis.Value;
        int order = global::System.Math.Clamp(Order.Value, 1, 4);
        // a switch to Coefficients keeps showing its fit until the list holds it
        var mode = _bakeFrom ?? Mode.Value;
        var values = mode == ParticleHarmonicsMode.Coefficients ? ReadList(order) : Fitted(mode, order);
        switch (order)
        {
            case 1:
                {
                    var sh = default(SphericalHarmonicsL1<colorHDR>);
                    for (int i = 0; i < SphericalHarmonicsL1<colorHDR>.Count; i++)
                        sh[i] = values[i];
                    harmonics.SetHarmonics(in sh);
                    break;
                }
            case 2:
                {
                    var sh = default(SphericalHarmonicsL2<colorHDR>);
                    for (int i = 0; i < SphericalHarmonicsL2<colorHDR>.Count; i++)
                        sh[i] = values[i];
                    harmonics.SetHarmonics(in sh);
                    break;
                }
            case 3:
                {
                    var sh = default(SphericalHarmonicsL3<colorHDR>);
                    for (int i = 0; i < SphericalHarmonicsL3<colorHDR>.Count; i++)
                        sh[i] = values[i];
                    harmonics.SetHarmonics(in sh);
                    break;
                }
            default:
                {
                    var sh = default(SphericalHarmonicsL4<colorHDR>);
                    for (int i = 0; i < SphericalHarmonicsL4<colorHDR>.Count; i++)
                        sh[i] = values[i];
                    harmonics.SetHarmonics(in sh);
                    break;
                }
        }
    }

    // empty list leaves the colour alone, the module does nothing until it's filled
    private colorHDR[] ReadList(int order)
    {
        int used = (order + 1) * (order + 1);
        int count = Coefficients.Count;
        for (int i = 0; i < used; i++)
        {
            if (count == 0)
                _values[i] = i == 0 ? new colorHDR(WhiteCoefficient, WhiteCoefficient, WhiteCoefficient, WhiteCoefficient) : default;
            else
                _values[i] = i < count ? Coefficients[i] : default;
        }
        return _values;
    }

    // refits only when a colour, the mode or the order differs from the last fit, never every frame
    private colorHDR[] Fitted(ParticleHarmonicsMode mode, int order)
    {
        Span<colorHDR> inputs = stackalloc colorHDR[HarmonicColorFit.MaxInputs];
        int count = Gather(mode, inputs);
        inputs = inputs.Slice(0, count);
        if (order != _fitOrder || mode != _fitMode || !inputs.SequenceEqual(_fitInputs.AsSpan(0, count)))
        {
            HarmonicColorFit.Fit(mode, order, inputs, _fit);
            inputs.CopyTo(_fitInputs);
            _fitMode = mode;
            _fitOrder = order;
        }
        return _fit;
    }

    private int Gather(ParticleHarmonicsMode mode, Span<colorHDR> inputs)
    {
        if (mode == ParticleHarmonicsMode.SkyHorizonGround)
        {
            inputs[0] = Sky.Value;
            inputs[1] = Horizon.Value;
            inputs[2] = Ground.Value;
            return 3;
        }
        inputs[0] = Up.Value;
        inputs[1] = Down.Value;
        inputs[2] = Left.Value;
        inputs[3] = Right.Value;
        inputs[4] = Front.Value;
        inputs[5] = Back.Value;
        return 6;
    }
}
