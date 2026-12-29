// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Audio;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Logging;
using GroupKind = Lumora.Core.Audio.AudioMixGroup;
using SpaceKind = Lumora.Core.Audio.AudioRangeSpace;

namespace Lumora.Core.Assets.Interop.Unity;

// Gain = dB over a default of 10, 10 is full volume. Near 0 would be infinite at centre so fade starts a metre out
// distances are world metres. Doppler off, tracked bodies would warble like shit -xlinka
public static partial class UnityAvatarBuilder
{
    private const int AudioSourceClass = 82;
    private const int ScriptClass = 114;

    // spatial script's default gain, equals our full volume
    private const float DefaultSpatialGain = 10f;

    private sealed class AudioSet
    {
        public readonly List<(UnityNodeRef Node, UnityDocument Source)> Sources = new();
        public readonly List<(UnityNodeRef Node, UnityDocument Settings)> Spatial = new();
        // package clip guid -> stored uri, and the file name in the project
        public readonly Dictionary<string, Uri> Stored = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly ConditionalWeakTable<UnityImportCandidate, AudioSet> AudioSets = new();

    // true = straight or inverse-distance rolloff. false = fitted custom curve, MaxDistance only
    private static readonly ConditionalWeakTable<AudioOutput, StrongBox<bool>> OwnDistances = new();

    internal static bool CollectAudio(UnityImportCandidate candidate, UnityDocument d, UnityNodeRef node)
    {
        if (d.Stripped)
            return false;
        if (d.ClassId == AudioSourceClass)
        {
            AudioSets.GetOrCreateValue(candidate).Sources.Add((node, d));
            return true;
        }
        if (d.ClassId == ScriptClass && IsSpatialAudio(d))
        {
            AudioSets.GetOrCreateValue(candidate).Spatial.Add((node, d));
            return true;
        }
        return false;
    }

    internal static bool IsSpatialAudio(UnityDocument d)
        => d["Gain"] != null && d["Far"] != null && d["Near"] != null && d["EnableSpatialization"] != null;

    internal static int AudioSourceCount(UnityImportCandidate candidate)
        => AudioSets.TryGetValue(candidate, out var set) ? set.Sources.Count : 0;

    // off the world thread, before the build. all clips, animator sound states pick clips no source starts with
    internal static async Task StoreAudioAsync(UnityPackageArchive archive, UnityImportCandidate candidate, LocalDB? localDB)
    {
        if (!AudioSets.TryGetValue(candidate, out var set) || set.Sources.Count == 0)
            return;
        var wanted = archive.ByGuid.Values
            .Where(a => a.File != null && AudioDecoders.IsSupportedExtension(a.Extension) && !set.Stored.ContainsKey(a.Guid))
            .ToList();
        if (wanted.Count == 0)
            return;
        var stored = await Task.Run(async () =>
        {
            var done = new List<(string Guid, Uri Uri, string Name)>();
            foreach (var asset in wanted)
            {
                try
                {
                    string? uri = localDB != null ? await localDB.ImportLocalAssetAsync(asset.File!, LocalDB.ImportLocation.Copy).ConfigureAwait(false) : null;
                    done.Add((asset.Guid, new Uri(string.IsNullOrEmpty(uri) ? asset.File! : uri), asset.Name));
                }
                catch (Exception ex)
                {
                    Logger.Warn($"UnityPackage: the clip {asset.Path} could not be stored: {ex.Message}");
                }
            }
            return done;
        }).ConfigureAwait(false);
        lock (set)
            foreach (var (guid, uri, name) in stored)
            {
                set.Stored[guid] = uri;
                set.Names[guid] = name;
            }
    }

    internal static Component? AudioEnabledTarget(Slot slot) => slot.GetComponent<AudioCuePlayer>();

    internal static Sync<float>? AudioField(Slot slot, string attribute)
    {
        var cue = slot.GetComponent<AudioCuePlayer>();
        if (cue == null)
            return null;
        switch (attribute)
        {
            case "m_Volume":
                return cue.Volume;
            case "m_Pitch":
                return cue.Pitch;
            case "MinDistance":
            case "MaxDistance":
                {
                    var output = slot.GetComponent<AudioOutput>();
                    if (output == null || !OwnDistances.TryGetValue(output, out var straight))
                        return null;
                    if (attribute == "MaxDistance")
                        return output.MaxDistance;
                    return straight.Value ? output.MinDistance : null;
                }
            default:
                return null;
        }
    }

    // one sound source on slot: a cue player and the output it plays through, set from the source's file values and
    // the spatial settings beside it. the world import builds its sources the same way
    internal static AudioCuePlayer SoundOn(Slot slot, UnityDocument doc, UnityDocument? spatial, IAssetProvider<AudioClip>? clip)
    {
        var cue = slot.AttachComponent<AudioCuePlayer>();
        var output = slot.AttachComponent<AudioOutput>();
        output.Source.Target = cue;
        if (clip != null)
            cue.Clip.Target = clip;
        cue.Volume.Value = System.Math.Clamp(doc["m_Volume"]?.Float(1f) ?? 1f, 0f, 1f);
        float pitch = doc["m_Pitch"]?.Float(1f) ?? 1f;
        cue.Pitch.Value = System.Math.Clamp(MathF.Abs(pitch), 0.05f, 4f);
        cue.Loop.Value = (doc["Loop"]?.Int() ?? 0) != 0;
        cue.PlayOnEnable.Value = (doc["m_PlayOnAwake"]?.Int(1) ?? 1) != 0;
        cue.Enabled.Value = (doc["m_Enabled"]?.Int(1) ?? 1) != 0;

        float blend = System.Math.Clamp(FirstKey(doc["panLevelCustomCurve"]) ?? 1f, 0f, 1f);
        bool spatialize = blend > 0f && (spatial == null || (spatial["EnableSpatialization"]?.Int(1) ?? 1) != 0);
        output.SpatialBlend.Value = blend;
        output.Spatialize.Value = spatialize;
        output.DopplerLevel.Value = 0f;
        output.MixGroup.Value = GroupKind.Effects;
        output.RangeSpace.Value = SpaceKind.Global;
        int unityPriority = System.Math.Clamp(doc["Priority"]?.Int(128) ?? 128, 0, 256);
        output.Priority.Value = 256 - unityPriority;

        float gain = spatial?["Gain"]?.Float(DefaultSpatialGain) ?? DefaultSpatialGain;
        float volume = MathF.Pow(10f, (gain - DefaultSpatialGain) / 20f);
        if ((doc["Mute"]?.Int() ?? 0) != 0)
            volume = 0f;
        output.Volume.Value = System.Math.Clamp(volume, 0f, 1f);

        bool ownCurve = spatial == null || (spatial["UseAudioSourceVolumeCurve"]?.Int() ?? 0) != 0;
        if (ownCurve)
        {
            float min = MathF.Max(doc["MinDistance"]?.Float(1f) ?? 1f, 0f);
            float max = MathF.Max(doc["MaxDistance"]?.Float(500f) ?? 500f, 0.01f);
            int mode = doc["rolloffMode"]?.Int() ?? 0;
            bool straight = mode != 2;
            if (mode == 2)
                min = HalfDistance(doc["rolloffCustomCurve"], max) * 0.5f;
            output.RolloffMode.Value = mode switch
            {
                1 => AudioRolloffCurve.Linear,
                2 => AudioRolloffCurve.LogarithmicFadeOff,
                _ => AudioRolloffCurve.Logarithmic,
            };
            output.MinDistance.Value = MathF.Max(min, 0.001f);
            output.MaxDistance.Value = max;
            OwnDistances.AddOrUpdate(output, new StrongBox<bool>(straight));
        }
        else
        {
            float near = MathF.Max(spatial!["Near"]?.Float() ?? 0f, 0f);
            float far = MathF.Max(spatial["Far"]?.Float(40f) ?? 40f, 0.01f);
            float radius = MathF.Max(spatial["VolumetricRadius"]?.Float() ?? 0f, 0f);
            float min = near + radius;
            if (min <= 0f)
                min = MathF.Min(1f, far * 0.25f);
            output.RolloffMode.Value = AudioRolloffCurve.LogarithmicFadeOff;
            output.MinDistance.Value = MathF.Min(min, far);
            output.MaxDistance.Value = far;
        }
        return cue;
    }

    // AudioSource stores its spatial blend as the first key of this curve, for fucks sake
    private static float? FirstKey(UnityNode? curve)
        => curve?["m_Curve"] is UnitySeq { Items.Count: > 0 } keys ? keys.Items[0]["value"]?.Float(1f) : null;

    // where a custom rolloff curve, 0..1 of MaxDistance, first drops to half, in metres
    private static float HalfDistance(UnityNode? curve, float max)
    {
        if (curve?["m_Curve"] is not UnitySeq { Items.Count: > 0 } keys)
            return max * 0.5f;
        float lastTime = 0f, lastValue = 1f;
        bool first = true;
        foreach (var key in keys.Items)
        {
            float time = key["time"]?.Float() ?? 0f;
            float value = key["value"]?.Float(1f) ?? 1f;
            if (value <= 0.5f)
            {
                if (first || value >= lastValue)
                    return MathF.Max(time * max, 0.01f);
                float t = lastTime + (time - lastTime) * (lastValue - 0.5f) / (lastValue - value);
                return MathF.Max(t * max, 0.01f);
            }
            lastTime = time;
            lastValue = value;
            first = false;
        }
        return max * 0.5f;
    }

    private sealed partial class FeatureBuilder
    {
        private Slot? _audioClips;
        private readonly Dictionary<string, StaticAudioClip?> _clipProviders = new(StringComparer.OrdinalIgnoreCase);

        // before the menu and animator, so their curves find these sources
        public void Audio()
        {
            if (!AudioSets.TryGetValue(_candidate, out var set) || set.Sources.Count == 0)
                return;
            int built = 0, silent = 0;
            foreach (var (node, doc) in set.Sources)
            {
                try
                {
                    var cue = BuildSound(set, node, doc);
                    if (cue == null)
                        continue;
                    built++;
                    if (cue.Clip.Target == null)
                        silent++;
                }
                catch (Exception ex)
                {
                    Skip("broken sound sources");
                    Logger.Warn($"UnityPackage: the sound on '{node.Name}' could not be built: {ex.Message}");
                }
            }
            if (built > 0)
                _result.Notes.Add((built == 1 ? "1 sound source on its object" : $"{built} sound sources on their objects") + (silent > 0 ? $" ({silent} without a clip in the package)" : "") + ".");
        }

        public IAssetProvider<AudioClip>? AudioClipFor(string? guid)
        {
            if (string.IsNullOrEmpty(guid))
                return null;
            if (_clipProviders.TryGetValue(guid, out var known))
                return known is { IsDestroyed: false } ? known : null;
            StaticAudioClip? provider = null;
            if (AudioSets.TryGetValue(_candidate, out var set))
            {
                Uri? uri;
                string? name;
                lock (set)
                {
                    set.Stored.TryGetValue(guid, out uri);
                    set.Names.TryGetValue(guid, out name);
                }
                if (uri != null)
                {
                    _audioClips ??= _model.FindChild("Audio Clips", recursive: false) ?? _model.AddSlot("Audio Clips");
                    var holder = _audioClips.AddSlot(string.IsNullOrEmpty(name) ? guid : name);
                    provider = holder.AttachComponent<StaticAudioClip>();
                    provider.URL.Value = uri;
                }
            }
            _clipProviders[guid] = provider;
            return provider;
        }

        // cue player for the AudioSource at a path under the avatar root
        // a state from a controller merged under some object gives the path from that object, so a path that doesn't
        // resolve from the root is matched against the end of each source's path
        public AudioCuePlayer? AudioCueAt(string path)
        {
            if (_nodes.AtPath(path)?.GetComponent<AudioCuePlayer>() is { } cue)
                return cue;
            if (string.IsNullOrEmpty(path))
                return null;
            AudioCuePlayer? found = null;
            foreach (var candidate in _model.GetComponentsInChildren<AudioCuePlayer>())
            {
                if (!EndsWithPath(candidate.Slot, path))
                    continue;
                if (found != null)
                    return null;
                found = candidate;
            }
            return found;
        }

        // slot names read upward end with the path's names
        private static bool EndsWithPath(Slot slot, string path)
        {
            var names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var current = slot;
            for (int i = names.Length - 1; i >= 0; i--)
            {
                if (current == null || current.SlotName.Value != names[i])
                    return false;
                current = current.Parent;
            }
            return true;
        }

        private AudioCuePlayer? BuildSound(AudioSet set, UnityNodeRef node, UnityDocument doc)
        {
            var slot = _nodes.Resolve(node);
            if (slot == null)
            {
                Skip("sounds on objects not in the package");
                return null;
            }
            var spatial = set.Spatial.FirstOrDefault(s => ReferenceEquals(s.Node, node) || SameObject(s.Settings, doc)).Settings;
            return SoundOn(slot, doc, spatial, AudioClipFor(doc["m_audioClip"]?.Ref.Guid));
        }

        private static bool SameObject(UnityDocument a, UnityDocument b)
        {
            long ga = a["m_GameObject"]?.Ref.FileId ?? 0;
            return ga != 0 && ga == (b["m_GameObject"]?.Ref.FileId ?? 0);
        }
    }
}
