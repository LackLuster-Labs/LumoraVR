// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// Here = in the asking cards own graph
public readonly record struct ScriptFunctionChoice(ScriptGraphNode Node, string Name, FunctionSignature Ports, bool Here)
{
    // "x: float, label: string → y: float"
    public string Shape
    {
        get
        {
            var text = new StringBuilder();
            Spell(text, Ports.Inputs);
            if (Ports.Outputs.Count > 0)
            {
                text.Append(text.Length > 0 ? " → " : "→ ");
                Spell(text, Ports.Outputs);
            }
            return text.ToString();
        }
    }

    private static void Spell(StringBuilder text, PortList ports)
    {
        for (int i = 0; i < ports.Count; i++)
            text.Append(i > 0 ? ", " : string.Empty).Append(ports[i].Name).Append(": ").Append(ports[i].Type.Name);
    }
}
