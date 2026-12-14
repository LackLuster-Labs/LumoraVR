// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// being under a hierarchy isnt wearing, a hand picking the avatar up would lend it eyes, mouth and voice -xlinka
internal sealed class AvatarFaceWearer
{
    private AvatarForm? _form;

    public UserRoot? Current { get; private set; }

    public bool Update(Slot? slot)
    {
        if (_form == null || _form.IsDestroyed)
            _form = OwnParts.Above<AvatarForm>(slot);
        var wearer = _form is { IsDestroyed: false } form ? form.Wearer : null;
        if (ReferenceEquals(wearer, Current))
            return false;
        Current = wearer;
        return true;
    }
}
