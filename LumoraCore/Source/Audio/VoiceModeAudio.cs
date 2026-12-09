// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Audio;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Audio;

public sealed class VoiceModeAudio : SyncElement
{
    public const float WhisperMinDistance = 1.125f;
    public const float WhisperMaxDistance = 1.25f;

    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<float> Volume = new(1f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance = new(1f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance = new(500f);
    [OldName("RollOffMode")]
    public readonly Sync<AudioRolloffCurve> RolloffMode = new(AudioRolloffCurve.LogarithmicFadeOff);
    [OldName("DistanceSpace")]
    public readonly Sync<AudioRangeSpace> RangeSpace = new(AudioRangeSpace.Local);
    [OldName("MinScale")]
    public readonly Sync<float> MinRangeScale = new(1f);
    [OldName("MaxScale")]
    public readonly Sync<float> MaxRangeScale = new(float.PositiveInfinity);
    public readonly Sync<bool> Spatialize = new(true);
    public readonly Sync<float> SpatialBlend = new(1f);
    [OldName("Doppler")]
    public readonly Sync<float> DopplerLevel = new(0f);
    [OldName("IgnoreAudioEffects")]
    public readonly Sync<bool> BypassEffects = new(false);

    [OldName("AllowLocallyIgnoringAudioEffects")]
    public readonly Sync<bool> LocalBypassAllowed = new(false);

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void ApplyPreset(VoiceMode mode)
    {
        switch (mode)
        {
            case VoiceMode.Whisper:
                Set(0.75f, WhisperMinDistance, WhisperMaxDistance, AudioRolloffCurve.Linear,
                    AudioRangeSpace.Global, spatialize: true, blend: 1f, ignoreEffects: true,
                    allowLocalIgnore: true);
                break;
            case VoiceMode.Shout:
                Set(1f, 1f, 100f, AudioRolloffCurve.Linear, AudioRangeSpace.Local,
                    spatialize: true, blend: 1f, ignoreEffects: false, allowLocalIgnore: false);
                break;
            case VoiceMode.Broadcast:
                Set(1f, 100000f, 100000f, AudioRolloffCurve.Linear, AudioRangeSpace.Global,
                    spatialize: false, blend: 0f, ignoreEffects: false, allowLocalIgnore: false);
                break;
            default:
                // full level out to 2 m, conversation width, log falloff past that
                Set(1f, 2f, 500f, AudioRolloffCurve.LogarithmicFadeOff, AudioRangeSpace.Local,
                    spatialize: true, blend: 1f, ignoreEffects: false, allowLocalIgnore: false);
                break;
        }
    }

    private void Set(float volume, float minDistance, float maxDistance, AudioRolloffCurve rolloff,
        AudioRangeSpace space, bool spatialize, float blend, bool ignoreEffects, bool allowLocalIgnore)
    {
        Volume.Value = volume;
        MinDistance.Value = minDistance;
        MaxDistance.Value = maxDistance;
        RolloffMode.Value = rolloff;
        RangeSpace.Value = space;
        MinRangeScale.Value = 1f;
        MaxRangeScale.Value = float.PositiveInfinity;
        Spatialize.Value = spatialize;
        SpatialBlend.Value = blend;
        DopplerLevel.Value = 0f;
        BypassEffects.Value = ignoreEffects;
        LocalBypassAllowed.Value = allowLocalIgnore;
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Volume", Volume.Save(control));
        dictionary.Add("MinDistance", MinDistance.Save(control));
        dictionary.Add("MaxDistance", MaxDistance.Save(control));
        dictionary.Add("RolloffMode", RolloffMode.Save(control));
        dictionary.Add("RangeSpace", RangeSpace.Save(control));
        dictionary.Add("MinRangeScale", MinRangeScale.Save(control));
        dictionary.Add("MaxRangeScale", MaxRangeScale.Save(control));
        dictionary.Add("Spatialize", Spatialize.Save(control));
        dictionary.Add("SpatialBlend", SpatialBlend.Save(control));
        dictionary.Add("DopplerLevel", DopplerLevel.Save(control));
        dictionary.Add("BypassEffects", BypassEffects.Save(control));
        dictionary.Add("LocalBypassAllowed", LocalBypassAllowed.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        LoadMember(dictionary, "Volume", Volume, control);
        LoadMember(dictionary, "MinDistance", MinDistance, control);
        LoadMember(dictionary, "MaxDistance", MaxDistance, control);
        LoadMember(dictionary, "RolloffMode", RolloffMode, control, "RollOffMode");
        LoadMember(dictionary, "RangeSpace", RangeSpace, control, "DistanceSpace");
        LoadMember(dictionary, "MinRangeScale", MinRangeScale, control, "MinScale");
        LoadMember(dictionary, "MaxRangeScale", MaxRangeScale, control, "MaxScale");
        LoadMember(dictionary, "Spatialize", Spatialize, control);
        LoadMember(dictionary, "SpatialBlend", SpatialBlend, control);
        LoadMember(dictionary, "DopplerLevel", DopplerLevel, control, "Doppler");
        LoadMember(dictionary, "BypassEffects", BypassEffects, control, "IgnoreAudioEffects");
        LoadMember(dictionary, "LocalBypassAllowed", LocalBypassAllowed, control, "AllowLocallyIgnoringAudioEffects");
    }

    public override object? GetValueAsObject() => Volume.Value;

    private static void LoadMember(DataTreeDictionary dictionary, string name, SyncElement member, LoadControl control,
        string? oldName = null)
    {
        if ((dictionary.TryGetNode(name) ?? (oldName != null ? dictionary.TryGetNode(oldName) : null)) is { } child)
            member.Load(child, control);
    }
}
