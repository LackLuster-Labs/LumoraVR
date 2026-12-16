// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components;

public interface ICustomInspectorUI
{
    void BuildInspectorBody(UIBuilder ui);

    // draws above the fields, for a body that is one main button. stats and readouts stay below
    bool InspectorBodyFirst => false;
}
