// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK10(Dictionary<string, string> aliases)
    {
        // one value over the whole sphere is our sphere zone with both ends equal, see ApplyK10
        aliases["SphereConstantValueSpatialVariable"] = "SphereValueZone";
        // any of the named zones holding true, ours picks the strongest zone which is the same thing for one-valued zones
        aliases["BooleanSpatialVariableDriver"] = "ZoneValueDriver<bool>";
        // a ref per sphere and a driver picking the strongest one round it, multi-tool heads picked by which socket
        // the sampler sits in. the reverb closed alias below wins for its own argument
        aliases["SphereConstantReferenceSpatialVariable"] = "SphereReferenceZone";
        aliases["ReferenceSpatialVariableDriver"] = "ZoneReferenceDriver";

        // reverb the package builds from four parts, the effect, a blend around it, a zone pointing at the blend and a
        // driver feeding the zone weight into the blend. ours is the zone with the settings on it, the effect and
        // the blend keep their own counterparts so drives into them still land
        aliases["AudioZitaReverb"] = "ReverbEffect";
        aliases["AudioFilterBlendWrapper"] = "AudioEffectBlend";
        ClosedAliases["SphereConstantReferenceSpatialVariable<AudioDSP_Effect>"] = typeof(Components.Audio.ReverbZone);
        // our zone weighs its own reverb by distance, nothing to feed
        Carried.Add("SpatialVariableBlendDriver");

        aliases["AvatarPoseSmoothLerp"] = "PoseSmoother";
        aliases["AudioWaveformTexture"] = "WaveformTextureProvider";
        // the end is driven, the bend is worked out from the stored tangents in ApplyK10 -xlinka
        aliases["TubeWireMesh"] = "BezierTubeMesh";
        // grab a field's value off a UI element
        aliases["ValueFieldProxySource"] = "ValueGripSource";
        // eases there instead of a fixed rate, same members
        aliases["ConstantLerpValue"] = "ValueSmoother";
        aliases["StaticAnimationProvider"] = "AnimationProvider";
        // a 3D pan has no counterpart, one scrolling a noise field's offset is that field's own scroll. the stand-in
        // shares no member names so nothing lands on it, it goes once its target is known, see ApplyK10 -xlinka
        aliases["Panner3D"] = "Oscillator3D";

        ClosedAliases["ValueField<SessionAccessLevel>"] = typeof(Components.Utility.ValueHolder<World.WorldAccessLevel>);
        ClosedAliases["ValueOptionDescriptionDriver<SessionAccessLevel>"] = typeof(Components.Utility.ValueCaption<World.WorldAccessLevel>);
        ClosedAliases["DynamicReferenceVariable<SyncPlayback>"] = typeof(Components.Variables.ReferenceVariable<SyncPlayback>);
        ClosedAliases["AssetLoader<Animation>"] = typeof(Components.Assets.AssetHolder<AnimationAsset>);

        // save to file from a menu, same as the texture and model ones, no counterpart here
        Carried.Add("AudioExportable");
        Carried.Add("VideoExportable");
        // world thumbnail point, ours is the host's view
        Carried.Add("WorldCaptureThumbnailSource");
        // an account's storage use, worlds get no account details here
        Carried.Add("StorageUsageStatus");
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyK10 works them out or they have nothing to land on
    private const string HandledK10 = "\u0000k10";

    static partial void MemberAliasesK10(Dictionary<string, Dictionary<string, string>> table)
    {
        // graph writes into Value land on the start, the end copies it at import and the distances read the start
        // everywhere inside
        PartsK10.Alias(table, "SphereValueZone`1", ("Value", "StartValue"));
        PartsK10.Alias(table, "SphereReferenceZone`1", ("VariableName", "ZoneName"), ("BlendDistanceMode", "BlendMode"));
        PartsK10.Alias(table, "ZoneReferenceDriver`1", ("Drive", "Target"), ("VariableName", "ZoneName"),
            ("DefaultTarget", "DefaultReference"));

        PartsK10.Alias(table, "ReverbEffect", ("InDelay", "PreDelay"), ("RT60Low", "LowRT60"), ("RT60Mid", "MidRT60"),
            ("HighFrequencyDamping", "HFDamping"));
        PartsK10.Alias(table, "AudioEffectBlend", ("NestedFilter", "Effect"));
        PartsK10.Alias(table, "ReverbZone", ("VariableName", HandledK10), ("Radius", HandledK10), ("BlendDistance", HandledK10),
            ("BlendDistanceMode", HandledK10), ("Reference", HandledK10));

        PartsK10.Alias(table, "PoseSmoother", ("SmoothSimulatedPoses", HandledK10));

        PartsK10.Alias(table, "WaveformTextureProvider", ("FilterMode", "Filter"), ("Size", HandledK10));

        PartsK10.Alias(table, "BezierTubeMesh", ("Point1", "Point3"), ("Tangent0", HandledK10), ("Tangent1", HandledK10),
            ("Orientation0", HandledK10), ("Orientation1", HandledK10), ("Radius0", HandledK10), ("Radius1", HandledK10),
            ("Ends", HandledK10), ("Shading", HandledK10), ("Exp", HandledK10), ("Color0", HandledK10), ("Color1", HandledK10),
            ("UVOffset", HandledK10), ("Points", "Sides"), ("Steps", "Samples"));

        PartsK10.Alias(table, "ValueGripSource", ("Field", "Target"));
    }

    static partial void ApplyK10(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        switch (component)
        {
            case Components.Audio.ReverbZone zone when data.TryGetNode("VariableName") != null:
                PartsK10.Reverb(zone, data, queueReference);
                break;
            case Components.Meshes.BezierTubeMesh tube when data.TryGetNode("Tangent0") != null:
                PartsK10.Wire(tube, data);
                break;
            case Components.Utility.Oscillator3D pan when ReadNumberArray(data, "_speed") is { Length: >= 3 }:
                PartsK10.Pan(pan, data, queueReference);
                break;
            case WaveformTextureProvider waveform when ReadNumberArray(data, "Size") is { Length: >= 2 } size:
                waveform.Width.Value = System.Math.Clamp((int)size[0], 1, 4096);
                waveform.Height.Value = System.Math.Clamp((int)size[1], 1, 1024);
                break;
            default:
                if (component.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(Components.Variables.SphereValueZone<>)
                    && data.TryGetNode("Value") is DataTreeDictionary { } held && held.TryGetNode("Data") is { } stored
                    && data.TryGetNode("StartValue") == null)
                    PartsK10.Constant(component, type, stored, queueReference, queueReferenceList, remapUrl);
                break;
        }
    }

    private static class PartsK10
    {
        public static void Alias(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Package, string Ours)[] pairs)
        {
            if (!table.TryGetValue(ours, out var names))
                table[ours] = names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (package, mine) in pairs)
                names[package] = mine;
        }

        private static DataTreeNode? Stored(DataTreeDictionary data, string member)
            => (data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data");

        private static float? Number(DataTreeDictionary data, string member)
            => Stored(data, member) is DataTreeValue { Value: IConvertible value } && value is not string and not bool
                ? Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture) : null;

        private static float3? Vector(DataTreeDictionary data, string member)
            => ReadNumberArray(data, member) is { Length: >= 3 } v ? new float3(v[0], v[1], v[2]) : null;

        // start at the edge, end past it, so every point inside reads the start exactly, blendable or not -xlinka
        public static void Constant(Component zone, Type type, DataTreeNode stored, Action<ISyncRef, string> queueReference,
            Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
        {
            if (type.GetField("EndValue")?.GetValue(zone) is ISyncMember end)
            {
                try
                {
                    Assign(end, stored, "EndValue", "Value", queueReference, queueReferenceList, remapUrl);
                }
                catch
                {
                    // the start still takes the value, the distances below keep the end out of reach
                }
            }
            if (type.GetField("StartDistance")?.GetValue(zone) is Sync<float> from)
                from.Value = 1f;
            if (type.GetField("EndDistance")?.GetValue(zone) is Sync<float> to)
                to.Value = 2f;
            if (type.GetField("DistanceMode")?.GetValue(zone) is Sync<Components.Variables.ZoneDistanceMode> mode)
                mode.Value = Components.Variables.ZoneDistanceMode.Normalized;
        }

        // the package fades in from the edge, ours is full inside the radius and fades out past it, so the band moves
        // inside. ratio bands are a share of the radius
        public static void Reverb(Components.Audio.ReverbZone zone, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            float radius = MathF.Abs(Number(data, "Radius") ?? 0.5f);
            float band = MathF.Abs(Number(data, "BlendDistance") ?? 0f);
            if (Stored(data, "BlendDistanceMode") is DataTreeValue { Value: string mode }
                && string.Equals(mode, "Ratio", StringComparison.OrdinalIgnoreCase))
                band *= radius;
            if (!float.IsFinite(radius))
                radius = 0.5f;
            band = float.IsFinite(band) ? MathF.Min(band, radius) : 0f;
            zone.Radius.Value = radius - band;
            zone.BlendDistance.Value = band;

            if (Stored(data, "Reference") is not DataTreeValue { Value: string id } || id.Length == 0 || IsNullId(id))
                return;
            queueReference(new Arrival(target =>
            {
                var effect = target switch
                {
                    Components.Audio.ReverbEffect direct => direct,
                    Components.Audio.AudioEffectBlend blend => blend.Effect.Target as Components.Audio.ReverbEffect,
                    _ => null,
                };
                if (effect != null)
                {
                    Settings(effect, zone);
                    return;
                }
                if (target is not Components.Audio.AudioEffectBlend wrapper)
                    return;
                // the blend's own effect joins later in the same pass
                ReferenceEvent<Components.Audio.AudioEffect>? joined = null;
                joined = reference =>
                {
                    if (reference.Target is not Components.Audio.ReverbEffect late)
                        return;
                    wrapper.Effect.OnTargetChange -= joined;
                    if (!zone.IsDestroyed)
                        Settings(late, zone);
                };
                wrapper.Effect.OnTargetChange += joined;
            }), id);
        }

        private static void Settings(Components.Audio.ReverbEffect effect, Components.Audio.ReverbZone zone)
        {
            if (effect.IsDestroyed || zone.IsDestroyed)
                return;
            zone.PreDelay.Value = effect.PreDelay.Value;
            zone.Crossover.Value = effect.Crossover.Value;
            zone.LowRT60.Value = effect.LowRT60.Value;
            zone.MidRT60.Value = effect.MidRT60.Value;
            zone.HFDamping.Value = effect.HFDamping.Value;
            zone.EQ1Frequency.Value = effect.EQ1Frequency.Value;
            zone.EQ1Level.Value = effect.EQ1Level.Value;
            zone.EQ2Frequency.Value = effect.EQ2Frequency.Value;
            zone.EQ2Level.Value = effect.EQ2Level.Value;
            zone.Mix.Value = effect.Mix.Value;
            zone.Level.Value = effect.Level.Value;
        }

        // the package eases from the start along its tangent onto the end along its own, tangents capped at half the
        // span. a cubic with its handles on the capped tangents bends about the same - xlinka
        public static void Wire(Components.Meshes.BezierTubeMesh tube, DataTreeDictionary data)
        {
            var start = PackageHandedness.Point(Vector(data, "Point0") ?? float3.Zero);
            var end = PackageHandedness.Point(Vector(data, "Point1") ?? float3.Zero);
            var leave = PackageHandedness.Point(Vector(data, "Tangent0") ?? float3.Zero);
            var arrive = PackageHandedness.Point(Vector(data, "Tangent1") ?? float3.Zero);
            float half = (end - start).Length * 0.5f;
            tube.Point1.Value = start + Capped(leave, half);
            tube.Point2.Value = end + Capped(arrive, half);

            float r0 = MathF.Abs(Number(data, "Radius0") ?? 0.01f);
            float r1 = MathF.Abs(Number(data, "Radius1") ?? r0);
            float radius = (r0 + r1) * 0.5f;
            if (float.IsFinite(radius))
                tube.Radius.Value = radius;
            tube.Caps.Value = !(Stored(data, "Ends") is DataTreeValue { Value: string ends }
                && string.Equals(ends, "Open", StringComparison.OrdinalIgnoreCase));
        }

        private static float3 Capped(in float3 tangent, float most)
        {
            float length = tangent.Length;
            if (!float.IsFinite(length) || !float.IsFinite(most))
                return float3.Zero;
            return length > most && length > 0f ? tangent * (most / length) : tangent;
        }

        // the package samples its noise at position * scale + offset, ours at (position - scroll) * frequency, so an
        // offset sliding at a fixed speed is a scroll the other way, shrunk by the frequency. the wrap the package
        // puts on the offset comes round after hours and is left out - xlinka
        public static void Pan(Components.Utility.Oscillator3D pan, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            var speed = Vector(data, "_speed") ?? float3.Zero;
            if (Stored(data, "_target") is not DataTreeValue { Value: string id } || id.Length == 0 || IsNullId(id))
                return;
            queueReference(new OwnerArrival(target =>
            {
                if (target is ParticleNoiseTurbulence noise && !noise.IsDestroyed)
                {
                    float frequency = MathF.Max(noise.Frequency.Value, 1e-4f);
                    noise.Scroll.Value = PackageHandedness.Point(speed) * (-1f / frequency);
                }
                else
                {
                    Logging.Logger.Log($"Package import: a 3D pan on '{pan.Slot?.Name.Value}' drives a {target.GetType().Name}, which nothing here pans; left out");
                }
                if (!pan.IsDestroyed)
                    pan.Destroy();
            }), id);
        }

        // takes what the import joins and keeps nothing itself
        private class Arrival : ISyncRef
        {
            private readonly Action<IWorldElement> _seen;

            public Arrival(Action<IWorldElement> seen) => _seen = seen;

            public RefID Value { get => RefID.Null; set { } }
            public IWorldElement Target { get => null!; set => TrySet(value); }
            public IWorldElement RawTarget => null!;
            public Type TargetType => typeof(IWorldElement);
            public ReferenceState State => default;
            public void Clear() { }

            public bool TrySet(IWorldElement target)
            {
                if (target != null)
                    _seen(target);
                return true;
            }
        }

        // aimed at a member with no counterpart it takes the member's owner
        private sealed class OwnerArrival : Arrival, IMemberOwnerReference
        {
            public OwnerArrival(Action<IWorldElement> seen) : base(seen)
            {
            }
        }
    }
}
