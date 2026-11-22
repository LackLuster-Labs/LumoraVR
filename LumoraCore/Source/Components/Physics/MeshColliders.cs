// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// Skinned meshes are excluded because a static collider would remain in the rest pose.
public static class MeshColliders
{
    public static bool CanTake(MeshRenderer? piece)
        => piece is { IsDestroyed: false, Slot: { IsDestroyed: false } slot } && piece.Mesh.Target is ProceduralMesh or MeshProvider
           && piece.Enabled.Value && slot.IsActive;

    // on a piece that already has one for the same mesh it updates that one, never stacks a second
    // false when nothing changed or the gate refused, undo is null when there's nothing to record
    public static bool Fit(MeshRenderer piece, bool stopsPeople, LocaleText step, out IUndoBatch? undo)
    {
        undo = null;
        if (!CanTake(piece))
            return false;
        var slot = piece.Slot;
        var mesh = piece.Mesh.Target;
        foreach (var existing in slot.GetComponents<MeshCollider>())
        {
            if (!ReferenceEquals(existing.Mesh.Target, mesh))
                continue;
            bool was = existing.CharacterCollider.Value;
            if (was == stopsPeople || !Guarded(() => existing.CharacterCollider.Value = stopsPeople))
                return false;
            undo = new FieldEditUndoBatch(existing.CharacterCollider, was, stopsPeople, step, mergeable: false);
            return true;
        }

        MeshCollider? made = null;
        bool attached = Guarded(() =>
        {
            made = slot.AttachComponent<MeshCollider>();
            made.Mesh.Target = mesh;
            made.CharacterCollider.Value = stopsPeople;
        });
        if (!attached)
        {
            if (made != null)
                Guarded(() => made.Destroy());
            return false;
        }
        undo = ComponentExistenceUndoBatch.CreateAttach(made!);
        return true;
    }

    // the gate throws on a refusal, a press handler must not lose its whole pass to it
    private static bool Guarded(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"MeshColliders: refused: {ex.Message}");
            return false;
        }
    }
}
