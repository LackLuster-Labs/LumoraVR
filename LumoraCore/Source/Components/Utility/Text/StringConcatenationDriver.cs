// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Text")]
[DefaultUpdateOrder(-100)]
public class StringConcatenationDriver : Component
{
    public readonly SyncFieldList<string> Strings;

    public readonly Sync<string> Separator;

    // drive null when every part is null so an empty label doesn't become a row of separators
    public readonly Sync<bool> NullWhenAllNull;

    public readonly FieldDrive<string> Target;

    private readonly List<string?> _last = new();
    private readonly StringBuilder _builder = new();
    private string? _joined;
    private bool _hasJoined;

    public StringConcatenationDriver()
    {
        Strings = new SyncFieldList<string>();
        Separator = new Sync<string>(this, string.Empty);
        NullWhenAllNull = new Sync<bool>(this, false);
        Target = new FieldDrive<string>(this) { LocalValueOnly = true };
    }

    public override void OnUpdate(float delta)
    {
        if (!Target.IsLinkValid)
            return;

        // list element changes never reach the owning component, the elements parent is the list not the worker,
        // so compare the parts here. a few string compares are nothing next to rebuilding the join every frame -xlinka
        if (!HasChanged())
        {
            Target.SetValue(_joined!);
            return;
        }

        Snapshot();
        _joined = Join();
        _hasJoined = true;
        Target.SetValue(_joined!);
    }

    private bool HasChanged()
    {
        if (!_hasJoined || _last.Count != Strings.Count)
            return true;
        for (int i = 0; i < _last.Count; i++)
        {
            if (!string.Equals(_last[i], Strings[i], StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private void Snapshot()
    {
        _last.Clear();
        for (int i = 0; i < Strings.Count; i++)
            _last.Add(Strings[i]);
    }

    private string? Join()
    {
        if (NullWhenAllNull.Value)
        {
            bool allNull = true;
            for (int i = 0; i < Strings.Count; i++)
            {
                if (Strings[i] != null)
                {
                    allNull = false;
                    break;
                }
            }
            if (allNull)
                return null;
        }

        string separator = Separator.Value ?? string.Empty;
        _builder.Clear();
        for (int i = 0; i < Strings.Count; i++)
        {
            if (i > 0)
                _builder.Append(separator);
            _builder.Append(Strings[i] ?? string.Empty);
        }
        return _builder.ToString();
    }
}
