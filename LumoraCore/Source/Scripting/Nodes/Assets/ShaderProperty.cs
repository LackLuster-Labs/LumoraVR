// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a shader material's property by its name, a built-in material's own field by its member name or the name a
// material file gives it, see MaterialFieldNames -xlinka
[Node("Assets/Materials/Shader Property", Capability.WorldRead, Description = "Finds a named material property as a field so it can be read, changed or animated: a shader material's property, or a built-in material's own field by its name or the one material files give it. An array property is a list of its entry type: a list written or driven into it fills it from the first entry, and entries the list does not reach go to zero.",
    Keywords = "material value, material color, shader parameter, material field, shader array, uniform array")]
public sealed class ShaderProperty<T> : ReadNode
{
    public static bool IsValidGenericType => ShaderPropertyLanes.IsLaneType(typeof(T)) || ShaderPropertyLanes.EntryOf(typeof(T)) != null;

    [return: Port("field")]
    public static IField<T>? Run(ScriptContext ctx, IAssetProvider<MaterialAsset>? material, string? name)
    {
        if (!ScriptReads.Visible(ctx, material as Component))
            return null;
        if (material is not CustomShaderMaterial && material is Component builtIn)
        {
            int index = MaterialFieldNames.Find(builtIn, name);
            return index >= 0 && ScriptComponents.IsValueField(builtIn, index, out var own, out _) ? own as IField<T> : null;
        }
        var param = ShaderPropertyFields.Find(material, name);
        return param != null ? ShaderPropertyFields.As(param, typeof(IField<T>)) as IField<T> : null;
    }
}
