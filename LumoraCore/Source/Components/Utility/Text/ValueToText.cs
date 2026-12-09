// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Text")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueToText<T> : Component
{
    // cap it, a format that expands into megabytes is a hang, not a label
    private const int MaxLength = 262144;

    public readonly SyncRef<IField<T>> Source;

    // standard composite format, the value is {0}
    public readonly Sync<string> Format;

    [OldName("Text")]
    public readonly FieldDrive<string> Target;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    private T _lastValue = default!;
    private string? _lastFormat;
    private string? _formatted;
    private bool _hasFormatted;
    private ChangeFollow? _follow;

    public ValueToText()
    {
        Source = new SyncRef<IField<T>>(this);
        Format = new Sync<string>(this, "{0}");
        Target = new FieldDrive<string>(this) { LocalValueOnly = true };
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
        follow.Begin();
        follow.AddRef(Source);
        follow.Add(Target.Target);
        follow.End();

        if (!Target.IsLinkValid)
            return;

        var source = Source.Target;
        // formatting a field into itself loops, the output becomes next frame's input
        if (ReferenceEquals(source, Target.Target))
            return;

        T value = source != null ? source.Value : SyncCoder.GetDefault<T>();
        string format = Format.Value;

        if (!_hasFormatted
            || !SyncCoder.Equals(_lastValue, value)
            || !string.Equals(_lastFormat, format, StringComparison.Ordinal))
        {
            _lastValue = value;
            _lastFormat = format;
            _formatted = Render(format, value);
            _hasFormatted = true;
        }

        follow.BeginQuiet();
        try
        {
            Target.SetValue(_formatted!);
        }
        finally
        {
            follow.EndQuiet();
        }
    }

    private static string? Render(string? format, T value)
    {
        if (format == null)
            return null;
        try
        {
            string text = string.Format(format, value);
            return text.Length <= MaxLength ? text : text.Substring(0, MaxLength);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
