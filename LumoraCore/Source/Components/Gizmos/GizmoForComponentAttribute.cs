// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Gizmos;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class GizmoForComponentAttribute : Attribute
{
    public Type ComponentType { get; }

    public bool SpawnOnDevMode { get; set; } = false;

    public GizmoForComponentAttribute(Type componentType)
    {
        ComponentType = componentType ?? throw new ArgumentNullException(nameof(componentType));
    }
}
