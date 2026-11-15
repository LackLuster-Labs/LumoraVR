// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Audio;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// fires where the script runs, from that machine's analyser, including one added after the script started
// a slot with only an output or a sound gets a local analyser of its own, dropped once a real one turns up -xlinka
[Node("Audio/Analysis/On Beat", Description = "An Audio Analyzer on the slot bound as source heard an onset: a drum hit, a note starting, a clap. A slot with an audio output or a sound on it and no analyser is listened to directly. Gives how far the onset cleared the threshold, the tempo and how sure it is of it.",
    Keywords = "beat detection, onset, kick, drum hit, rhythm")]
[SourcedEvent]
[FormerName("OnAudioBeat")]
public sealed class OnBeat : EventNode<AudioBeat>
{
    public static void Listen(EventHearing<AudioBeat> hearing)
    {
        if (hearing.Slot is not { IsDestroyed: false } slot)
            return;
        AudioAnalyzer? heard = null;
        Slot? listening = null;
        Action<AudioAnalyzer, float> beat = (analyzer, strength) => hearing.Raise(new AudioBeat(strength, analyzer.Tempo, analyzer.TempoConfidence));
        void Drop()
        {
            if (heard != null)
                heard.Beat -= beat;
            heard = null;
            if (listening is { IsDestroyed: false })
                listening.Destroy();
            listening = null;
        }
        void Hear()
        {
            if (slot.IsDestroyed || (heard is { IsDestroyed: false } && listening == null))
                return;
            if (slot.GetComponent<AudioAnalyzer>() is { IsDestroyed: false } analyzer)
            {
                Drop();
                heard = analyzer;
                analyzer.Beat += beat;
                return;
            }
            if (heard is { IsDestroyed: false } || Sound(slot) is not { } sound || hearing.Home is not { IsDestroyed: false } home)
                return;
            Drop();
            listening = home.AddLocalSlot("Beat Analysis");
            heard = listening.AttachComponent<AudioAnalyzer>();
            heard.Source.Target = sound;
            heard.Beat += beat;
        }
        Action<Slot, Component> added = (_, component) =>
        {
            if (component is AudioAnalyzer or AudioOutput or IWorldAudioDataSource)
                Hear();
        };
        slot.OnComponentAdded += added;
        Hear();
        hearing.Until(() =>
        {
            slot.OnComponentAdded -= added;
            Drop();
        });
    }

    // the output first, the analyser taps an output either way -xlinka
    private static Component? Sound(Slot slot)
        => slot.GetComponent<AudioOutput>() is { IsDestroyed: false } output ? output
            : slot.GetComponent<Component>(c => c is IWorldAudioDataSource && !c.IsDestroyed);
}
