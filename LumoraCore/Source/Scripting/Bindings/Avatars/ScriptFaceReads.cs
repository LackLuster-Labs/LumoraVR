// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Scripting;

// drives read these every frame so the face parts found under a worn avatar are cached until its tree changes -xlinka
internal static class ScriptFaceReads
{
    private sealed class Parts
    {
        public int Epoch = -1;
        public LipSyncAnalyzer? Voice;
        public BlinkDriver? Lids;
        public EyeGazeDriver? Gaze;
    }

    private static readonly ConditionalWeakTable<Slot, Parts> s_parts = new();

    public static Slot? WornAvatar(ScriptContext ctx, User? user)
    {
        if (!ScriptReads.Visible(ctx, user) || ScriptReads.RootOf(user) is not { } root)
            return null;
        return root.GetRegisteredComponent<AvatarEquipManager>()?.EquippedAvatar is { IsDestroyed: false } avatar ? avatar : null;
    }

    private static Parts? PartsOf(Slot? avatar)
    {
        if (avatar == null || avatar.IsDestroyed)
            return null;
        var parts = s_parts.GetOrCreateValue(avatar);
        int epoch = Slot.StructureEpoch;
        if (parts.Epoch != epoch)
        {
            parts.Epoch = epoch;
            parts.Voice = OwnParts.Component<LipSyncAnalyzer>(avatar);
            parts.Lids = OwnParts.Component<BlinkDriver>(avatar);
            parts.Gaze = OwnParts.Component<EyeGazeDriver>(avatar);
        }
        return parts;
    }

    public static LipSyncAnalyzer? Voice(Slot? avatar) => PartsOf(avatar)?.Voice is { IsDestroyed: false } voice ? voice : null;

    public static BlinkDriver? Lids(Slot? avatar) => PartsOf(avatar)?.Lids is { IsDestroyed: false, Enabled.Value: true } lids ? lids : null;

    public static EyeGazeDriver? Gaze(Slot? avatar) => PartsOf(avatar)?.Gaze is { IsDestroyed: false, Enabled.Value: true } gaze ? gaze : null;

    public static EyeStreamManager? EyeStream(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && ScriptReads.RootOf(user)?.GetRegisteredComponent<EyeStreamManager>() is { IsDestroyed: false } eyes ? eyes : null;

    public static MouthStreamManager? MouthStream(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && ScriptReads.RootOf(user)?.GetRegisteredComponent<MouthStreamManager>() is { IsDestroyed: false } mouth ? mouth : null;
}
