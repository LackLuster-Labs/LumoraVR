// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    // package names on the left, ours on the right - xlinka
    static partial void AliasesNames(Dictionary<string, string> aliases)
    {
        aliases["ColliderUserTracker"] = "ColliderOccupancy";
        aliases["TrackedDevicePositioner"] = "TrackedDeviceDriver";
        aliases["ValueGraphRecorder"] = "ValuePlotter";
        aliases["CirclePointGenerator"] = "RingPointSource";
        aliases["CommonSpawnArea"] = "SpawnZone";
        aliases["TransformStreamDriver"] = "StreamedTransform";
        aliases["ConstantCharacterControllerModifier"] = "ConstantMovementModifier";
        aliases["DynamicBoneChain"] = "SpringChain";
        aliases["DynamicBoneSphereCollider"] = "SpringSphereCollider";
        aliases["DynamicBoneCapsuleCollider"] = "SpringCapsuleCollider";
        aliases["DynamicBoneBoxCollider"] = "SpringBoxCollider";
        aliases["DynamicBonePlaneCollider"] = "SpringPlaneCollider";
        aliases["DynamicBonePlayerColliders"] = "SpringPlayerColliders";
        aliases["CircleAligner"] = "ArrangeInRing";
        aliases["SphereAligner"] = "ArrangeOnSphere";
        aliases["AxisAligner"] = "ArrangeInLine";
        aliases["ObjectGridAligner"] = "ArrangeInGrid";
        aliases["CurrentDateTimeTextDriver"] = "ClockText";
        aliases["StringConcatenationDriver"] = "JoinText";
        aliases["TextCountdownClock"] = "CountdownText";
        aliases["ValueTextFormatDriver"] = "ValueToText";
        aliases["UVAtlasAnimator"] = "AtlasFrameDriver";
        aliases["CopyGlobalTransform"] = "CopyWorldTransform";
        aliases["RelativePositioner"] = "RelativePlacement";
        aliases["ValueMultiDriver"] = "ValueFanOut";
        aliases["ReferenceMultiDriver"] = "ReferenceFanOut";
        aliases["MultiValueTextFormatDriver"] = "ValuesToText";
        aliases["ButtonPlaybackAction"] = "PressPlayback";
        aliases["ButtonPlaybackSeeker"] = "PressSeek";
        aliases["PlaybackStateDriver"] = "PlaybackFlags";
        aliases["PlaybackSynchronizer"] = "PlaybackFollower";
        aliases["PlaybackPositionDriver"] = "PlaybackTimeDriver";
        aliases["StoppedPlayableCleaner"] = "DiscardWhenStopped";
        aliases["AvatarAudioOutputManager"] = "AvatarVoiceOutput";
        aliases["AvatarAudioConfiguration"] = "AvatarVoiceSettings";
        aliases["AvatarVoiceInfo"] = "AvatarVoiceSource";
        aliases["ButtonAudioClipPlayer"] = "PressPlayClip";
        aliases["GrabValueSet"] = "GrabSetValue";
        aliases["GrabReferenceSet"] = "GrabSetReference";
        aliases["DestroyBlock"] = "DestroyGuard";
        aliases["DuplicateBlock"] = "DuplicateGuard";
        aliases["GrabBlock"] = "GrabGuard";
        aliases["SearchBlock"] = "SearchStop";
        aliases["InteractionLaser"] = "InteractionBeam";
        aliases["LocomotionAnimationSuppressor"] = "WalkAnimationHold";
        aliases["GrabTransformReset"] = "GrabReturnHome";
        aliases["SimpleUserSpawn"] = "UserSpawnPoint";
    }
}
