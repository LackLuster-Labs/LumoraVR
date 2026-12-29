// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Assets.Animation;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// ours are shared assets, so a material shared with a renderer the clip leaves alone gets copied first -xlinka
public static partial class UnityAvatarBuilder
{
    private sealed partial class FeatureBuilder
    {
        private enum MaterialValue { Albedo, Emission, EmissionStrength, Rim, Outline, Matcap, Hue, HueSwitch, Saturation, Metallic, Smoothness, Cutoff, OutlineWidth, HueSaturationValue, Reflectivity, MatcapAlbedoTint, MatcapBlend }

        private static MaterialValue? MaterialProperty(string name) => name switch
        {
            "_Color" or "_BaseColor" or "_MainColor" or "_TintColor" => MaterialValue.Albedo,
            "_EmissionColor" or "_EmissiveColor" or "_Emissive_Color" => MaterialValue.Emission,
            "_EmissionStrength" => MaterialValue.EmissionStrength,
            "_RimColor" or "_RimLightColor" => MaterialValue.Rim,
            "_OutlineColor" or "_LineColor" => MaterialValue.Outline,
            "_MatcapTint" or "_MatcapColor" or "_MatCapColor" => MaterialValue.Matcap,
            "_Reflectivity" => MaterialValue.Reflectivity,
            "_MatcapTintToDiffuse" => MaterialValue.MatcapAlbedoTint,
            "_ReflectionBlendMode" => MaterialValue.MatcapBlend,
            "_MainHueShift" => MaterialValue.Hue,
            "_MainHueShiftToggle" or "_MainColorAdjustToggle" => MaterialValue.HueSwitch,
            "_Saturation" => MaterialValue.Saturation,
            "_Metallic" or "_MochieMetallicMultiplier" => MaterialValue.Metallic,
            "_Glossiness" or "_Smoothness" or "_MochieRoughnessMultiplier" => MaterialValue.Smoothness,
            "_Cutoff" => MaterialValue.Cutoff,
            "_OutlineWidth" or "_LineWidth" => MaterialValue.OutlineWidth,
            "_MainTexHSVG" => MaterialValue.HueSaturationValue,
            _ => null,
        };

        // "material._Color.r" -> ("_Color", 'r'), a single number has no channel
        private static (string Property, char Channel) MaterialChannel(string attribute)
        {
            var rest = attribute["material.".Length..];
            int dot = rest.LastIndexOf('.');
            if (dot > 0 && dot == rest.Length - 2 && "rgbaxyzw".IndexOf(rest[^1]) >= 0)
                return (rest[..dot], rest[^1]);
            return (rest, '\0');
        }

        // per renderer path: property -> channel -> value
        private static Dictionary<string, Dictionary<string, Dictionary<char, float>>> MaterialChannels(UnityPose pose)
        {
            var byPath = new Dictionary<string, Dictionary<string, Dictionary<char, float>>>(StringComparer.Ordinal);
            foreach (var (binding, value) in pose.Floats)
            {
                if (!binding.Attribute.StartsWith("material.", StringComparison.Ordinal))
                    continue;
                var (property, channel) = MaterialChannel(binding.Attribute);
                if (!byPath.TryGetValue(binding.Path, out var properties))
                    byPath[binding.Path] = properties = new Dictionary<string, Dictionary<char, float>>(StringComparer.Ordinal);
                if (!properties.TryGetValue(property, out var channels))
                    properties[property] = channels = new Dictionary<char, float>();
                channels[channel] = value;
            }
            return byPath;
        }

        private Dictionary<IField, object> MaterialFieldValues(MaterialProvider material, Dictionary<string, Dictionary<char, float>> properties)
        {
            var result = new Dictionary<IField, object>();
            if (material is PoiyomiMaterial poiyomi)
            {
                foreach (var (property, channels) in properties)
                {
                    if (PoiyomiLockedNames.NamesAnother(poiyomi, property))
                        continue;
                    if (poiyomi.Ensure(PoiyomiLockedNames.Original(poiyomi, property)) is not { } param)
                    {
                        Skip("material values with nothing to land on");
                        continue;
                    }
                    var c = result.TryGetValue(param.Value, out var known) ? (float4)known : param.Value.Value;
                    result[param.Value] = channels.TryGetValue('\0', out var single)
                        ? new float4(single, c.y, c.z, c.w)
                        : new float4(Channel(channels, 'r', 'x', c.x), Channel(channels, 'g', 'y', c.y),
                            Channel(channels, 'b', 'z', c.z), Channel(channels, 'a', 'w', c.w));
                }
                return result;
            }
            // a converted shader keeps the property names as its uniforms, a clip drives the uniform of the same name
            if (material is Lumora.Core.Components.Assets.CustomShaderMaterial custom)
            {
                foreach (var (property, channels) in properties)
                {
                    var param = custom.Parameters.FirstOrDefault(p => p.Name.Value == property);
                    if (param == null || param.Type.Value == ShaderUniformType.Texture2D)
                    {
                        Skip("material values with nothing to land on");
                        continue;
                    }
                    var c = result.TryGetValue(param.Value, out var known) ? (float4)known : param.Value.Value;
                    result[param.Value] = channels.TryGetValue('\0', out var single)
                        ? new float4(single, c.y, c.z, c.w)
                        : new float4(Channel(channels, 'r', 'x', c.x), Channel(channels, 'g', 'y', c.y),
                            Channel(channels, 'b', 'z', c.z), Channel(channels, 'a', 'w', c.w));
                }
                return result;
            }
            float? strength = null;
            bool? hueSwitch = null;
            float? hue = null, saturation = null;
            foreach (var (property, channels) in properties)
            {
                var kind = MaterialProperty(property);
                if (kind == null)
                {
                    Skip("material values with nothing to land on");
                    continue;
                }
                float Single() => channels.TryGetValue('\0', out var v) ? v : channels.Values.First();
                switch (kind.Value)
                {
                    case MaterialValue.EmissionStrength:
                        strength = Single();
                        break;
                    case MaterialValue.Reflectivity when material is ToonExtendedMaterial reflection:
                        result[reflection.Reflectivity] = Single();
                        result[reflection.MatcapStrength] = Single();
                        break;
                    case MaterialValue.MatcapBlend when material is ToonExtendedMaterial matcap:
                        result[matcap.MatcapBlend] = Single() switch
                        {
                            1f => MatcapBlendMode.Multiply,
                            2f => MatcapBlendMode.Subtract,
                            _ => MatcapBlendMode.Additive,
                        };
                        break;
                    case MaterialValue.HueSwitch:
                        hueSwitch = (hueSwitch ?? true) && Single() > 0.5f;
                        break;
                    case MaterialValue.Hue:
                        hue = Single();
                        break;
                    case MaterialValue.Saturation:
                        saturation = System.Math.Clamp(Single(), -1f, 1f);
                        break;
                    case MaterialValue.HueSaturationValue:
                        if (channels.TryGetValue('r', out var h) || channels.TryGetValue('x', out h))
                            hue = h;
                        if (channels.TryGetValue('g', out var s) || channels.TryGetValue('y', out s))
                            saturation = System.Math.Clamp(s - 1f, -1f, 1f);
                        break;
                    default:
                        if (ColorField(material, kind.Value) is { } color)
                        {
                            var c = result.TryGetValue(color, out var known) ? (colorHDR)known : color.Value;
                            result[color] = new colorHDR(
                                Channel(channels, 'r', 'x', c.r), Channel(channels, 'g', 'y', c.g),
                                Channel(channels, 'b', 'z', c.b), Channel(channels, 'a', 'w', c.a));
                        }
                        else if (FloatField(material, kind.Value) is { } number)
                        {
                            float v = Single();
                            result[number] = kind.Value == MaterialValue.OutlineWidth ? v * 0.01f : v;
                        }
                        else
                        {
                            Skip("material values this material has no place for");
                        }
                        break;
                }
            }
            if (strength is { } k && ColorField(material, MaterialValue.Emission) is { } emission)
            {
                var c = result.TryGetValue(emission, out var known) ? (colorHDR)known : emission.Value;
                result[emission] = new colorHDR(c.r * k, c.g * k, c.b * k, c.a);
            }
            if (material is ToonExtendedMaterial toon)
            {
                if (hueSwitch == false)
                    result[toon.HueShift] = 0f;
                // kept as is, a slider runs it 0 to a full turn and the shader wraps it
                else if (hue is { } turns)
                    result[toon.HueShift] = turns;
                if (saturation is { } amount)
                    result[toon.Saturation] = amount;
            }
            return result;
        }

        private static float Channel(Dictionary<char, float> channels, char a, char b, float current)
            => channels.TryGetValue(a, out var v) || channels.TryGetValue(b, out v) ? v : current;

        private static Sync<colorHDR>? ColorField(MaterialProvider material, MaterialValue kind) => (material, kind) switch
        {
            (ToonExtendedMaterial t, MaterialValue.Albedo) => t.BaseColor,
            (ToonExtendedMaterial t, MaterialValue.Emission) => t.GlowColor,
            (ToonExtendedMaterial t, MaterialValue.Rim) => t.RimColor,
            (ToonExtendedMaterial t, MaterialValue.Outline) => t.OutlineColor,
            (ToonExtendedMaterial t, MaterialValue.Matcap) => t.MatcapTint,
            (LitMaterial m, MaterialValue.Albedo) => m.BaseColor,
            (LitMaterial m, MaterialValue.Emission) => m.GlowColor,
            (LitSpecularMaterial s, MaterialValue.Albedo) => s.BaseColor,
            (LitSpecularMaterial s, MaterialValue.Emission) => s.GlowColor,
            (UnlitMaterial u, MaterialValue.Albedo) => u.BaseColor,
            (PoiyomiFakeShadowMaterial f, MaterialValue.Albedo) => f.ShadowColor,
            _ => null,
        };

        private static Sync<float>? FloatField(MaterialProvider material, MaterialValue kind) => (material, kind) switch
        {
            (ToonExtendedMaterial t, MaterialValue.Metallic) => t.Metallic,
            (ToonExtendedMaterial t, MaterialValue.Smoothness) => t.Smoothness,
            (ToonExtendedMaterial t, MaterialValue.MatcapAlbedoTint) => t.MatcapBaseTint,
            (ToonExtendedMaterial t, MaterialValue.Cutoff) => t.AlphaCutoff,
            (ToonExtendedMaterial t, MaterialValue.OutlineWidth) => t.OutlineWidth,
            (LitMaterial m, MaterialValue.Metallic) => m.Metallic,
            (LitMaterial m, MaterialValue.Smoothness) => m.Smoothness,
            (LitMaterial m, MaterialValue.Cutoff) => m.AlphaCutoff,
            (LitSpecularMaterial s, MaterialValue.Cutoff) => s.AlphaCutoff,
            (UnlitMaterial u, MaterialValue.Cutoff) => u.AlphaCutoff,
            (PoiyomiFakeShadowMaterial f, MaterialValue.Cutoff) => f.AlphaCutoff,
            _ => null,
        };

        // per-surface material list, or the single material when there's no list
        private static List<AssetRef<MaterialAsset>> MaterialSlotsOf(Slot slot)
        {
            var list = new List<AssetRef<MaterialAsset>>();
            if (slot.GetComponent<SkinnedMeshRenderer>() is { } skinned)
            {
                if (skinned.Materials.Count > 0)
                    list.AddRange((IList<AssetRef<MaterialAsset>>)skinned.Materials);
                else
                    list.Add(skinned.Material);
            }
            else if (slot.GetComponent<MeshRenderer>() is { } mesh)
            {
                list.AddRange((IList<AssetRef<MaterialAsset>>)mesh.Materials);
            }
            return list;
        }

        private readonly Dictionary<(MaterialProvider, Slot), MaterialProvider> _ownMaterials = new();

        // materials of the renderer at this path, unshared. one shared with a renderer the change doesnt touch gets
        // copied and the renderer pointed at the copy
        private List<MaterialProvider> OwnMaterials(string path)
            => _nodes.AtPath(path) is { } slot ? OwnMaterials(slot) : new List<MaterialProvider>();

        private List<MaterialProvider> OwnMaterials(Slot slot)
        {
            var list = new List<MaterialProvider>();
            var slots = MaterialSlotsOf(slot);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Target is not MaterialProvider material)
                    continue;
                if (!_ownMaterials.TryGetValue((material, slot), out var own))
                {
                    own = material;
                    if (!slots[i].IsDriven && SharedOutside(material, slot))
                    {
                        own = (MaterialProvider)material.Slot.AttachComponent(material.GetType());
                        own.CopyValues(material);
                        PoiyomiLockedNames.Share(own, material);
                    }
                    _ownMaterials[(material, slot)] = own;
                }
                if (!ReferenceEquals(own, material) && !slots[i].IsDriven)
                    slots[i].Target = own;
                if (!list.Contains(own))
                    list.Add(own);
            }
            return list;
        }

        private bool SharedOutside(MaterialProvider material, Slot owner)
        {
            foreach (var renderer in _model.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (!ReferenceEquals(renderer.Slot, owner) && MaterialSlotsOf(renderer.Slot).Any(m => ReferenceEquals(m.Target, material)))
                    return true;
            foreach (var renderer in _model.GetComponentsInChildren<MeshRenderer>())
                if (!ReferenceEquals(renderer.Slot, owner) && MaterialSlotsOf(renderer.Slot).Any(m => ReferenceEquals(m.Target, material)))
                    return true;
            return false;
        }

        // switch material values, per field on and off values held by a value driver
        private void MaterialValues(UnityPose on, UnityPose off, IField<bool> sw, Slot host)
        {
            var onPaths = MaterialChannels(on);
            var offPaths = MaterialChannels(off);
            foreach (var path in onPaths.Keys.Union(offPaths.Keys).ToList())
            {
                foreach (var material in OwnMaterials(path))
                {
                    var onValues = onPaths.TryGetValue(path, out var a) ? MaterialFieldValues(material, a) : new();
                    var offValues = offPaths.TryGetValue(path, out var b) ? MaterialFieldValues(material, b) : new();
                    foreach (var field in onValues.Keys.Union(offValues.Keys).ToList())
                    {
                        switch (field)
                        {
                            case Sync<colorHDR> color:
                                Switch(color, offValues.TryGetValue(field, out var cOff) ? (colorHDR)cOff : color.Value,
                                    onValues.TryGetValue(field, out var cOn) ? (colorHDR)cOn : color.Value, sw, host);
                                break;
                            case Sync<float> number:
                                Switch(number, offValues.TryGetValue(field, out var fOff) ? (float)fOff : number.Value,
                                    onValues.TryGetValue(field, out var fOn) ? (float)fOn : number.Value, sw, host);
                                break;
                            case Sync<float4> vector:
                                Switch(vector, offValues.TryGetValue(field, out var vOff) ? (float4)vOff : vector.Value,
                                    onValues.TryGetValue(field, out var vOn) ? (float4)vOn : vector.Value, sw, host);
                                break;
                            case Sync<bool> flag:
                                Switch(flag, offValues.TryGetValue(field, out var bOff) ? (bool)bOff : flag.Value,
                                    onValues.TryGetValue(field, out var bOn) ? (bool)bOn : flag.Value, sw, host);
                                break;
                        }
                    }
                }
            }
        }

        // material property action, one value, colour or vector on the named renderer or every renderer
        // scale = position along a slider toggle's range, from the material's own value to the action's
        private void MaterialProperty(UnityNode data, IField<bool> sw, float scale, Slot host)
        {
            var property = data["propertyName"]?.Text;
            if (string.IsNullOrEmpty(property))
                return;
            var channels = new Dictionary<char, float>();
            switch (data["propertyType"]?.Int() ?? 0)
            {
                case 1:
                    {
                        var c = data["valueColor"];
                        channels['r'] = c?["r"]?.Float() ?? 0f;
                        channels['g'] = c?["g"]?.Float() ?? 0f;
                        channels['b'] = c?["b"]?.Float() ?? 0f;
                        channels['a'] = c?["a"]?.Float(1f) ?? 1f;
                        break;
                    }
                case 2:
                case 3:
                    {
                        var v = data["valueVector"];
                        channels['x'] = v?["x"]?.Float() ?? 0f;
                        channels['y'] = v?["y"]?.Float() ?? 0f;
                        channels['z'] = v?["z"]?.Float() ?? 0f;
                        channels['w'] = v?["w"]?.Float() ?? 0f;
                        break;
                    }
                default:
                    channels['\0'] = data["value"]?.Float() ?? 0f;
                    break;
            }
            var properties = new Dictionary<string, Dictionary<char, float>>(StringComparer.Ordinal) { [property] = channels };

            var slots = new List<Slot>();
            if ((data["affectAllMeshes"]?.Int() ?? 0) != 0)
            {
                slots.AddRange(_model.GetComponentsInChildren<SkinnedMeshRenderer>().Select(r => r.Slot));
                slots.AddRange(_model.GetComponentsInChildren<MeshRenderer>().Select(r => r.Slot));
            }
            else if ((Object(data["renderer2"]) ?? Component(data["renderer"])) is { } one)
            {
                slots.Add(one);
            }
            if (slots.Count == 0)
            {
                Skip("material values on renderers not in the package");
                return;
            }
            foreach (var slot in slots.Distinct())
            {
                foreach (var material in OwnMaterials(slot))
                {
                    foreach (var (field, value) in MaterialFieldValues(material, properties))
                    {
                        switch (field)
                        {
                            case Sync<colorHDR> color:
                                {
                                    var rest = color.Value;
                                    var full = (colorHDR)value;
                                    Switch(color, rest, new colorHDR(rest.r + (full.r - rest.r) * scale, rest.g + (full.g - rest.g) * scale,
                                        rest.b + (full.b - rest.b) * scale, rest.a + (full.a - rest.a) * scale), sw, host);
                                    break;
                                }
                            case Sync<float> number:
                                {
                                    float rest = number.Value;
                                    Switch(number, rest, rest + ((float)value - rest) * scale, sw, host);
                                    break;
                                }
                            case Sync<float4> vector:
                                {
                                    var rest = vector.Value;
                                    var full = (float4)value;
                                    Switch(vector, rest, new float4(rest.x + (full.x - rest.x) * scale, rest.y + (full.y - rest.y) * scale,
                                        rest.z + (full.z - rest.z) * scale, rest.w + (full.w - rest.w) * scale), sw, host);
                                    break;
                                }
                            case Sync<bool> flag:
                                Switch(flag, flag.Value, scale >= 0.5f ? (bool)value : flag.Value, sw, host);
                                break;
                        }
                    }
                }
            }
        }

        // rest pose material values, written directly
        private void RestMaterialValues(UnityPose pose)
        {
            foreach (var (path, properties) in MaterialChannels(pose))
            {
                foreach (var material in OwnMaterials(path))
                {
                    foreach (var (field, value) in MaterialFieldValues(material, properties))
                    {
                        switch (field)
                        {
                            case Sync<colorHDR> color: color.Value = (colorHDR)value; break;
                            case Sync<float> number: number.Value = (float)value; break;
                            case Sync<float4> vector: vector.Value = (float4)value; break;
                            case Sync<bool> flag: flag.Value = (bool)value; break;
                        }
                    }
                }
            }
        }

        // animated material channels as tracks, per material field a key per sample with every channel the clip
        // moves on that renderer laid over the fields value
        private void MaterialMotion(UnityAnimationClip clip, AnimationClip ours, List<IField> targets, int frames, Func<int, float> time)
        {
            var curves = clip.Floats.Where(c => c.Attribute.StartsWith("material.", StringComparison.Ordinal)).GroupBy(c => c.Path);
            foreach (var group in curves)
            {
                var materials = OwnMaterials(group.Key);
                foreach (var material in materials)
                {
                    var tracks = new Dictionary<IField, object>();
                    for (int i = 0; i <= frames; i++)
                    {
                        float t = time(i);
                        var properties = new Dictionary<string, Dictionary<char, float>>(StringComparer.Ordinal);
                        foreach (var curve in group)
                        {
                            var (property, channel) = MaterialChannel(curve.Attribute);
                            if (!properties.TryGetValue(property, out var channels))
                                properties[property] = channels = new Dictionary<char, float>();
                            channels[channel] = curve.Sample(t);
                        }
                        foreach (var (field, value) in MaterialFieldValues(material, properties))
                        {
                            // the live animator plays these, a sampled track has no vector kind
                            if (value is float4)
                            {
                                Skip("moving values on this material");
                                continue;
                            }
                            if (!tracks.TryGetValue(field, out var track))
                            {
                                var label = "Material." + tracks.Count;
                                track = value is colorHDR ? ours.AddCurveTrack<colorHDR>(group.Key, label)
                                    : value is bool ? ours.AddCurveTrack<bool>(group.Key, label)
                                    : ours.AddCurveTrack<float>(group.Key, label);
                                tracks[field] = track;
                                targets.Add(field);
                            }
                            if (track is CurveAnimationTrack<colorHDR> colors)
                                colors.AddKey(t, (colorHDR)value);
                            else if (track is CurveAnimationTrack<float> numbers)
                                numbers.AddKey(t, (float)value);
                            else if (track is CurveAnimationTrack<bool> flags)
                                flags.AddKey(t, (bool)value);
                        }
                    }
                }
            }
        }
    }
}
