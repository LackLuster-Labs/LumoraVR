// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    // particle modules doing the same job as one of ours, odd members are sorted in ApplyK9 -xlinka
    static partial void AliasesK9(Dictionary<string, string> aliases)
    {
        aliases["VelocityDrag"] = "ParticleDrag";
        aliases["AngularVelocityDrag"] = "ParticleAngularDrag";
        // one push in sim space, Force keeps its name and mirrors like any force
        aliases["LinearForce"] = "ParticleForce";
        // three plain simplex fields as the force, no curl
        aliases["SimplexTurbulentForce"] = "ParticleNoiseTurbulence";
        aliases["UniformSizeOverLifetimeStartEnd"] = "ParticleUniformSizeOverLifetime";
        aliases["ColorBySpeedMinMax"] = "ParticleColorBySpeed";
        aliases["ColorByVelocityDirectionSH1"] = "ParticleColorHarmonics";
        aliases["ColorByVelocityDirectionSH2"] = "ParticleColorHarmonics";
        aliases["TimeProximityRibbonSplitter"] = "ParticleRibbonTimeSplitter";
        // Value lands on each one's own quantity through the initializer ranges, all multiply in like ours
        aliases["SizeConstantInitializer"] = "ParticleSizeInitializer";
        aliases["TrailLifetimeConstantInitializer"] = "ParticleTrailLifetimeInitializer";
        aliases["TrailWidthConstantInitializer"] = "ParticleTrailWidthInitializer";
        aliases["AngularVelocity3DConstantInitializer"] = "ParticleAngularVelocity3DInitializer";
        aliases["ColorHSV_RangeInitializer"] = "ParticleHsvRangeInitializer";
        // the picture's rgb scales xyz over life, which is our size ramp read per axis
        aliases["SizeOverLifetimeTexture"] = "ParticleSizeRampOverLifetime";
    }
}

public static partial class PackageMemberMapper
{
    // read by ApplyK9, never copied by name
    private const string TakenK9 = "\u0000particles";

    static partial void MemberAliasesK9(Dictionary<string, Dictionary<string, string>> table)
    {
        // per axis scale becomes one frequency, the offsets only pick which bit of noise is read so they make the seed
        ParticlesK9.Alias(table, "ParticleNoiseTurbulence", ("Scale", TakenK9), ("Offset", TakenK9), ("GlobalNoiseOffset", TakenK9),
            ("X_NoiseOffset", TakenK9), ("Y_NoiseOffset", TakenK9), ("Z_NoiseOffset", TakenK9));
        ParticlesK9.Alias(table, "ParticleColorHarmonics", ("SH", TakenK9));
        ParticlesK9.Alias(table, "ParticleRibbonTimeSplitter", ("Mode", TakenK9));
        // spin is angular, mirrors as one, see ApplyK9
        ParticlesK9.Alias(table, "ParticleAngularVelocity3DInitializer", ("Value", TakenK9));
        ParticlesK9.Alias(table, "ParticleHsvRangeInitializer", ("HueMin", "MinHue"), ("HueMax", "MaxHue"),
            ("SaturationMin", "MinSaturation"), ("SaturationMax", "MaxSaturation"), ("ValueMin", "MinValue"), ("ValueMax", "MaxValue"));
        ParticlesK9.Alias(table, "ParticleSizeRampOverLifetime", ("Texture", "Ramp"));
    }

    static partial void ApplyK9(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        switch (component)
        {
            case ParticleNoiseTurbulence noise when data.TryGetNode("Scale") != null || data.TryGetNode("X_NoiseOffset") != null:
                ParticlesK9.Turbulence(noise, data);
                break;
            case ParticleColorHarmonics harmonics when data.TryGetNode("SH") != null:
                ParticlesK9.Harmonics(harmonics, data);
                break;
            // the package clocks a ribbon from its first or its last particle, same two as ours under other names
            case ParticleRibbonTimeSplitter splitter when ParticlesK9.Stored(data, "Mode") is DataTreeValue { Value: string mode }:
                splitter.Mode.Value = mode == "TimeSinceFirstParticle" ? RibbonTimeSplitMode.SinceRibbonStart : RibbonTimeSplitMode.SinceLastParticle;
                break;
            case ParticleAngularVelocity3DInitializer spin when ParticlesK9.Stored(data, "Value") is DataTreeList value
                && ReadNumbers(value) is { Length: >= 3 } v:
                spin.AngularVelocity.Value = PackageHandedness.Axial(new float3(v[0], v[1], v[2]));
                break;
            // size times the texel's rgb, no remap
            case ParticleSizeRampOverLifetime ramp when data.TryGetNode("Texture") != null:
                ramp.Channel.Value = RampChannel.PerAxis;
                ramp.MinSize.Value = 0f;
                ramp.MaxSize.Value = 1f;
                break;
        }
    }

    private static class ParticlesK9
    {
        private static readonly string[] OffsetMembers = { "Offset", "GlobalNoiseOffset", "X_NoiseOffset", "Y_NoiseOffset", "Z_NoiseOffset" };

        public static void Alias(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Package, string Ours)[] pairs)
        {
            if (!table.TryGetValue(ours, out var names))
                table[ours] = names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (package, mine) in pairs)
                names[package] = mine;
        }

        public static DataTreeNode? Stored(DataTreeDictionary data, string member)
            => (data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data");

        // the package field never moves by itself, so no evolution or scroll. a non uniform scale keeps its mean -xlinka
        public static void Turbulence(ParticleNoiseTurbulence noise, DataTreeDictionary data)
        {
            float frequency = 1f;
            if (Stored(data, "Scale") is DataTreeList scale && ReadNumbers(scale) is { Length: >= 3 } s)
            {
                float mean = (MathF.Abs(s[0]) + MathF.Abs(s[1]) + MathF.Abs(s[2])) / 3f;
                if (float.IsFinite(mean) && mean > 1e-4f)
                    frequency = mean;
            }
            noise.Frequency.Value = frequency;
            noise.Octaves.Value = 1;
            noise.Swirl.Value = false;
            noise.Scroll.Value = float3.Zero;
            noise.Evolution.Value = 0f;
            noise.Seed.Value = Seed(data);
        }

        // two modules on one system with different offsets read different noise, same offsets the same noise
        private static int Seed(DataTreeDictionary data)
        {
            uint hash = 2166136261u;
            foreach (var name in OffsetMembers)
            {
                var node = Stored(data, name);
                float[] parts = node switch
                {
                    DataTreeList list => ReadNumbers(list),
                    DataTreeValue { Value: IConvertible one } when one is not string and not bool => new[] { Convert.ToSingle(one, CultureInfo.InvariantCulture) },
                    _ => Array.Empty<float>(),
                };
                foreach (var part in parts)
                {
                    hash ^= (uint)BitConverter.SingleToInt32Bits(part);
                    hash *= 16777619u;
                }
            }
            return (int)(hash & 0x7FFFFFFFu);
        }

        // same band order and signs as ours once the package's x and y negation is folded in, checked term by term
        // each colour goes to sRGB like the package does before it tints, then z, yz and xz flip with the mirror - xlinka
        public static void Harmonics(ParticleColorHarmonics harmonics, DataTreeDictionary data)
        {
            if (Stored(data, "SH") is not DataTreeList entries || entries.Count is not (4 or 9))
                return;
            var coefficients = new colorHDR[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i] is DataTreeDictionary held ? held.TryGetNode("Data") : entries[i];
                if (entry is not DataTreeList parts)
                    return;
                var rgba = ReadNumbers(parts);
                if (rgba.Length < 3)
                    return;
                float r = rgba[0], g = rgba[1], b = rgba[2], a = rgba.Length > 3 ? rgba[3] : 1f;
                switch (ProfileOf(parts))
                {
                    case "Linear":
                        r = Encoded(r);
                        g = Encoded(g);
                        b = Encoded(b);
                        break;
                    // alpha is gamma here and plain once in sRGB
                    case "sRGBAlpha":
                        a = Decoded(a);
                        break;
                }
                float sign = i is 2 or 5 or 7 ? -1f : 1f;
                coefficients[i] = new colorHDR(r * sign, g * sign, b * sign, a * sign);
            }
            harmonics.Source.Value = ParticleDirectionSource.Velocity;
            harmonics.Order.Value = entries.Count == 4 ? 1 : 2;
            harmonics.Mode.Value = ParticleHarmonicsMode.Coefficients;
            while (harmonics.Coefficients.Count > 0)
                harmonics.Coefficients.RemoveAt(harmonics.Coefficients.Count - 1);
            foreach (var coefficient in coefficients)
                harmonics.Coefficients.Add(coefficient);
        }

        private static string? ProfileOf(DataTreeList parts)
        {
            foreach (var part in parts.Children)
            {
                if (part is DataTreeValue { Value: string profile })
                    return profile;
            }
            return null;
        }

        // on the curve below 1, as is from 1 up, sign kept, the way the package converts
        private static float Encoded(float value)
            => MathF.Abs(value) >= 1f ? value : MathF.Sign(value) * ColorSpace.LinearToGamma(MathF.Abs(value));

        private static float Decoded(float value)
            => MathF.Abs(value) >= 1f ? value : MathF.Sign(value) * ColorSpace.GammaToLinear(MathF.Abs(value));
    }
}
