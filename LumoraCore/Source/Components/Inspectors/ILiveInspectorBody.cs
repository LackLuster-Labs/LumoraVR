// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// body rebuilds whenever InspectorState() changes, see ScriptGraphReadout
public interface ILiveInspectorBody : ICustomInspectorUI
{
    string InspectorState();
}
