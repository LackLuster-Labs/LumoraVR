// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class PresetReference<T> : Component, IPresetEntry where T : class, IWorldElement
{
    public readonly SyncRef<SyncRef<T>> Target;

    public readonly SyncRef<T> Reference;

    public PresetReference()
    {
        Target = new SyncRef<SyncRef<T>>(this);
        Reference = new SyncRef<T>(this);
    }

    public bool HasTarget => Target.Target != null;

    public bool Matches => Target.Target is { } reference && ReferenceEquals(reference.Target, Reference.Target);

    public void Apply()
    {
        if (Target.Target is { CanWrite: true } reference)
            reference.Target = Reference.Target;
    }

    public void Capture()
    {
        if (Target.Target is { } reference)
            Reference.Target = reference.Target;
    }

    public void Follow(ChangeFollow follow)
    {
        follow.AddRef(Target);
        follow.AddRef(Reference);
    }
}
