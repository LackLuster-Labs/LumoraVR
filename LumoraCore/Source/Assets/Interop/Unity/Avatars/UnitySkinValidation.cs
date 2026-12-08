// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Components.Import;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private static void ValidateSkinMerges(Slot model, UnityImportResult result)
    {
        foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            foreach (var binding in renderer.BoneBindings)
            {
                if (!renderer.TryGetBoneBinding(binding.SourceName.Value, out _, out _))
                    result.LinkWarnings.Add(UnityImportLocale.SkinBindingInvalid(
                        renderer.Slot.SlotName.Value, binding.SourceName.Value).Resolve());
            }
        }
    }
}
