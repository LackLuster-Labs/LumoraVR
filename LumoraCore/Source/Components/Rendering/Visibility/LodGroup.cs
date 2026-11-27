// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components;

// Thresholds are meters or screen-height fractions. Fraction distance = size / (2 * fraction * tan(verticalFov / 2)), using the local view.
[ComponentCategory("Rendering")]
public class LodGroup : ImplementableComponent, ICustomInspectorUI
{
    // nearest first, list order matters, not the numbers. a level's band runs from the previous level's distance to its own
    public readonly SyncList<LodLevel> Levels;

    // metres, 0 switches hard. non-zero draws both levels across that stretch, you pay for the overlap
    [Range(0f, 20f, "0.00")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> CrossfadeMargin;

    public readonly Sync<bool> CullBeyondLast;

    public readonly Sync<bool> IgnoreScale;

    public readonly Sync<LodSwitch> SwitchBy;

    // size for screen height in metres at unit scale, 0 measures the nearest level's renderers
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Size;

    // measured by the platform from the nearest level in world metres, only while Size is 0
    public float MeasuredSize { get; set; }

    // tan of half this machine's view height, from its own eye camera
    public static float ViewTanHalfHeight { get; set; } = 0.57735026f;

    // the hook is the only listener
    public event System.Action? BandsInvalidated;

    private readonly List<Slot> _watched = new();
    // a levels own fields like distance, height and list change without the groups change pass
    private readonly HashSet<LodLevel> _heard = new();

    public LodGroup()
    {
        Levels = new SyncList<LodLevel>();
        CrossfadeMargin = new Sync<float>(this, 0f);
        CullBeyondLast = new Sync<bool>(this, true);
        IgnoreScale = new Sync<bool>(this, false);
        SwitchBy = new Sync<LodSwitch>(this, LodSwitch.Distance);
        Size = new Sync<float>(this, 0f);
    }

    public override void OnStart()
    {
        base.OnStart();
        EngineSettings.Changed += OnSettingChanged;
        RefreshWatches();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // a level slot may have been swapped, the structure subscriptions follow it. one pass over the levels, change passes only
        RefreshWatches();
    }

    public override void OnDestroy()
    {
        EngineSettings.Changed -= OnSettingChanged;
        ClearWatches();
        base.OnDestroy();
    }

    public LodLevel AddLevel(float distance, Slot? root = null)
    {
        var level = Levels.Add();
        level.Distance.Value = distance;
        if (root != null)
            level.Renderers.Add(root);
        return level;
    }

    // switch distances scale with the group, or a scaled-up instance pops to its cheap level while it still fills the screen
    public float DistanceScale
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

    // already scaled. Begin 0 = from the camera, End 0 = forever, same as the renderer reads it
    public (float Begin, float End) BandFor(int index)
    {
        int count = Levels.Count;
        if (index < 0 || index >= count)
            return (0f, 0f);

        float begin = index == 0 ? 0f : SwitchDistance(index - 1);
        bool last = index == count - 1;
        float end = last && !CullBeyondLast.Value ? 0f : SwitchDistance(index);
        // a level that never switches draws forever and the ones after it never draw
        if (float.IsPositiveInfinity(end))
            end = 0f;
        if (float.IsPositiveInfinity(begin))
            return (NeverDistance, NeverDistance + 0.01f);

        // distance at or below the previous level = zero width band that never draws
        // widen it so the bad order shows on screen, not a level silently doing nothing
        if (end > 0f && end <= begin)
            end = begin + 0.01f;

        return (begin, end);
    }

    // past any view, a band starting here is never drawn
    public const float NeverDistance = 1e7f;

    // already scaled, infinity for a screen height of 0
    public float SwitchDistance(int index)
    {
        var level = Levels[index];
        if (SwitchBy.Value != LodSwitch.ScreenHeight)
            return System.Math.Max(0f, level.Distance.Value) * DistanceScale;
        float height = level.ScreenHeight.Value;
        if (!(height > 0f))
            return float.PositiveInfinity;
        float size = SizeInView;
        float tan = ViewTanHalfHeight > 1e-4f && float.IsFinite(ViewTanHalfHeight) ? ViewTanHalfHeight : 0.57735026f;
        return size / (2f * System.Math.Min(height, 1f) * tan);
    }

    // world metres incl LOD bias, Size scaled with the group, else what was measured
    public float SizeInView => Size.Value > 0f ? Size.Value * DistanceScale
        : (MeasuredSize > 0f ? MeasuredSize : 1f) * EngineSettings.LodBias;

    // metres, scaled the same way the distances are
    public float ScaledCrossfade => System.Math.Max(0f, CrossfadeMargin.Value) * DistanceScale;

    // WATCHES
    // renderers appearing or leaving under a level slot skip the ordinary change pass, hence SubtreeStructureChanged
    private void RefreshWatches()
    {
        foreach (var level in Levels)
        {
            if (level == null || !_heard.Add(level))
                continue;
            level.Distance.OnValueChange += _ => LevelChanged();
            level.ScreenHeight.OnValueChange += _ => LevelChanged();
            level.Renderers.OnChanged += _ => LevelChanged(lists: true);
        }

        var wanted = new List<Slot>();
        if (Slot != null)
            wanted.Add(Slot);
        foreach (var level in Levels)
        {
            foreach (var root in level.Renderers)
            {
                if (root != null && !root.IsDestroyed && !wanted.Contains(root))
                    wanted.Add(root);
            }
        }

        if (SameWatches(wanted))
            return;

        ClearWatches();
        foreach (var slot in wanted)
        {
            slot.SubtreeStructureChanged += OnStructureChanged;
            _watched.Add(slot);
        }

        if (Slot != null)
            Slot.WorldTransformChanged += OnTransformChanged;

        BandsInvalidated?.Invoke();
    }

    private bool SameWatches(List<Slot> wanted)
    {
        if (wanted.Count != _watched.Count)
            return false;
        for (int i = 0; i < wanted.Count; i++)
        {
            if (!ReferenceEquals(wanted[i], _watched[i]))
                return false;
        }
        return true;
    }

    private void ClearWatches()
    {
        foreach (var slot in _watched)
        {
            if (slot != null)
                slot.SubtreeStructureChanged -= OnStructureChanged;
        }
        _watched.Clear();

        if (Slot != null)
            Slot.WorldTransformChanged -= OnTransformChanged;
    }

    private void OnStructureChanged(Slot _) => BandsInvalidated?.Invoke();

    private void LevelChanged(bool lists = false)
    {
        if (IsDestroyed)
            return;
        if (lists)
        {
            var world = World;
            world?.RunSynchronously(() =>
            {
                if (!IsDestroyed)
                    RefreshWatches();
            });
        }
        BandsInvalidated?.Invoke();
    }

    private void OnTransformChanged(Slot _)
    {
        if (!IgnoreScale.Value)
            BandsInvalidated?.Invoke();
    }

    private void OnSettingChanged()
    {
        var world = World;
        if (world == null || IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                BandsInvalidated?.Invoke();
        });
    }

    // DIAGNOSTICS
    public void BuildInspectorBody(UIBuilder ui)
    {
        if (Levels.Count == 0)
        {
            InspectorStats.AddRow(ui, RenderingLocale.LodLevels, RenderingLocale.LodNoLevels);
            return;
        }

        InspectorStats.AddRow(ui, RenderingLocale.LodDistanceScale,
            RenderingLocale.LodDistanceScaleValue(DistanceScale.ToString("0.00"), EngineSettings.LodBias.ToString("0.00")));
        if (SwitchBy.Value == LodSwitch.ScreenHeight)
            InspectorStats.AddRow(ui, "LodGroup.ScreenHeight.Row".AsLocale("Screen height"),
                "LodGroup.ScreenHeight.Value".AsLocale("{0} m across, a view {1} degrees high",
                    SizeInView.ToString("0.00"), (2f * System.MathF.Atan(ViewTanHalfHeight) * 180f / System.MathF.PI).ToString("0")));
        LodGroupStats.AddLiveLevelRow(ui, this);

        for (int i = 0; i < Levels.Count; i++)
        {
            var (begin, end) = BandFor(i);
            string from = begin.ToString("0.0");
            string to = end.ToString("0.0");
            int renderers = CountRenderers(i);
            bool endless = end <= 0f;
            LocaleText band;
            if (SwitchBy.Value == LodSwitch.ScreenHeight)
            {
                string share = Levels[i].ScreenHeight.Value.ToString("P1");
                band = endless
                    ? RenderingLocale.LodBandShareEndless(from, share, renderers)
                    : RenderingLocale.LodBandShare(from, to, share, renderers);
            }
            else
            {
                band = endless ? RenderingLocale.LodBandEndless(from, renderers) : RenderingLocale.LodBand(from, to, renderers);
            }
            InspectorStats.AddRow(ui, RenderingLocale.LodLevel(i), band);
        }
    }

    public int CountRenderers(int index)
    {
        if (index < 0 || index >= Levels.Count)
            return 0;

        int count = 0;
        foreach (var root in Levels[index].Renderers)
        {
            if (root == null || root.IsDestroyed)
                continue;
            foreach (var renderer in OwnParts.Components<MeshRenderer>(root))
            {
                if (renderer != null && !renderer.IsDestroyed)
                    count++;
            }
        }
        return count;
    }

    // -1 when culled there. uses the same bands the renderer got so it can't drift from what's drawn
    public int LevelAt(float3 viewer)
    {
        if (Slot == null || Levels.Count == 0)
            return -1;

        float distance = (viewer - Slot.GlobalPosition).Length;
        for (int i = 0; i < Levels.Count; i++)
        {
            var (begin, end) = BandFor(i);
            if (distance >= begin && (end <= 0f || distance < end))
                return i;
        }
        return -1;
    }
}
