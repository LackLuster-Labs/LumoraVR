// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueEquals<T> : Component
{
    // cleared reference compares as the type default
    public readonly SyncRef<IField<T>> Source;

    public readonly Sync<T> Reference;

    public readonly Sync<bool> Invert;

    public readonly FieldDrive<bool> Target;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    private ChangeFollow? _follow;

    public ValueEquals()
    {
        Source = new SyncRef<IField<T>>(this);
        Reference = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Invert = new Sync<bool>(this, false);
        Target = new FieldDrive<bool>(this) { LocalValueOnly = true };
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
        follow.Add(Target.Target);
        follow.End();

        var value = source != null ? source.Value : SyncCoder.GetDefault<T>();
        bool equal = SyncCoder.Equals(value, Reference.Value);
        follow.BeginQuiet();
        try
        {
            Target.SetValue(Invert.Value ? !equal : equal);
        }
        finally
        {
            follow.EndQuiet();
        }
    }
}
