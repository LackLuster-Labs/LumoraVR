// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

[ComponentCategory("Hidden")]
public sealed class ScriptPortDrop : Component, IGripReceiver
{
    public ScriptGraphNode? Node { get; set; }
    public string Port { get; set; } = string.Empty;
    public ScriptType? Type { get; set; }

    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        var node = Node;
        var type = Type;
        if (node == null || node.IsDestroyed || type == null)
            return false;

        string? refusal = null;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component component || component.Slot == null)
                continue;
            var proxy = component.Slot.GetComponent<ReferenceGrip>();
            IWorldElement? element = proxy?.Target.Target;
            // no card, an asset input takes what the held thing carries like a sound orbs clip as an inspector field
            // does
            // and the thing stays in the hand -xlinka
            if (proxy == null && typeof(IAssetProvider).IsAssignableFrom(type.ClrType))
            {
                element = HeldAsset.CarriedBy(component.Slot, type.ClrType);
                if (element == null)
                {
                    refusal ??= HeldAsset.CarriesNo(component.Slot.SlotName.Value, type.ClrType).Resolve();
                    continue;
                }
            }
            if (element == null)
                continue;

            Action? change = null;
            Func<ScriptGraphValue, bool>? landed = null;
            if (type.ClrType == typeof(Uri))
            {
                if (AddressOf(element) is { } address)
                {
                    string json = GraphValue.Of(address).ToJson();
                    change = () => node.SetValue(Port, GraphValue.Of(address));
                    landed = entry => entry.Json.Value == json;
                }
            }
            else if (Pick(type, element) is { } picked)
            {
                change = () => node.SetReference(Port, picked);
                landed = entry => ReferenceEquals(entry.Reference.Target, picked);
            }
            if (change == null)
            {
                refusal ??= ValueCardConversion.NoFit.WithArgs(ValueCardConversion.TypeName(element.GetType()), type.Name).Resolve();
                continue;
            }
            if (!Edit(node, change, landed))
            {
                Say(ValueCardConversion.NoPermission.Resolve());
                return false;
            }
            proxy?.Consume(held[i], grabber);
            return true;
        }
        if (refusal != null)
            Say(refusal);
        return false;
    }

    private void Say(string reason) => ToolNotice.Say(World, ValueCardConversion.NotTaken.Resolve(), reason);

    // row clear button, input back to its default as one undo step
    public bool Clear()
    {
        var node = Node;
        return node != null && !node.IsDestroyed && Edit(node, () => node.ClearValue(Port));
    }

    // one undo step for the entry, constant and bound object together so undoing a bind restores the constant it
    // cleared
    // a refused write throws nothing and leaves the entry alone, cheers, landed checks if it really took
    private bool Edit(ScriptGraphNode node, Action change, Func<ScriptGraphValue, bool>? landed = null)
    {
        var entry = node.FindValue(Port);
        string json = entry?.Json.Value ?? string.Empty;
        var reference = entry?.Reference.Value ?? default;
        try
        {
            change();
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        entry = node.FindValue(Port);
        if (entry == null || landed?.Invoke(entry) == false)
            return false;
        string jsonAfter = entry.Json.Value ?? string.Empty;
        InspectorUndo.Record(this, CompositeUndoBatch.Combine(ScriptGraphEditing.ValueStep,
            jsonAfter != json ? new FieldEditUndoBatch(entry.Json, json, jsonAfter, ScriptGraphEditing.ValueStep) : null,
            entry.Reference.Value != reference ? new FieldEditUndoBatch(entry.Reference, reference, entry.Reference.Value, ScriptGraphEditing.ValueStep) : null));
        return true;
    }

    public static IWorldElement? Pick(ScriptType type, IWorldElement element)
    {
        var wanted = type.ClrType;
        if (wanted.IsInstanceOfType(element) || ShaderPropertyFields.Accepts(element, wanted))
            return element;
        // a picture property card stands for its texture reference
        if (ScriptFieldNodes.Backing(element) is { } backing && !ReferenceEquals(backing, element))
            return Pick(type, backing);
        if (element is ISyncRef reference && reference.Target is { } target && wanted.IsInstanceOfType(target))
            return target;
        if (element is Slot slot)
        {
            foreach (var candidate in slot.Components)
            {
                if (wanted.IsInstanceOfType(candidate))
                    return candidate;
            }
        }
        if (element is Component owner && wanted.IsInstanceOfType(owner.Slot))
            return owner.Slot;
        return null;
    }

    // url for a url input, a url fields value or the assets load address
    // only whole urls that name their scheme like a url constant holds
    public static string? AddressOf(IWorldElement element)
    {
        var url = element switch
        {
            IField<Uri> field => field.Value,
            IUrlAssetProvider provider => provider.SourceUrl,
            _ => null,
        };
        return url != null && TextToUrl.Run(url.OriginalString, out _) is { } whole ? whole.OriginalString : null;
    }
}
