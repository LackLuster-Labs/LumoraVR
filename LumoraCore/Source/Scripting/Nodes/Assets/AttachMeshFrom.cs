// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Meshes/Attach Mesh", Capability.WorldStructure, Description = "Attaches a mesh from a URL to a slot. Continues immediately and reports attachment or failure separately.",
    Keywords = "load model, model from url, mesh from url")]
[Answers("attached", "failed", "denied")]
public sealed class AttachMeshFrom : AwaitNode<MeshAttached>
{
    public static void Start(ScriptContext ctx, AwaitTicket<MeshAttached> ticket, Slot? slot, string? url, bool reuse = true)
        => ScriptAttach.Start(ctx, ticket, slot, url, (target, address) =>
        {
            if (reuse)
            {
                foreach (var component in target.Components)
                {
                    if (component is MeshProvider found && !found.IsDestroyed && found.URL.Value == address)
                        return new MeshAttached(found, string.Empty);
                }
            }
            var mesh = ScriptAttach.Attach(ctx, target, () =>
            {
                var made = target.AttachComponent<MeshProvider>();
                made.URL.Value = address;
                return made;
            }, made => made.URL.Value == address);
            return new MeshAttached(mesh, string.Empty);
        }, why => new MeshAttached(null, why));
}
