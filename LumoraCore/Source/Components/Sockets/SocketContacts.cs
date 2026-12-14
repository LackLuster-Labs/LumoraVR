// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Sockets;

// the shapes sockets and plugs put into the contact pass. a receiver listening for Plug feels a plug along its bent
// length, Socket feels an active entrance, SocketHole and SocketRing tell the two apart - xlinka
internal static class SocketContacts
{
    public const string PlugTag = "Plug";
    public const string SocketTag = "Socket";
    public const string HoleTag = "SocketHole";
    public const string RingTag = "SocketRing";

    private static readonly int[] PlugIds = ContactTags.Ids(new[] { PlugTag });
    private static readonly ulong PlugMask = ContactTags.Mask(PlugIds);
    private static readonly int[] HoleIds = ContactTags.Ids(new[] { SocketTag, HoleTag });
    private static readonly ulong HoleMask = ContactTags.Mask(HoleIds);
    private static readonly int[] RingIds = ContactTags.Ids(new[] { SocketTag, RingTag });
    private static readonly ulong RingMask = ContactTags.Mask(RingIds);

    // the wearer, else the object it belongs to, the same way contact volumes tell self from others
    public static object? OwnerOf(Slot slot, out bool onAvatar)
    {
        var user = slot.ActiveUser;
        if (user != null)
        {
            onAvatar = true;
            return user;
        }
        onAvatar = false;
        for (var s = slot; s != null; s = s.Parent)
        {
            if (s.GetComponent<ObjectRoot>() != null || (s.Parent != null && s.Parent.Parent == null))
                return s;
        }
        return null;
    }

    public static void AddPlug(ContactManager manager, in PlugPath path, float radius, object? owner, bool onAvatar)
    {
        if (path.Length <= 1e-5f || radius <= 0f)
            return;
        const int pieces = 4;
        var last = path.Deform(path.Origin);
        for (int i = 1; i <= pieces; i++)
        {
            var next = path.Deform(path.Origin + path.Forward * (path.Length * i / pieces));
            manager.AddShape(ContactShape.Make(last, next, radius, PlugIds, PlugMask, owner, onAvatar, float3.Zero));
            last = next;
        }
    }

    public static void AddSocket(ContactManager manager, in float3 entrance, float radius, SocketKind kind, object? owner, bool onAvatar)
    {
        if (radius <= 0f)
            return;
        bool hole = kind == SocketKind.Hole;
        manager.AddShape(ContactShape.Make(entrance, entrance, radius, hole ? HoleIds : RingIds, hole ? HoleMask : RingMask, owner, onAvatar, float3.Zero));
    }
}
