// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// world animator parameters use named child slots for script access
// only supported transform visibility and light-strength tracks affect the object - xlinka
internal static class UnityWorldAnimators
{
    public const string ParametersSlot = "Animator Parameters";

    public sealed class Stored
    {
        public UnityAnimatorProgram Program = null!;
        public Uri Uri = null!;
    }

    // off the world thread, each controller the scene's animators play read and stored once
    public static async Task<Dictionary<string, Stored>> StoreAsync(UnityPackageArchive archive, UnityWorldScene scene, LocalDB localDB,
        List<string> notes, CancellationToken cancel)
    {
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in UnityWorldScene.All(scene.Roots))
            if (node.Components != null)
                foreach (var doc in node.Components)
                    if (doc.ClassId == UnityWorldObjects.AnimatorClass && doc["m_Controller"]?.Ref.Guid is { Length: > 0 } guid)
                        wanted.Add(guid);
        var stored = new Dictionary<string, Stored>(StringComparer.OrdinalIgnoreCase);
        foreach (var guid in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var program = await Task.Run(() => UnityAnimatorProgram.Read(archive, guid, new Dictionary<string, float>()), cancel).ConfigureAwait(false);
                if (program == null || program.Graph.States.Count == 0)
                    continue;
                var bytes = await Task.Run(program.ToBytes, cancel).ConfigureAwait(false);
                var uri = await localDB.SaveAssetAsync(bytes, ".luanim").ConfigureAwait(false);
                if (!string.IsNullOrEmpty(uri))
                    stored[guid] = new Stored { Program = program, Uri = new Uri(uri) };
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                notes.Add(Lumora.Core.Components.Import.UnityImportLocale.AnimatorUnread(ex.Message).Resolve());
            }
        }
        return stored;
    }

    // world thread, once the object's slot and everything under it is built
    public static ImportedAvatarAnimator Add(UnityDocument doc, Slot slot, Stored stored)
    {
        var program = stored.Program;
        var provider = slot.AttachComponent<ImportedAnimatorProvider>();
        provider.URL.Value = stored.Uri;
        var animator = slot.AttachComponent<ImportedAvatarAnimator>();
        animator.Controller.Target = provider;
        animator.Root.Target = slot;
        animator.UnitScale.Value = 1f;
        animator.InitializeForImport(program);
        animator.Enabled.Value = (doc["m_Enabled"]?.Int(1) ?? 1) != 0;

        var graph = program.Graph;
        Slot? holder = null;
        for (int i = 0; i < graph.ParameterNames.Count; i++)
        {
            var name = graph.ParameterNames[i];
            if (name.Length == 0)
                continue;
            holder ??= slot.AddSlot(ParametersSlot);
            var input = holder.AddSlot(name).AttachComponent<ImportedAnimatorParameter>();
            input.Parameter.Value = name;
            float start = program.Defaults.GetValueOrDefault(name);
            input.Value.Value = graph.ParameterTypes[i] == UnityAnimatorController.ParameterType.Trigger ? 0f : start;
            input.Default.Value = input.Value.Value;
            input.Saved.Value = false;
            animator.Parameters.Add(input);
        }
        Bind(graph, slot, animator);
        return animator;
    }

    private static void Bind(UnityAnimatorGraph graph, Slot root, ImportedAvatarAnimator animator)
    {
        var claimed = new HashSet<IWorldElement>();
        foreach (var binding in graph.Bindings)
        {
            var key = binding.Key;
            if (binding.Parameter >= 0 || binding.Muscle || key.Attribute.StartsWith("material.", StringComparison.Ordinal))
                continue;
            if (At(root, key.Path) is not { } slot)
                continue;
            switch (key.ClassId)
            {
                case 4 when key.Attribute == "position":
                    Field(animator, key, ImportedAnimatorChannel.Position, slot.LocalPosition, claimed);
                    break;
                case 4 when key.Attribute == "rotation":
                    Field(animator, key, ImportedAnimatorChannel.Rotation, slot.LocalRotation, claimed);
                    break;
                case 4 when key.Attribute == "scale":
                    Field(animator, key, ImportedAnimatorChannel.Scale, slot.LocalScale, claimed);
                    break;
                case 1 when key.Attribute == "m_IsActive":
                    Field(animator, key, ImportedAnimatorChannel.Boolean, slot.ActiveSelf, claimed);
                    break;
                case 108 when key.Attribute == "m_Intensity" && slot.GetComponent<Light>() is { } light:
                    Field(animator, key, ImportedAnimatorChannel.Number, light.Intensity, claimed);
                    break;
                default:
                    if (key.Attribute == "m_Enabled" && Switched(slot, key.ClassId) is { } component)
                        Field(animator, key, ImportedAnimatorChannel.Boolean, component.Enabled, claimed);
                    break;
            }
        }
    }

    // the component a file's m_Enabled track switches, by the file's class
    private static Component? Switched(Slot slot, int classId) => classId switch
    {
        23 or 137 => slot.GetComponent<MeshRenderer>(),
        108 => slot.GetComponent<Light>(),
        65 or 135 or 136 or 64 => slot.GetComponent<Collider>(),
        UnityWorldObjects.AudioSourceClass => slot.GetComponent<AudioCuePlayer>(),
        // a world-space canvas is ours, shown or hidden whole. a canvas group's fade has nothing here to land on
        223 => slot.GetComponent<Helio.UI.Canvas>(),
        _ => null,
    };

    // a path of child names down from the animator's object, the empty path the object itself
    private static Slot? At(Slot root, string path)
    {
        var at = root;
        if (path.Length == 0)
            return at;
        foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            at = at.FindChild(name);
            if (at == null)
                return null;
        }
        return at;
    }

    private static void Field(ImportedAvatarAnimator animator, UnityBinding key, ImportedAnimatorChannel channel, IField field, HashSet<IWorldElement> claimed)
    {
        if (field.IsDriven || !claimed.Add(field))
            return;
        var entry = animator.Bindings.Add();
        entry.Path.Value = key.Path;
        entry.ClassId.Value = key.ClassId;
        entry.Property.Value = key.Attribute;
        entry.Script.Value = key.Script ?? "";
        entry.Channel.Value = channel;
        entry.Rest.Value = field.BoxedValue switch
        {
            bool v => new float4(v ? 1f : 0f, 0, 0, 0),
            float v => new float4(v, 0, 0, 0),
            float3 v => new float4(v.x, v.y, v.z, 0),
            floatQ v => new float4(v.x, v.y, v.z, v.w),
            _ => float4.Zero,
        };
        entry.Target.DriveTarget(field);
    }
}
