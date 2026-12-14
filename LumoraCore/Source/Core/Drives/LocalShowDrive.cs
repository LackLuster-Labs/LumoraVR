// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// retain Stored for saves and joiners while displaying a local value
// an installed hook receives writes instead of changing the stored value - xlinka
public class LocalShowDrive<T> : FieldDrive<T>, IKeepsStoredValue<T>
{
    public LocalShowDrive()
    {
        LocalValueOnly = true;
    }

    public LocalShowDrive(IWorldElement? owner) : base(owner)
    {
        LocalValueOnly = true;
    }

    public T Stored { get; set; } = default!;

    public override bool IsModificationAllowed => !HookSetup;
}
