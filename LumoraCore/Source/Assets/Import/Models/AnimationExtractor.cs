// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Assets.Animation;
using Lumora.Core.Math;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// animation keys are node-local TRS and need no matrix-layout transpose
// model root scaling already applies to position keys - xlinka
internal static class AnimationExtractor
{
    // Assimp's documented fallback when a file has no tick rate
    private const double DefaultTicksPerSecond = 25.0;

    // pure CPU on parsed data, safe off the world thread, touches no data model
    // animations with no usable channel are dropped, not emitted empty
    public static List<AnimationClip> Extract(Assimp.Scene scene)
    {
        var clips = new List<AnimationClip>();
        if (scene == null || !scene.HasAnimations)
        {
            return clips;
        }

        IReadOnlyList<Assimp.Animation> animations = scene.Animations;
        var morphNamesByNode = BuildMorphNameMap(scene);

        for (int a = 0; a < animations.Count; a++)
        {
            var anim = animations[a];
            if (anim == null)
            {
                continue;
            }

            double tps = anim.TicksPerSecond > 0.0 ? anim.TicksPerSecond : DefaultTicksPerSecond;
            string name = string.IsNullOrEmpty(anim.Name) ? $"Animation{a}" : anim.Name;

            // Framerate stays 0 = unspecified, a tick rate isnt an authoring frame rate
            // glTF reports 1000 ticks/s however the clip was keyed, thanks glTF
            var clip = new AnimationClip(name);

            AddNodeChannels(clip, anim, tps);
            AddMorphChannels(clip, anim, tps, morphNamesByNode);

            if (clip.TrackCount == 0)
            {
                continue;
            }

            float declared = (float)(anim.DurationInTicks / tps);
            clip.Duration = declared > 0f ? declared : clip.GetMaxTrackDuration();
            clips.Add(clip);
        }

        return clips;
    }

    private static void AddNodeChannels(AnimationClip clip, Assimp.Animation anim, double tps)
    {
        if (!anim.HasNodeAnimations)
        {
            return;
        }

        IReadOnlyList<Assimp.NodeAnimationChannel> channels = anim.NodeAnimationChannels;
        for (int c = 0; c < channels.Count; c++)
        {
            var channel = channels[c];
            if (channel == null || string.IsNullOrEmpty(channel.NodeName))
            {
                continue;
            }

            if (channel.HasPositionKeys)
            {
                IReadOnlyList<Assimp.VectorKey> keys = channel.PositionKeys;
                if (keys.Count > 0)
                {
                    var track = clip.AddCurveTrack<float3>(channel.NodeName, "Position");
                    for (int k = 0; k < keys.Count; k++)
                    {
                        var key = keys[k];
                        track.AddKey((float)(key.Time / tps),
                            new float3(key.Value.X, key.Value.Y, key.Value.Z),
                            MapInterpolation(key.Interpolation));
                    }
                }
            }

            if (channel.HasRotationKeys)
            {
                IReadOnlyList<Assimp.QuaternionKey> keys = channel.RotationKeys;
                if (keys.Count > 0)
                {
                    var track = clip.AddCurveTrack<floatQ>(channel.NodeName, "Rotation");
                    for (int k = 0; k < keys.Count; k++)
                    {
                        var key = keys[k];
                        track.AddKey((float)(key.Time / tps),
                            new floatQ(key.Value.X, key.Value.Y, key.Value.Z, key.Value.W),
                            MapInterpolation(key.Interpolation));
                    }
                }
            }

            if (channel.HasScalingKeys)
            {
                IReadOnlyList<Assimp.VectorKey> keys = channel.ScalingKeys;
                if (keys.Count > 0)
                {
                    var track = clip.AddCurveTrack<float3>(channel.NodeName, "Scale");
                    for (int k = 0; k < keys.Count; k++)
                    {
                        var key = keys[k];
                        track.AddKey((float)(key.Time / tps),
                            new float3(key.Value.X, key.Value.Y, key.Value.Z),
                            MapInterpolation(key.Interpolation));
                    }
                }
            }
        }
    }

    private static void AddMorphChannels(AnimationClip clip, Assimp.Animation anim, double tps,
        Dictionary<string, List<string>> morphNamesByNode)
    {
        if (anim.MeshMorphAnimationChannelCount == 0)
        {
            return;
        }

        IReadOnlyList<Assimp.MeshMorphAnimationChannel> channels = anim.MeshMorphAnimationChannels;
        for (int c = 0; c < channels.Count; c++)
        {
            var channel = channels[c];
            if (channel == null || !channel.HasMeshMorphKeys || string.IsNullOrEmpty(channel.Name))
            {
                continue;
            }

            morphNamesByNode.TryGetValue(channel.Name, out var shapeNames);

            IReadOnlyList<Assimp.MeshMorphKey> keys = channel.MeshMorphKeys;
            var tracks = new Dictionary<int, CurveAnimationTrack<float>>();

            for (int k = 0; k < keys.Count; k++)
            {
                var key = keys[k];
                IReadOnlyList<int> values = key.Values;
                IReadOnlyList<double> weights = key.Weights;
                if (values == null || weights == null)
                {
                    continue;
                }

                int pairs = values.Count < weights.Count ? values.Count : weights.Count;
                float time = (float)(key.Time / tps);

                for (int p = 0; p < pairs; p++)
                {
                    int targetIndex = values[p];
                    if (targetIndex < 0)
                    {
                        continue;
                    }

                    if (!tracks.TryGetValue(targetIndex, out var track))
                    {
                        // same naming as the mesh decoder's blend shapes so the property resolves against
                        // SkinnedMeshRenderer.BlendShapeNames
                        string shapeName = (shapeNames != null && targetIndex < shapeNames.Count)
                            ? shapeNames[targetIndex]
                            : $"Morph{targetIndex}";
                        track = clip.AddCurveTrack<float>(channel.Name, $"BlendShape.{shapeName}");
                        tracks[targetIndex] = track;
                    }

                    track.AddKey(time, (float)weights[p]);
                }
            }
        }
    }

    // node name -> blend shape names, same naming as the mesh decoder incl the MorphN fallback so morph track
    // properties match the renderer
    private static Dictionary<string, List<string>> BuildMorphNameMap(Assimp.Scene scene)
    {
        var map = new Dictionary<string, List<string>>();
        if (!scene.HasMeshes)
        {
            return map;
        }
        CollectMorphNames(scene.RootNode, scene, map);
        return map;
    }

    private static void CollectMorphNames(Assimp.Node? node, Assimp.Scene scene,
        Dictionary<string, List<string>> map)
    {
        if (node == null)
        {
            return;
        }

        if (node.HasMeshes && !string.IsNullOrEmpty(node.Name) && !map.ContainsKey(node.Name))
        {
            IReadOnlyList<int> meshIndices = node.MeshIndices;
            for (int i = 0; i < meshIndices.Count; i++)
            {
                int meshIndex = meshIndices[i];
                if (meshIndex < 0 || meshIndex >= scene.MeshCount)
                {
                    continue;
                }
                var mesh = scene.Meshes[meshIndex];
                if (mesh == null || !mesh.HasMeshAnimationAttachments)
                {
                    continue;
                }

                IReadOnlyList<Assimp.MeshAnimationAttachment> attachments = mesh.MeshAnimationAttachments;
                var names = new List<string>(attachments.Count);
                for (int a = 0; a < attachments.Count; a++)
                {
                    names.Add(string.IsNullOrEmpty(attachments[a].Name) ? $"Morph{a}" : attachments[a].Name);
                }
                map[node.Name] = names;
                break;
            }
        }

        foreach (var child in node.Children)
        {
            CollectMorphNames(child, scene, map);
        }
    }

    // Assimp has no tangent data ffs so cubic-spline keys import as linear, no invented tangents. logged once per clip
    private static KeyframeInterpolation MapInterpolation(Assimp.AnimationInterpolation interpolation)
    {
        switch (interpolation)
        {
            case Assimp.AnimationInterpolation.Step:
                return KeyframeInterpolation.Step;
            case Assimp.AnimationInterpolation.CubicSpline:
                if (!_warnedCubic)
                {
                    _warnedCubic = true;
                    Logger.Warn("AnimationExtractor: cubic-spline keys imported as linear - the model parser does not expose tangents");
                }
                return KeyframeInterpolation.Linear;
            default:
                return KeyframeInterpolation.Linear;
        }
    }

    private static bool _warnedCubic;
}
