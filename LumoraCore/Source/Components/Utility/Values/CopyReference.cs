// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

// source can hold anything thats a T so a user ref can drive any world element ref with the same user
// copies on change like CopyValue. an update loop would stop with its slot off and copy every frame -xlinka
[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class CopyReference<T> : Component where T : class, IWorldElement
{
    public readonly SyncRef<IReadableRef<T>> Source;

    public readonly HoldingDriveRef<T> Target;

    // a write that lands on the target goes into the source instead so the two stay one reference both ways
    public readonly Sync<bool> WriteBack;

    private ChangeFollow? _follow;

    public CopyReference()
    {
        Source = new SyncRef<IReadableRef<T>>(this);
        // both peers hold the same source and run the same copy, broadcasting the result would double the traffic
        Target = new HoldingDriveRef<T>(this) { LocalValueOnly = true };
        WriteBack = new Sync<bool>(this, false);
        Target.Holds = () => WriteBack.Value;
        Target.RefSetHook = CopyBack;
    }

    private void CopyBack(SyncRef<T> reference, T value)
    {
        if (Source.Target is ISyncRef source && !ReferenceEquals(source, reference)
            && source is SyncElement { IsDestroyed: false } element && element.IsWriteAllowedQuietly())
            source.TrySet(value);
    }

    public override void OnDestroy()
    {
        _follow?.Clear();
        base.OnDestroy();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        var follow = _follow ??= new ChangeFollow(this);
        var source = Source.Target;
        follow.Begin();
        follow.AddRef(Source);
        // a source ref that resolves late only shows it through its own availability so follow that too
        if (source is SyncRef<T> inner)
            follow.AddRef(inner);
        follow.Add(Target.Target);
        follow.End();

        if (source == null || ReferenceEquals(source, Target.Target))
            return;
        follow.BeginQuiet();
        try
        {
            Target.SetValue(source.Target);
        }
        finally
        {
            follow.EndQuiet();
        }
    }
}
