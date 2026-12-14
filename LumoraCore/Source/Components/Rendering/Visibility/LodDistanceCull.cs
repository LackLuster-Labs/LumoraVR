// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class LodDistanceCull : ImplementableComponent
{
    // metres
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // 0 cuts hard
    [Range(0f, 20f, "0.00")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FadeMargin;

    public readonly Sync<bool> IgnoreScale;

    // SIZE-AWARE MODE
    // 100x size ~ culling at 0.5% of screen height at a 90 degree FOV. unmeasurable bounds count as exempt -xlinka
    public readonly Sync<bool> SizeBased;

    // metres, largest dimension at or above this never bands
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SizeExempt;

    // cull distance per metre of largest dimension
    public readonly Sync<float> SizeMultiplier;

    // the hook is the only listener
    public event System.Action? BandInvalidated;

    private bool _watching;

    public LodDistanceCull()
    {
        MaxDistance = new Sync<float>(this, 50f);
        FadeMargin = new Sync<float>(this, 0f);
        IgnoreScale = new Sync<bool>(this, false);
        SizeBased = new Sync<bool>(this, false);
        SizeExempt = new Sync<float>(this, 2f);
        SizeMultiplier = new Sync<float>(this, 100f);
    }

    public override void OnStart()
    {
        base.OnStart();
        EngineSettings.Changed += OnSettingChanged;

        // renderers added under this slot later need the band too, structure changes skip the normal change pass
        if (Slot != null)
        {
            Slot.SubtreeStructureChanged += OnStructureChanged;
            Slot.WorldTransformChanged += OnTransformChanged;
            _watching = true;
        }
    }

    public override void OnDestroy()
    {
        EngineSettings.Changed -= OnSettingChanged;
        if (_watching && Slot != null)
        {
            Slot.SubtreeStructureChanged -= OnStructureChanged;
            Slot.WorldTransformChanged -= OnTransformChanged;
        }
        _watching = false;
        base.OnDestroy();
    }

    // after scale and the LOD bias setting
    public float ScaledDistance => System.Math.Max(0f, MaxDistance.Value) * ScaleFactor;

    // after scale and the LOD bias setting
    public float ScaledFade => System.Math.Max(0f, FadeMargin.Value) * ScaleFactor;

    private float ScaleFactor
    {
        get
        {
            if (IgnoreScale.Value || Slot == null)
                return EngineSettings.LodBias;

            var scale = Slot.GlobalScale;
            float largest = System.Math.Max(System.Math.Abs(scale.x),
                System.Math.Max(System.Math.Abs(scale.y), System.Math.Abs(scale.z)));
            if (largest < 1e-4f)
                largest = 1f;
            return largest * EngineSettings.LodBias;
        }
    }

    private void OnStructureChanged(Slot _) => BandInvalidated?.Invoke();

    private void OnTransformChanged(Slot _)
    {
        if (!IgnoreScale.Value)
            BandInvalidated?.Invoke();
    }

    private void OnSettingChanged()
    {
        var world = World;
        if (world == null || IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                BandInvalidated?.Invoke();
        });
    }
}
