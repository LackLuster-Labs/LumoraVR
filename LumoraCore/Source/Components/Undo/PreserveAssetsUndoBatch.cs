// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Move externally used assets to a holder before destroy. Restore retargets users to rebuilt assets and releases temporary copies once unused.
public sealed class PreserveAssetsUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private readonly SlotExistenceUndoBatch _deleted;

    public LocaleText LocalizedDescription => UndoLocale.PreserveAssets;

    public string Description => LocalizedDescription.Resolve();

    private PreserveAssetsUndoBatch(SlotExistenceUndoBatch deleted)
    {
        _deleted = deleted;
    }

    // null = caller runs the plain destroy, nothing changed yet
    public static PreserveAssetsUndoBatch? Perform(Slot? root, Slot? relocateAssets = null)
    {
        if (root == null || root.IsDestroyed || root.IsProtected || root.World == null || !root.MayDestroy() || root.IsInOpenPanel)
            return null;
        if (relocateAssets != null && (ReferenceEquals(relocateAssets, root) || relocateAssets.IsDescendantOf(root)))
            return null;
        var deleted = SlotExistenceUndoBatch.DestroyKeepingAssets(root, relocateAssets, UndoLocale.PreserveAssets);
        return deleted == null ? null : new PreserveAssetsUndoBatch(deleted);
    }

    public bool Undo() => _deleted.Undo();

    public bool Redo() => _deleted.Redo();

    public void OnEvicted() => _deleted.OnEvicted();

    public bool ReferencesElement(IWorldElement element) => _deleted.ReferencesElement(element);

    public void Retarget(UndoForward forward) => _deleted.Retarget(forward);
}
