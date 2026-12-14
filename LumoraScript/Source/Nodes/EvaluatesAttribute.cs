// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EvaluatesAttribute : Attribute
{
    public Evaluation Evaluation { get; }

    public EvaluatesAttribute(Evaluation evaluation)
    {
        Evaluation = evaluation;
    }
}
