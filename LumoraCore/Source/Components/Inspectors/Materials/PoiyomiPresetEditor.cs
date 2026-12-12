// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Assets;
using Lumora.Core.Assets.Poiyomi;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// a Poiyomi choice that sets other properties when picked, a rendering preset setting blend and depth, see PoiyomiActions
// only a pick here runs them, a load, an import or a drive changing the value never does, imports carry the results
// already. the pick and everything it set undo as one step -xlinka
[ComponentCategory("Utility/Inspectors")]
public class PoiyomiPresetEditor : FloatChoiceEditor
{
    public readonly SyncRef<PoiyomiMaterial> Material;
    public readonly Sync<string> Property;

    public PoiyomiPresetEditor()
    {
        Material = new SyncRef<PoiyomiMaterial>(this);
        Property = new Sync<string>(this, "");
    }

    protected override void Pick(object value)
    {
        var material = Material.Target;
        var field = Field;
        var accessor = Accessor;
        string property = Property.Value ?? "";
        if (material == null || material.IsDestroyed || field == null || accessor == null || IsReadOnly || !PoiyomiActions.Has(property))
        {
            base.Pick(value);
            return;
        }

        var steps = new List<IUndoBatch>();
        // fresh box, see EditorRow.SetMemberValue
        Write(field, accessor.SetValue(field.BoxedValue, value), property, steps);
        if (steps.Count == 0)
            return;
        float picked = Convert.ToSingle(value, CultureInfo.InvariantCulture);
        foreach (var action in PoiyomiActions.For(property, picked))
        {
            if (action.Target == PoiyomiActions.RenderQueue)
            {
                Write(material.RenderQueue, (int)MathF.Round(action.Value), nameof(PoiyomiMaterial.RenderQueue), steps);
                continue;
            }
            // a missing entry already reads the default, no entry is made just to hold it
            if (material.Find(action.Target) == null && PoiyomiProperties.TryGet(action.Target, out var known) && known.Default.x == action.Value)
                continue;
            if (material.Ensure(action.Target) is not { } param)
                continue;
            var now = param.Value.Value;
            Write(param.Value, new float4(action.Value, now.y, now.z, now.w), action.Target, steps);
        }
        InspectorUndo.Record(this, CompositeUndoBatch.Combine(UndoLocale.EditField(property), steps));
    }

    private static void Write(IField field, object? value, string name, List<IUndoBatch> steps)
    {
        object? before = field.BoxedValue;
        if (Equals(before, value))
            return;
        try
        {
            FieldEdits.Put(field, value);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            return;
        }
        object? landed = field.BoxedValue;
        if (Equals(landed, before))
            return;
        steps.Add(new FieldEditUndoBatch(field, before, landed, UndoLocale.EditField(name), mergeable: false));
    }
}
