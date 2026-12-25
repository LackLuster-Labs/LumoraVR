// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Import;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// puts the read post volumes into the world. the world's look is one PostProcessing with the curve, exposure as a
// ColorAdjust and the whole grade as one baked ColorLookup, local volumes are PostProcessingZones carrying what they
// change on top. the grade goes in baked, the separate grading components use different maths and only the table
// matches the package -xlinka
internal static class UnityWorldPostBuild
{
    // tables go to the store before the build, the build only points at them
    public static async Task StoreAsync(UnityPostImport import, LocalDB? db)
    {
        if (db == null)
            return;
        var world = import.GlobalLook;
        foreach (var volume in import.Volumes)
        {
            if (!volume.Carry)
                continue;
            var look = volume.Global ? world : volume.Look;
            if (look?.Table == null || look.TableUri != null || !volume.Global && !UnityWorldPost.TableDiffers(look, world))
                continue;
            try
            {
                look.TableUri = await VolumeTextureFile.SaveAsync(db, look.Table, srgb: false).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warn($"UnityWorld: a post processing table could not be stored, '{volume.Node.Name}' grades without it: {ex.Message}");
            }
        }
    }

    // world thread, from the build as it meets the volume's component. a fault here leaves the world without that
    // volume, never without the rest of the build
    public static void Attach(UnityPostImport import, UnityDocument doc, Slot slot, Func<Slot> tables, Func<string, ImageProvider?> picture)
    {
        try
        {
            Build(import, doc, slot, tables, picture);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityWorld: a post processing volume on '{slot.Name}' could not be built: {ex.Message}");
        }
    }

    private static void Build(UnityPostImport import, UnityDocument doc, Slot slot, Func<Slot> tables, Func<string, ImageProvider?> picture)
    {
        var volume = import.Volumes.FirstOrDefault(v => ReferenceEquals(v.Doc, doc));
        if (volume is not { Carry: true })
            return;
        volume.Slot = slot;
        var world = import.GlobalLook;
        if (volume.Global && world != null)
        {
            var post = slot.AttachComponent<PostProcessing>();
            post.Tonemap.Value = CurveOf(world);
            post.Priority.Value = Whole(volume.Priority);
            Grade(slot, world.ExposureEV != 0f ? world.ExposureEV : null, world.TableUri, world.CellCentred, import, tables);
            Light(slot, volume.Bloom, null, volume.Occlusion, null, picture);
            return;
        }
        if (volume.Look is not { } look)
            return;
        float? exposure = look.ExposureEV != (world?.ExposureEV ?? 0f) ? look.ExposureEV : null;
        var table = UnityWorldPost.TableDiffers(look, world) ? look.TableUri : null;
        var shapes = volume.Shapes.Where(s => s.Kind != UnityPostShapeKind.Mesh).ToList();
        if (shapes.Count == 0)
            return;
        // one zone a volume, several colliders become one box round them all. a zone each would lay the grade on
        // twice where they overlap
        var host = slot.AddSlot("Post Zone");
        var zone = host.AttachComponent<PostProcessingZone>();
        if (shapes.Count == 1 && shapes[0].Kind == UnityPostShapeKind.Sphere)
        {
            host.LocalPosition.Value = shapes[0].Center;
            zone.Shape.Value = PostProcessingZoneShape.Sphere;
            zone.Radius.Value = shapes[0].Radius;
        }
        else
        {
            var low = new float3(float.MaxValue);
            var high = new float3(float.MinValue);
            foreach (var shape in shapes)
            {
                var half = Extent(shape) * 0.5f;
                low = new float3(MathF.Min(low.x, shape.Center.x - half.x), MathF.Min(low.y, shape.Center.y - half.y), MathF.Min(low.z, shape.Center.z - half.z));
                high = new float3(MathF.Max(high.x, shape.Center.x + half.x), MathF.Max(high.y, shape.Center.y + half.y), MathF.Max(high.z, shape.Center.z + half.z));
            }
            host.LocalPosition.Value = (low + high) * 0.5f;
            zone.Shape.Value = PostProcessingZoneShape.Box;
            zone.Size.Value = high - low;
        }
        // the older format halves the distance before it compares, so it reaches out twice as far
        zone.BlendDistance.Value = volume.BlendDistance * (volume.VolumeProfile ? 1f : 2f);
        zone.Weight.Value = volume.Weight;
        zone.Priority.Value = Whole(volume.Priority);
        Grade(host, exposure, table, look.CellCentred, import, tables);
        Light(host, volume.Bloom, import.GlobalBloom, volume.Occlusion, import.GlobalOcclusion, picture);
    }

    // the world's bloom and occlusion whole, a zone's only where they differ from the world's and off where the zone
    // turns them off
    private static void Light(Slot slot, UnityPostBloom? bloom, UnityPostBloom? under, UnityPostOcclusion? occlusion, UnityPostOcclusion? underOcclusion,
        Func<string, ImageProvider?> picture)
    {
        if (bloom != null && !bloom.SameAs(under))
        {
            var glow = slot.AttachComponent<BloomEffect>();
            if (under == null || bloom.Intensity != under.Intensity)
                glow.Intensity.Value = bloom.Intensity;
            if (under == null || bloom.Threshold != under.Threshold)
                glow.Threshold.Value = bloom.Threshold;
            if (under == null || bloom.Softness != under.Softness)
                glow.Softness.Value = bloom.Softness;
            if (under == null || bloom.Spread != under.Spread)
                glow.Spread.Value = bloom.Spread;
            if (under == null || bloom.Clamp != under.Clamp)
                glow.Clamp.Value = bloom.Clamp;
            if (under == null || bloom.Tint != under.Tint)
                glow.Tint.Value = new colorHDR(bloom.Tint.x, bloom.Tint.y, bloom.Tint.z, 1f);
            if (under == null || bloom.DirtIntensity != under.DirtIntensity)
                glow.DirtIntensity.Value = bloom.DirtIntensity;
            if (bloom.Dirt != null && bloom.Dirt != under?.Dirt && picture(bloom.Dirt) is { } dirt)
                glow.Dirt.Target = dirt;
            // both formats lay the glow on top
            if (under == null)
                glow.Blend.Value = BloomBlend.Additive;
        }
        else if (bloom == null && under != null)
            slot.AttachComponent<BloomEffect>().Intensity.Value = 0f;

        if (occlusion != null && !occlusion.SameAs(underOcclusion))
        {
            var shade = slot.AttachComponent<AmbientOcclusionEffect>();
            if (underOcclusion == null || occlusion.Intensity != underOcclusion.Intensity)
                shade.Intensity.Value = occlusion.Intensity;
            if (occlusion.Radius is { } radius && radius != underOcclusion?.Radius)
                shade.Radius.Value = radius;
        }
        else if (occlusion == null && underOcclusion != null)
            slot.AttachComponent<AmbientOcclusionEffect>().Intensity.Value = 0f;
    }

    private static void Grade(Slot slot, float? exposure, Uri? table, bool cellCentred, UnityPostImport import, Func<Slot> tables)
    {
        if (exposure is { } stops)
            slot.AttachComponent<ColorAdjust>().PostExposure.Value = stops;
        if (table == null)
            return;
        if (!import.Stored.TryGetValue(table, out var stored))
        {
            stored = tables().AttachComponent<StoredVolumeTexture>();
            stored.URL.Value = table;
            import.Stored[table] = stored;
        }
        var lookup = slot.AttachComponent<ColorLookup>();
        lookup.Table.Target = stored;
        lookup.CellCentred.Value = cellCentred;
    }

    // the neutral curve and an authored one both bend like Filmic, the closest we draw
    private static TonemapCurve CurveOf(UnityPostLook look) => !look.FullRange ? TonemapCurve.Linear : look.Curve switch
    {
        UnityPostCurve.Aces => TonemapCurve.Aces,
        UnityPostCurve.Neutral or UnityPostCurve.Custom => TonemapCurve.Filmic,
        _ => TonemapCurve.Linear,
    };

    private static float3 Extent(in UnityPostShape s) => s.Kind switch
    {
        UnityPostShapeKind.Box => s.Size,
        UnityPostShapeKind.Sphere => new float3(s.Radius * 2f),
        _ => CapsuleBounds(s),
    };

    private static float3 CapsuleBounds(in UnityPostShape s)
    {
        float across = s.Radius * 2f;
        float along = MathF.Max(s.Height, across);
        return s.Axis switch
        {
            0 => new float3(along, across, across),
            2 => new float3(across, across, along),
            _ => new float3(across, along, across),
        };
    }

    private static int Whole(float priority) => (int)System.Math.Clamp(MathF.Round(priority), -1_000_000f, 1_000_000f);

    // effects that come in beside the grade
    private static readonly HashSet<string> Comes = new(StringComparer.Ordinal) { "Bloom", "AmbientOcclusion" };

    // what the import report says about the volumes, the ones left out and what the carried ones lose
    public static IEnumerable<string> Notes(UnityPostImport import)
    {
        string Names(IEnumerable<UnityPostVolume> volumes) => string.Join(", ", volumes.Select(v => v.Node.Name).Distinct());

        foreach (var (why, note) in new (UnityPostLeftOut, Func<string, LocaleText>)[]
                 {
                     (UnityPostLeftOut.Unseen, UnityImportLocale.PostUnseen),
                     (UnityPostLeftOut.Off, UnityImportLocale.PostOff),
                     (UnityPostLeftOut.Nothing, UnityImportLocale.PostNothing),
                     (UnityPostLeftOut.MeshShape, UnityImportLocale.PostMeshShape),
                 })
        {
            var left = import.Volumes.Where(v => v.LeftOut == why).ToList();
            if (left.Count > 0)
                yield return note(Names(left)).Resolve();
        }

        var applying = import.Volumes.Where(v => v.Enabled && v.SeenByCamera).ToList();
        var waiting = applying.SelectMany(v => v.Effects)
            .Where(e => e.Active && !UnityPostGrade.IsGrading(e.Name) && !Comes.Contains(e.Name) && e.Overridden.Any(p => p.Name != "enabled"))
            .Select(e => e.Name).Distinct().ToList();
        if (waiting.Count > 0)
            yield return UnityImportLocale.PostWaiting(string.Join(", ", waiting)).Resolve();

        var carried = import.Volumes.Where(v => v.Carry).ToList();
        var looks = carried.Select(v => v.Global ? import.GlobalLook : v.Look).Where(l => l != null).Select(l => l!).Distinct().ToList();
        var unread = looks.SelectMany(l => l.Unread).Distinct().ToList();
        if (unread.Count > 0)
            yield return UnityImportLocale.PostUnread(string.Join(", ", unread)).Resolve();

        var dropped = carried.SelectMany(v => (v.Bloom?.Unread ?? new List<string>()).Concat(v.Occlusion?.Unread ?? new List<string>())).Distinct().ToList();
        if (dropped.Count > 0)
            yield return UnityImportLocale.PostUnreadEffects(string.Join(", ", dropped)).Resolve();

        var glowing = carried.Where(v => v.Bloom != null && (v.Global || UnityWorldPost.BloomDiffers(v, import))).ToList();
        if (glowing.Count > 0)
            yield return UnityImportLocale.PostBloomApproximate(Names(glowing)).Resolve();

        var filmic = carried.Where(v => v.Global && import.GlobalLook is { FullRange: true, Curve: UnityPostCurve.Neutral or UnityPostCurve.Custom }).ToList();
        if (filmic.Count > 0)
            yield return UnityImportLocale.PostFilmic(Names(filmic)).Resolve();

        var curved = carried.Where(v => !v.Global && v.BlendDistance > 0f).ToList();
        if (curved.Count > 0)
            yield return UnityImportLocale.PostFalloff(Names(curved)).Resolve();

        var boxed = carried.Where(v => !v.Global && v.Shapes.Count(s => s.Kind != UnityPostShapeKind.Mesh) > 1).ToList();
        if (boxed.Count > 0)
            yield return UnityImportLocale.PostShapesBoxed(Names(boxed)).Resolve();

        var close = carried.Where(v => (v.Global ? import.GlobalLook : v.Look)?.Approximate == true).ToList();
        if (close.Count > 0)
            yield return UnityImportLocale.PostApproximate(Names(close)).Resolve();
    }
}
