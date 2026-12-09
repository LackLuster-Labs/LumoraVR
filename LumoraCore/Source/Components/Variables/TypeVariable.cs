// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
public class TypeVariable : VariableBase<Type>
{
    public readonly Sync<string> TypeName;

    // false adopts the identity's existing type on bind, true replaces it with this one
    public readonly Sync<bool> OverrideOnBind;

    private string? _resolvedName;
    private Type? _resolvedType;

    public TypeVariable()
    {
        TypeName = new Sync<string>(this, "");
        OverrideOnBind = new Sync<bool>(this, false);
    }

    public override bool IsWriteOnly => false;

    public override bool OverridesOnBind => OverrideOnBind.Value;

    public override bool AcceptsWrites => Variables.TakesWrites(TypeName);

    protected override bool HasLocalValue => true;

    // null when the name is empty or the type isn't in this build
    public Type? Type => Resolve(TypeName.Value);

    protected override Type LocalValue
    {
        get => Resolve(TypeName.Value)!;
        set => TypeName.Value = value?.FullName ?? "";
    }

    protected override void BuildExtraInspectorRows(UIBuilder ui)
    {
        string name = TypeName.Value ?? "";
        if (string.IsNullOrWhiteSpace(name))
        {
            InspectorStats.AddRow(ui, VariablesLocale.Type, VariablesLocale.NoType);
            return;
        }
        InspectorStats.AddRow(ui, VariablesLocale.Type, Resolve(name) != null ? name : VariablesLocale.Unresolved(name));
    }

    // cached, the getter runs every changes pass and a name miss walks every loaded assembly, slow as shit
    // quiet on failure on purpose, unresolved = client lacks the assembly, the inspector row shows it, no log spam
    private Type? Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            _resolvedName = name;
            _resolvedType = null;
            return null;
        }

        if (_resolvedType != null && string.Equals(name, _resolvedName, StringComparison.Ordinal))
            return _resolvedType;

        _resolvedName = name;
        _resolvedType = System.Type.GetType(name!);
        if (_resolvedType == null)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                _resolvedType = assembly.GetType(name!);
                if (_resolvedType != null)
                    break;
            }
        }
        // a type renamed since still resolves from the name saved before it -xlinka
        if (_resolvedType == null && WorkerManager.TryGetType(name!, out var renamed))
            _resolvedType = renamed;
        return _resolvedType;
    }
}
