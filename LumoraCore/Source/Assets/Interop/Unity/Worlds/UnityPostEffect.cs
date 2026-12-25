// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// one effect of a profile with only the parameters it overrides. an effect switched off in its profile changes
// nothing however its parameters are set
internal sealed class UnityPostEffect
{
    public string Name = "";
    public bool Active;
    public readonly List<UnityPostParam> Overridden = new();
}
