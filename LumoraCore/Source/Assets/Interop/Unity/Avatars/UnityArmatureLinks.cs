// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private static void LinkOptions(ArmatureLink linker, UnityNode data, Slot prop, Slot target)
    {
        var tag = data["removeBoneSuffix"]?.Text?.Trim() ?? "";
        if (tag.Length > 0)
        {
            linker.NamePrefix.Value = tag;
            linker.NameSuffix.Value = tag;
        }
        else
        {
            var own = prop.SlotName.Value ?? "";
            var body = target.SlotName.Value ?? "";
            if (body.Length > 0 && own.Length > body.Length)
            {
                if (own.StartsWith(body, StringComparison.Ordinal))
                    linker.NameSuffix.Value = own[body.Length..];
                else if (own.EndsWith(body, StringComparison.Ordinal))
                    linker.NamePrefix.Value = own[..^body.Length];
            }
        }
        switch (data["keepBoneOffsets2"]?.Int() ?? 0)
        {
            case 1:
                linker.KeepOffsets.Value = ArmatureLinkOffsets.Yes;
                break;
            case 2:
                linker.KeepOffsets.Value = ArmatureLinkOffsets.No;
                break;
        }
    }
}
