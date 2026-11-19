// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core;

public interface ILinkable : IWorldElement
{
    bool IsLinked { get; }

    bool IsDriven { get; }

    bool IsHooked { get; }

    ILinkRef? ActiveLink { get; }

    ILinkRef? DirectLink { get; }

    ILinkRef? InheritedLink { get; }

    IEnumerable<ILinkable>? LinkableChildren { get; }

    void Link(ILinkRef link);

    void InheritLink(ILinkRef link);

    void ReleaseLink(ILinkRef link);

    void ReleaseInheritedLink(ILinkRef link);
}

public interface ILinkRef : IWorldElement
{
    ILinkable? Target { get; }

    bool IsLinkValid { get; }

    bool WasLinkGranted { get; }

    bool IsDriving { get; }

    bool IsHooking { get; }

    bool IsModificationAllowed { get; }

    // user the AUTHORITY credited with this link's current grant, null when authored locally or not granted.
    // authority-side only, clients never fill it
    User? GrantedTo { get; }

    void ReleaseLink(bool undoable = false);

    void GrantLink();

    void RevokeLink();
}
