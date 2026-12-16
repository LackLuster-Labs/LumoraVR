// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class TintTool : EquippableTool
{
    public readonly Sync<colorHDR> Tint = new();
    public readonly Sync<bool> IsolateMaterial = new();
    public readonly SyncList<FieldDrive<colorHDR>> Indicators = new();
    public readonly Sync<bool> OwnLook = new();

    protected override colorHDR VisualTint => Tint.Value;
    protected override bool KeepsOwnLook => OwnLook.Value;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Colour Tool";
        Tint.Value = new colorHDR(1f, 1f, 1f, 1f);
        IsolateMaterial.Value = true;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World == null || Slot == null)
            return;
        if (!KeepsOwnLook && (IsMintedHere || Slot.IsUnderLocalUser || (World.IsAuthority && Slot.ActiveUserRoot == null)))
            ApplyVisualTint(Tint.Value);
        foreach (var drive in Indicators)
        {
            if (ReferenceEquals(drive.Target, Tint))
                continue;
            drive.LocalValueOnly = true;
            drive.SetValue(Tint.Value);
        }
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        var tint = Tint.Value;
        page.AddItem(new ContextMenuItem
        {
            Label = BrushLocale.Colour.Resolve(),
            Detail = BrushLocale.Picker.Resolve(),
            IconPath = "material",
            FillColor = new[] { tint.r, tint.g, tint.b, 1f },
            Swatch = true,
            OnPressed = _ =>
            {
                if (!IsDestroyed && World != null && ToolUseAllowed)
                    ColorPickerPanel.Spawn(World, Tint, "");
            },
        });
    }

    public override bool OnPrimaryPress()
    {
        if (EditingBlocked || Aim(out int surface) is not { } renderer || !MaterialPaintPolicy.Allows(renderer.Slot))
            return false;
        using var batch = BeginUndoBatch(UndoLocale.ApplyMaterial);
        bool changed = false;
        int count = MaterialSurfaces.SurfaceCount(renderer);
        for (int i = 0; i < count; i++)
        {
            if (surface >= 0 && i != surface)
                continue;
            int index = i;
            Guarded(() => changed |= Paint(renderer, index));
        }
        return changed;
    }

    public override bool OnSecondaryPress() => Pick();
    public override bool OnSecondaryHold() => Pick();

    private Component? Aim(out int surface)
    {
        surface = -1;
        if (!ToolUseAllowed || !TryGetAim(out var aim) || aim.HitSlot is not { } hit
            || ItemSeals.RefusesHere(hit, SealRule.Inspect, inside: true))
            return null;
        var renderer = MaterialSurfaces.FindRenderer(hit, MaterialSurfaces.Paintable);
        if (renderer != null)
            surface = MaterialSurfaces.SurfaceUnder(renderer, hit, aim.Point);
        return renderer;
    }

    private static MaterialProvider? Material(Component renderer, int index)
        => MaterialSurfaces.MaterialAt(renderer, index) is MaterialProvider { IsDestroyed: false } source
            && !ItemSeals.RefusesHere(source.Slot, SealRule.Inspect, inside: true) ? source : null;

    private bool Pick()
    {
        if (Aim(out int surface) is not { } renderer)
            return false;
        int count = MaterialSurfaces.SurfaceCount(renderer);
        for (int i = 0; i < count; i++)
        {
            if (surface >= 0 && surface != i || Material(renderer, i) is not { } source)
                continue;
            if (TryRead(source, out var tint))
                return Guarded(() => Tint.Value = tint);
        }
        return false;
    }

    private static IField? MainField(MaterialProvider material, bool create) => material switch
    {
        PoiyomiMaterial poi => (create ? poi.Ensure("_Color") : poi.Find("_Color"))?.Value,
        CustomShaderMaterial custom => ShaderPropertyFields.MainColor(custom)?.Value,
        _ => material.TryGetField("BaseColor") ?? material.TryGetField("AlbedoColor")
            ?? material.TryGetField("Color") ?? material.TryGetField("Tint"),
    };

    private static bool TryRead(MaterialProvider material, out colorHDR tint)
    {
        switch (MainField(material, false)?.BoxedValue)
        {
            case colorHDR hdr: tint = hdr; return true;
            case color rgb: tint = (colorHDR)rgb; return true;
            case float4 v: tint = new colorHDR(v.x, v.y, v.z, v.w); return true;
            default: return material.TryGetPrimaryColor(out tint);
        }
    }

    private bool Paint(Component renderer, int index)
    {
        if (Material(renderer, index) is not { } source || ImmutableComponent.IsProtected(source.Slot)
            || !MaterialPaintPolicy.Allows(source.Slot))
            return false;
        var target = renderer switch
        {
            MeshRenderer mesh => mesh.Materials.GetElement(index),
            SkinnedMeshRenderer skin => skin.Materials.Count == 0 ? skin.Material : skin.Materials.GetElement(index),
            _ => null,
        };
        if (target is not IField { IsDriven: false, CanWrite: true })
            return false;
        if (!IsolateMaterial.Value || (source.AssetReferenceCount == 1 && ReferenceEquals(target.Target, source)))
            return SetTint(source, record: true);

        if (SpawnBlocked || ItemSeals.RefusesHere(source.Slot, SealRule.SaveCopy, inside: true)
            || ItemSeals.RefusesHere(renderer.Slot, SealRule.SaveCopy, inside: true))
            return false;
        var copy = (MaterialProvider)renderer.Slot.AttachComponent(source.GetType());
        try
        {
            copy.CopyValues(source);
            if (!SetTint(copy, record: false) || MaterialSurfaces.AssignAt(target, copy) is not { } assignment)
                return false;
            RecordUndo(ComponentExistenceUndoBatch.CreateAttach(copy));
            RecordUndo(assignment);
            return true;
        }
        finally
        {
            if (!ReferenceEquals(target.Target, copy) && !copy.IsDestroyed)
                copy.Destroy();
        }
    }

    private bool SetTint(MaterialProvider material, bool record)
    {
        if (MainField(material, true) is not { IsDriven: false, CanWrite: true } field)
            return false;
        var tint = Tint.Value;
        object before = field.BoxedValue;
        switch (field)
        {
            case IField<colorHDR> hdr: hdr.Value = tint; break;
            case IField<color> rgb: rgb.Value = tint.ToLDR(); break;
            case IField<float4> vector: vector.Value = new float4(tint.r, tint.g, tint.b, tint.a); break;
            default: return false;
        }
        if (Equals(before, field.BoxedValue))
            return false;
        if (record)
            RecordUndo(new FieldEditUndoBatch(field, before, field.BoxedValue, UndoLocale.ApplyMaterial, mergeable: false));
        return true;
    }
}
