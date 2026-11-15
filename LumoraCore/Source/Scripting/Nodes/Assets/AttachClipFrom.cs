// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Audio/Attach Audio Clip", Capability.WorldStructure, Description = "Attaches an audio clip from a URL to a slot. Continues immediately and reports attachment or failure separately.",
    Keywords = "load sound, sound from url, audio from url, sound file")]
[Answers("attached", "failed", "denied")]
public sealed class AttachClipFrom : AwaitNode<ClipAttached>
{
    public static void Start(ScriptContext ctx, AwaitTicket<ClipAttached> ticket, Slot? slot, string? url, bool reuse = true)
        => ScriptAttach.Start(ctx, ticket, slot, url, (target, address) =>
        {
            if (reuse)
            {
                foreach (var component in target.Components)
                {
                    if (component is StaticAudioClip found && !found.IsDestroyed && found.URL.Value == address)
                        return new ClipAttached(found, string.Empty);
                }
            }
            var clip = ScriptAttach.Attach(ctx, target, () =>
            {
                var made = target.AttachComponent<StaticAudioClip>();
                made.URL.Value = address;
                return made;
            }, made => made.URL.Value == address);
            return new ClipAttached(clip, string.Empty);
        }, why => new ClipAttached(null, why));
}
