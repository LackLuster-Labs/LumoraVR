// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueFanOut<T> : Component
{
    // used when Source is empty, point a drive or button at it
    public readonly Sync<T> Value;

    public readonly SyncRef<IField<T>> Source;

    [OldName("Drives")]
    public readonly SyncList<FieldDrive<T>> Targets;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    private ChangeFollow? _follow;

    public ValueFanOut()
    {
        Value = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Source = new SyncRef<IField<T>>(this);
        Targets = new SyncList<FieldDrive<T>>();
    }

    public FieldDrive<T> AddDrive(IField<T>? target)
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
        follow.AddRef(Source);
        follow.AddList(Targets);
        for (int i = 0; i < count; i++)
            follow.Add(Targets[i]?.Target);
        follow.End();
        if (count == 0)
            return;

        var source = Source.Target;
        T value = source != null ? source.Value : Value.Value;

        follow.BeginQuiet();
        try
        {
            Push(source, value, count);
        }
        finally
        {
            follow.EndQuiet();
        }
    }

    private void Push(IField<T>? source, T value, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var drive = Targets[i];
            if (drive == null)
                continue;
            // skip a drive on the source itself, itd be its own input every frame and nothing else could write it
            if (ReferenceEquals(drive.Target, source))
                continue;
            // set here not at AddDrive, its code state not a sync member and a drive from the wire or a save skips
            // AddDrive entirely -xlinka
            drive.LocalValueOnly = true;
            drive.SetValue(value);
        }
    }
}
