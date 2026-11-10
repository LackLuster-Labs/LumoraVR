// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Audio;

// Only audio sources play. A dropped slot or component resolves to its audio source; a dropped clip gets its own player.
public static class AudioSourceDrop
{
    public static bool IsSourceField(ISyncRef? reference)
        => reference is SyncElement { Parent: AudioOutput output } && ReferenceEquals(output.Source, reference);

    public static Component? SourceFor(ISyncRef reference, IWorldElement element, out string? refusal)
    {
        refusal = null;
        if (element is ISyncRef inner && inner.Target != null)
            element = inner.Target;
        if (element is Component { IsDestroyed: false } direct && direct is IWorldAudioDataSource)
            return direct;

        var slot = element switch
        {
            Slot s => s,
            Component c => c.Slot,
            _ => null,
        };
        if (slot == null || slot.IsDestroyed)
        {
            refusal = NoSound.WithArgs(element.GetType().Name).Resolve();
            return null;
        }
        foreach (var component in slot.Components)
        {
            if (component is IWorldAudioDataSource && !component.IsDestroyed)
                return component;
        }

        var clip = element as IAssetProvider<AudioClip>;
        if (clip == null)
        {
            foreach (var component in slot.Components)
            {
                if (component is IAssetProvider<AudioClip> found && !component.IsDestroyed)
                {
                    clip = found;
                    break;
                }
            }
        }
        if (clip == null || (reference as SyncElement)?.Parent is not AudioOutput output || output.Slot is not { IsDestroyed: false } home)
        {
            refusal = NoSound.WithArgs(slot.SlotName.Value).Resolve();
            return null;
        }

        foreach (var component in home.Components)
        {
            if (component is AudioClipPlayer existing && !existing.IsDestroyed && ReferenceEquals(existing.Clip.Target, clip))
                return existing;
        }
        try
        {
            var player = home.AttachComponent<AudioClipPlayer>();
            player.Clip.Target = clip;
            InspectorUndo.Record(output, ComponentExistenceUndoBatch.CreateAttach(player));
            return player;
        }
        catch (UnauthorizedAccessException ex)
        {
            refusal = ex.Message;
            return null;
        }
    }

    private static readonly LocaleText NoSound = "AudioOutput.Source.NoSound".AsLocale("{0} has no sound for an output to play");
}
