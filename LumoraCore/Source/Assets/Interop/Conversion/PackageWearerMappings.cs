// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK6(Dictionary<string, string> aliases)
    {
        aliases["AvatarUserRootOverrideAssigner"] = "HolderViewOverride";

        Carried.Add("AvatarObjectSlot");

        // wearer into the user refs a part reads it through, wearer voice into a ref that listens to it
        // ApplyK6 skips audio outputs, ours plays the voice from the head
        aliases["AvatarUserReferenceAssigner"] = "WearerReferences";
        aliases["AvatarVoiceSourceAssigner"] = "WearerVoiceReference";

        // AvatarAssembler already creates index fingertip probes
        // FinishTouchTips removes duplicates before they can press twice - xlinka
        aliases["TipTouchSource"] = "FingertipProbe";
        // fingers, AvatarEquipManager.EnsureHandPoser puts a HandPoseDriver and HandPoseBinder on each wrist of a worn rig
        Carried.Add("HandPoser");
        Carried.Add("AvatarHandDataAssigner");
        // hand haptics relay, our touch controls buzz the toucher's controller directly
        Carried.Add("VibrationDeviceRelay");
        // eyes and mouth, eye manager into our blink, gaze and eye drivers in FinishEyes, mouth into
        // MouthExpressionDriver, both read the wearers tracking
        Carried.Add("AvatarEyeDataSourceAssigner");
        Carried.Add("AvatarMouthDataSourceAssigner");
        // equip events already reach every part under a worn avatar via AvatarSocket.ForeachObjectComponent, the
        // forwarder does nothing here
        Carried.Add("AvatarObjectComponentProxy");
        // we draw the nameplate, name, badges, live mark and viewer visibility settings in NameplateManager and
        // NameplateBadges, package plate fillers have nothing to fill
        Carried.Add("AvatarNameTagAssigner");
        Carried.Add("AvatarBadgeManager");
        Carried.Add("AvatarNameplateVisibilityDriver");
        Carried.Add("AvatarLiveIndicator");
        // away, our nameplate shows it via NameplateActivity from User.IsPresent. the body doesnt go dark like in the package
        Carried.Add("SimpleAwayIndicator");
        // imported avatars are protected for the importer, see ItemSeals.ProtectImported
        Carried.Add("SimpleAvatarProtection");
        // walking, AvatarIK steps the feet itself in BipedGait, measured off the rig. package walk feet, hands and
        // body colliders arent read
        Carried.Add("LocomotionAnimationBodyCollider");
        Carried.Add("LocomotionAnimationColliderBlock");
        Carried.Add("LocomotionAnimationFeetMetrics");
        Carried.Add("LocomotionAnimationHandMetrics");
        Carried.Add("LocomotionAnimationConfiguration");
        // wrist panels sit over the tracked hand on any avatar via PanelPlacement, a creators own spot for them isnt read
        Carried.Add("AvatarFacetAnchor");
        // an avatar worn from the world goes on where the wearer stands, the package moves the wearer to the avatar instead
        Carried.Add("AvatarUserPositioner");
        // marks parts saved as one avatar, our avatar root does that in FinishAvatar
        Carried.Add("AvatarGroup");
    }
}

public static partial class PackageMemberMapper
{
    private const string HandledK6 = "\u0000k6";

    static partial void MemberAliasesK6(Dictionary<string, Dictionary<string, string>> table)
    {
        table["HolderViewOverride"] = new(StringComparer.Ordinal)
        {
            ["Override"] = "Target",
            ["Node"] = "Mode",
            // equipping handle, folded into the components own slot in AliasesK6
            ["_equippingSlot"] = HandledK6,
        };
        // listed refs are fields, joined one by one in ApplyK6. the mode is a switch here
        table["WearerReferences"] = new(StringComparer.Ordinal)
        {
            ["AssignMode"] = HandledK6,
            ["References"] = HandledK6,
        };
        table["WearerVoiceReference"] = new(StringComparer.Ordinal)
        {
            ["TargetReference"] = "Target",
        };
        // WearerReferences fills the probe owner on equip
        // probes only read the nearest hit - xlinka
        table["FingertipProbe"] = new(StringComparer.Ordinal)
        {
            ["AutoUpdateUser"] = "Owner",
            ["Offset"] = "TipOffset",
            ["Direction"] = "TipAxis",
            ["TouchDistance"] = HandledK6,
            ["MaxDistance"] = HandledK6,
            ["UseUserSpaceForDistance"] = HandledK6,
            ["MaxTouchPenetrationDistance"] = HandledK6,
            ["CustomFilter"] = HandledK6,
        };
    }

    static partial void ApplyK6(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        switch (component)
        {
            case Components.Avatar.AvatarPoseDriver pose:
                pose.FrameTurn.Value = PackageHandedness.TrackingFrame;
                break;
            case Components.Avatar.WearerReferences wearer:
                // whitelist names the refs to fill, the blacklist scan fills every one under the slot except those named
                wearer.AllUnderSlot.Value = (data.TryGetNode("AssignMode") as DataTreeDictionary)?.TryGetNode("Data")
                    is DataTreeValue { Value: "AutoscanWithBlacklist" };
                WorldK3.JoinDriveList(wearer, data, "References", queueReference);
                break;
            case Components.Touch.FingertipProbe tip when data.TryGetNode("TouchDistance") != null:
                ApplyTouchTipK6(tip, data);
                break;
            case Components.Avatar.WearerVoiceReference voice
                when (data.TryGetNode("TargetReference") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string id }
                    && id.Length > 0 && !IsNullId(id):
                // into an audio output it would play the voice twice over ours from the head, so that output stays
                // silent and the ref goes
                // a lip sync analyser hears the wearer on its own
                queueReference(new WearerVoiceTargetK6(voice), id);
                break;
        }
    }

    // reach cap, past this it isn't a touch point. the package's unlimited reach stops here
    private const float TouchReachCapK6 = 10f;

    // convert touch reach to metres using slot scale or user scale 1
    // an unassigned hand cannot press a PlungerButton - xlinka
    private static void ApplyTouchTipK6(Components.Touch.FingertipProbe tip, DataTreeDictionary data)
    {
        tip.TrackRigFingertip.Value = false;
        tip.TipSlot.Target = tip.Slot;
        tip.Hand.Value = Lumora.Core.Input.Chirality.None;
        float touch = WorldK1.Number(data, "TouchDistance") ?? 0.05f;
        float reach = WorldK1.Number(data, "MaxDistance") ?? 0.1f;
        if (WorldK1.Stored(data, "UseUserSpaceForDistance") is DataTreeValue { Value: false } && tip.Slot != null)
        {
            var size = tip.Slot.GlobalScale;
            float scale = (MathF.Abs(size.x) + MathF.Abs(size.y) + MathF.Abs(size.z)) / 3f;
            if (float.IsFinite(scale) && scale > 0f)
            {
                touch *= scale;
                reach = reach >= float.MaxValue ? reach : reach * scale;
            }
        }
        if (!float.IsFinite(touch) || touch < 0f)
            touch = 0.05f;
        tip.MaxPenetration.Value = MathF.Min(touch, TouchReachCapK6);
        tip.HoverMargin.Value = float.IsFinite(reach) ? System.Math.Clamp(reach - touch, 0f, TouchReachCapK6) : TouchReachCapK6;
    }

    // resolve the voice member or its owner after the import joins references - xlinka
    private sealed class WearerVoiceTargetK6 : IMemberOwnerReference
    {
        private readonly Components.Avatar.WearerVoiceReference _voice;

        public WearerVoiceTargetK6(Components.Avatar.WearerVoiceReference voice) => _voice = voice;

        public RefID Value { get => default; set { } }
        public IWorldElement Target { get => null!; set { } }
        public IWorldElement RawTarget => null!;
        public Type TargetType => typeof(IWorldElement);
        public ReferenceState State => default;
        public void Clear() { }

        public bool TrySet(IWorldElement target)
        {
            bool ours = (target as Networking.Sync.SyncElement)?.Parent is Components.Audio.AudioOutput
                || target is Components.Avatar.LipSyncAnalyzer;
            if (ours && !_voice.IsDestroyed)
                _voice.Destroy();
            return true;
        }
    }
}
