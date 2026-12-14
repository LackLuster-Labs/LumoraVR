// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class ReferenceFanOut<T> : Component where T : class, IWorldElement
{
    public readonly SyncRef<T> Reference;

    [OldName("Drives")]
    public readonly SyncList<DriveRef<T>> Targets;

    private ChangeFollow? _follow;

    public ReferenceFanOut()
    {
        Reference = new SyncRef<T>(this);
        Targets = new SyncList<DriveRef<T>>();
    }

    public DriveRef<T> AddDrive(SyncRef<T>? target)
    {
        var drive = Targets.Add();
        drive.DriveTarget(target);
        return drive;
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
        int count = Targets.Count;
        follow.Begin();
        follow.AddRef(Reference);
        follow.AddList(Targets);
        for (int i = 0; i < count; i++)
            follow.Add(Targets[i]?.Target);
        follow.End();
        if (count == 0)
            return;

        var value = Reference.Target;
        follow.BeginQuiet();
        try
        {
            for (int i = 0; i < count; i++)
            {
                var drive = Targets[i];
                if (drive == null || ReferenceEquals(drive.Target, Reference))
                    continue;
                drive.LocalValueOnly = true;
                drive.SetValue(value);
            }
        }
        finally
        {
            follow.EndQuiet();
        }
    }
}
