// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Textures/Attach Texture", Capability.WorldStructure, Description = "Attaches a texture from a URL to a slot. Continues immediately and reports attachment or failure separately.",
    Keywords = "load image, image from url, load picture, web image, texture from url")]
[Answers("attached", "failed", "denied")]
public sealed class AttachTextureFrom : AwaitNode<TextureAttached>
{
    public static void Start(ScriptContext ctx, AwaitTicket<TextureAttached> ticket, Slot? slot, string? url, bool reuse = true)
        => ScriptAttach.Start(ctx, ticket, slot, url,
            (target, address) => new TextureAttached(Picture(ctx, target, address, reuse), string.Empty),
            why => new TextureAttached(null, why));

    internal static ImageProvider Picture(ScriptContext ctx, Slot slot, Uri address, bool reuse)
    {
        if (reuse)
        {
            foreach (var component in slot.Components)
            {
                if (component is ImageProvider found && !found.IsDestroyed && found.URL.Value == address)
                    return found;
            }
        }
        return ScriptAttach.Attach(ctx, slot, () =>
        {
            var image = slot.AttachComponent<ImageProvider>();
            image.URL.Value = address;
            return image;
        }, image => image.URL.Value == address);
    }
}
