// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class RenderLayerOverride : ImplementableComponent<IHook>
{
    public const int HiddenLayer = 1 << 3;
    public const int PrivateLayer = 1 << 1;
    public const int MirrorLayer = 1 << 16;
    public const int EyesOnlyLayer = 1 << 17;
    // inverse of EyesOnlyLayer, skipped by your own eyes and drawn by every other view
    public const int LocalHeadLayer = 1 << 18;
    public const int NameplateLayer = 1 << 15;
    public const int PointerLayer = 1 << 14;
    // own nameplate, drawn by mirrors and cameras and skipped by your own eyes
    public const int OwnNameplateLayer = 1 << 13;

    public readonly Sync<int> Layer = new();

    public override void OnInit()
    {
        base.OnInit();
        Layer.Value = HiddenLayer;
    }
}
