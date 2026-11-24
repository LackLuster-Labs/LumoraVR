// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarSlider : Component
{
    public readonly Sync<string> Path;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Value;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Default;

    public readonly Sync<bool> Saved;

    public readonly AssetRef<TextureAsset> Icon;

    // same value turned from another page of the menu, this one shows and sets that ones -xlinka
    public readonly SyncRef<AvatarSlider> Shares;

    // true while this control's own dial is up, for an animator that reads a control being held open
    public readonly Sync<bool> Open;

    public AvatarSlider()
    {
        Path = new Sync<string>(this, "");
        Value = new Sync<float>(this, 0f);
        Default = new Sync<float>(this, 0f);
        Saved = new Sync<bool>(this, true);
        Icon = new AssetRef<TextureAsset>(this);
        Shares = new SyncRef<AvatarSlider>(this);
        Open = new Sync<bool>(this, false);
    }

    public override void Load(Persistence.DataTreeNode node, Persistence.LoadControl control)
    {
        base.Load(node, control);
        if (!Saved.Value)
            Value.Value = Default.Value;
        Open.Value = false;
    }

    public string Label => AvatarToggle.LabelOf(Path.Value, Slot);

    public string[] Folders => AvatarToggle.FoldersOf(Path.Value);

    public AvatarSlider Holder => Shares.Target is { IsDestroyed: false } other && !ReferenceEquals(other, this) ? other : this;

    public float Current => Holder.Value.Value;

    public void Set(float value) => Holder.Value.Value = float.IsNaN(value) ? 0f : System.Math.Clamp(value, 0f, 1f);

    public void Reset() => Set(Holder.Default.Value);
}
