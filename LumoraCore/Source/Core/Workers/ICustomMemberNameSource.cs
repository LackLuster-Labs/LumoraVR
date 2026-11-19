// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

public interface ICustomMemberNameSource
{
    // null keeps the default name
    string? GetMemberName(ISyncMember element);

    // true when the worker sizes and orders the collection itself, like one weight per mesh shape
    // the inspector hides add, remove and reorder on it, any of those fucks the index mapping
    bool OwnsCollectionShape(ISyncMember collection) => false;
}
