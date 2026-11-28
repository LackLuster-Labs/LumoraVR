// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

// Array entries have no sync-member identity and cannot be linked or driven. Shape changes rebuild rows.
[ComponentCategory("Utility/Inspectors")]
public class ArrayValueEditor : Component
{
    private readonly SyncRef<IWorldElement> _array;
    private readonly Sync<int> _index;
    private readonly SyncRef<TextInput> _input;
    private bool _watching;
    private bool _blurHooked;

    public ArrayValueEditor()
    {
        _array = new SyncRef<IWorldElement>(this);
        _index = new Sync<int>(this, 0);
        _input = new SyncRef<TextInput>(this);
    }

    public static bool CanEdit(Type type)
        => type == typeof(string) || type.IsEnum || (type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr)) || type == typeof(decimal);

    private ISyncArray? Array => _array.Target as ISyncArray;

    public void Setup(ISyncArray array, int index, UIBuilder ui)
    {
        _array.Target = array as IWorldElement;
        _index.Value = index;
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var input = InspectorUI.CreateTextInput(ui, alignment:
            array.ElementType == typeof(string) ? TextHorizontalAlignment.Left : TextHorizontalAlignment.Center);
        input.SubmitOnBlur.Value = true;
        input.SetSubmitAction(OnSubmitted);
        _input.Target = input;
        ui.PopStyle();
        Refresh();
        Watch();
        HookBlur();
    }

    public override void OnStart()
    {
        base.OnStart();
        Watch();
        HookBlur();
    }

    // Escape or a click away with nothing typed shows the value again, a kept edit gets submitted right after
    private void HookBlur()
    {
        if (_blurHooked || _input.Target is not { } input)
            return;
        _blurHooked = true;
        input.FocusLost += (_, _) => { if (!IsDestroyed) Refresh(); };
    }

    public override void OnDestroy()
    {
        if (_watching && Array is { } array)
            array.ArrayChanged -= OnArrayChanged;
        base.OnDestroy();
    }

    private void Watch()
    {
        if (_watching || Array is not { } array)
            return;
        _watching = true;
        array.ArrayChanged += OnArrayChanged;
    }

    private void OnArrayChanged(ISyncArray array) => MarkChangeDirty();

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        Refresh();
    }

    private void Refresh()
    {
        var input = _input.Target;
        var array = Array;
        if (input == null || input.IsDestroyed || input.IsFocused || array == null || _index.Value >= array.Count)
            return;
        input.Text.Value = PrimitiveMemberEditor.FormatValue(array.GetBoxed(_index.Value));
    }

    [SyncMethod]
    public void OnSubmitted(TextInput input, string text)
    {
        var array = Array;
        int index = _index.Value;
        if (array != null && index < array.Count && PrimitiveMemberEditor.TryParse(text, array.ElementType, out object? value))
            array.SetBoxed(index, value);
        Refresh();
    }
}
