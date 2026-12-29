// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Utility;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private sealed partial class FeatureBuilder
    {
        private ImportedAvatarAnimator? _animator;
        private readonly Dictionary<string, ImportedAnimatorParameter> _animatorInputs = new(StringComparer.Ordinal);

        public bool LiveAnimator(UnityVrcPlan? plan, Uri? assetUri)
        {
            if (plan?.Program is not { } program)
                return false;
            if (assetUri == null)
            {
                _result.Notes.Add("The animator could not be stored, so its menu poses are converted one by one.");
                return false;
            }
            var holder = _model.AddSlot("Animator");
            var provider = holder.AttachComponent<ImportedAnimatorProvider>();
            provider.URL.Value = assetUri;
            var animator = holder.AttachComponent<ImportedAvatarAnimator>();
            _animator = animator;
            animator.Controller.Target = provider;
            animator.Root.Target = _model;
            animator.UnitScale.Value = _unit;
            animator.Gestures.Target = EnsureReader();
            animator.Voice.Target = _model.GetComponentInChildren<VisemeWeightDriver>();
            animator.InitializeForImport(program);

            Inputs(plan, program, holder, animator);
            // the same switch on several pages of the menu is one switch, the later ones show and set the first -xlinka
            var twins = new Dictionary<(string Parameter, float On, bool Momentary), AvatarToggle>();
            foreach (var entry in plan.Switches)
            {
                if (!entry.Live && entry.On.IsEmpty && entry.Off.IsEmpty)
                    continue;
                var toggle = NewToggle(entry.Path, entry.DefaultOn, entry.Group);
                toggle.Momentary.Value = entry.Momentary;
                toggle.Default.Value = entry.DefaultOn;
                toggle.Saved.Value = entry.Saved;
                Icon(plan, toggle.Icon, entry.Icon);
                if (twins.TryGetValue((entry.Parameter, entry.OnValue, entry.Momentary), out var first))
                {
                    toggle.Shares.Target = first;
                    continue;
                }
                twins[(entry.Parameter, entry.OnValue, entry.Momentary)] = toggle;
                var input = Input(entry.Parameter, program, holder, animator);
                input.Value.Value = entry.OffValue;
                input.Switches.Add(toggle.State);
                input.SwitchValues.Add(entry.OnValue);
                foreach (var also in entry.Also)
                {
                    var extra = Input(also, program, holder, animator);
                    extra.Switches.Add(toggle.State);
                    extra.SwitchValues.Add(entry.OnValue);
                }
                if (entry.Group.Length == 0) _toggleByParameter.TryAdd(entry.Parameter, toggle);
            }

            int bound = Bindings(program, animator);
            // a face whose own animator shuts the lids still blinks, whatever the descriptor says about lids - xlinka
            if (program.Graph.Bindings.Any(b => b.Key.Attribute.StartsWith("blendShape.", StringComparison.Ordinal) && LooksLikeBlink(b.Key.Attribute)))
            {
                _result.Notes.Remove(NoLidsNote);
                _result.Notes.Remove(NoBlinkShapeNote);
            }
            Audio(program, animator);
            _result.AnimationControllers++;
            _result.Animations += program.Clips.Count - program.StandInKeys.Count;
            _result.Gestures += plan.Gestures.Count;
            var layers = program.Controller.Layers;
            var playables = string.Join(", ", layers.GroupBy(l => l.Playable).Select(g => $"{PlayableName(g.Key)} {g.Count()}"));
            _result.Notes.Add($"Animator played live: {layers.Count} layers ({playables}), {bound} animated properties bound.");
            _result.Notes.AddRange(plan.Takeovers);
            var (standIns, ours, missing) = program.Missing();
            if (standIns > 0)
                _result.Notes.Add($"Animator: {standIns} motions the package leaves out play our own stand-in poses.");
            if (ours > 0)
                _result.Notes.Add($"Animator: {ours} walking, running and idle motions the package leaves out stay with our own locomotion.");
            if (missing > 0)
                _result.Notes.Add($"Animator: {missing} motions the package does not carry play as nothing.");
            return true;
        }

        // constraints over bones the animator also moves
        private HashSet<TransformConstraint> ConstraintsUnderAnimation(UnityAnimatorProgram program)
        {
            var restFed = new HashSet<TransformConstraint>();
            foreach (var binding in program.Graph.Bindings)
            {
                var key = binding.Key;
                if (binding.Parameter >= 0 || binding.Muscle || key.ClassId != 4 || key.Path.Length == 0)
                    continue;
                if (AnimatedObject(key.Path, program) is { } slot && HeldChannel(slot, key.Attribute) is { } held)
                    restFed.Add(held);
            }
            return restFed;
        }

        // the constraint on this slot that writes this transform channel
        private static TransformConstraint? HeldChannel(Slot slot, string attribute)
        {
            foreach (var c in slot.GetComponents<TransformConstraint>())
            {
                var kind = c.Kind.Value;
                bool writes = attribute switch
                {
                    "position" => kind is ConstraintKind.Parent or ConstraintKind.Position,
                    "rotation" => kind is ConstraintKind.Parent or ConstraintKind.Rotation or ConstraintKind.Aim or ConstraintKind.LookAt,
                    "scale" => kind == ConstraintKind.Scale,
                    _ => false,
                };
                if (writes)
                    return c;
            }
            return null;
        }

        private static bool LooksLikeBlink(string attribute)
            => attribute.Contains("blink", StringComparison.OrdinalIgnoreCase) || attribute.Contains("まばたき", StringComparison.Ordinal);

        private static string PlayableName(int playable) => playable switch
        {
            0 => "base",
            2 => "additive",
            3 => "gesture",
            4 => "action",
            5 => "FX",
            UnityAnimatorController.SittingPlayable => "sitting",
            _ => "other",
        };

        // one input per non built-in parameter the animator reads. inputs already under the avatar from bone chains
        // or contacts get reused by name
        private void Inputs(UnityVrcPlan plan, UnityAnimatorProgram program, Slot holder, ImportedAvatarAnimator animator)
        {
            foreach (var existing in _model.GetComponentsInChildren<ImportedAnimatorParameter>())
                if (!string.IsNullOrEmpty(existing.Parameter.Value) && _animatorInputs.TryAdd(existing.Parameter.Value, existing))
                    animator.Parameters.Add(existing);
            var graph = program.Graph;
            for (int i = 0; i < graph.ParameterNames.Count; i++)
            {
                var name = graph.ParameterNames[i];
                if (name.Length == 0 || UnityVrcPlan.IsBuiltin(name) || graph.ParameterTypes[i] == UnityAnimatorController.ParameterType.Trigger)
                    continue;
                Input(name, program, holder, animator);
            }
            var menu = new HashSet<string>(plan.Switches.Select(s => s.Parameter).Concat(plan.Sliders.Select(s => s.Parameter)), StringComparer.Ordinal);
            foreach (var input in _animatorInputs.Values)
            {
                var info = plan.Parameters.GetValueOrDefault(input.Parameter.Value);
                // parameter list sets sync. unlisted stays local to each machine unless a menu control sets it,
                // a build tool lists those at upload, synced
                input.Synced.Value = info?.Synced ?? menu.Contains(input.Parameter.Value);
                input.Saved.Value = info?.Saved ?? true;
                input.Default.Value = program.Defaults.GetValueOrDefault(input.Parameter.Value);
            }
        }

        private ImportedAnimatorParameter Input(string name, UnityAnimatorProgram program, Slot holder, ImportedAvatarAnimator animator)
        {
            if (_animatorInputs.TryGetValue(name, out var found))
                return found;
            var parameters = holder.FindChild("Parameters", recursive: false) ?? holder.AddSlot("Parameters");
            var input = parameters.AttachComponent<ImportedAnimatorParameter>();
            input.Parameter.Value = name;
            input.Value.Value = program.Defaults.GetValueOrDefault(name);
            animator.Parameters.Add(input);
            _animatorInputs[name] = input;
            return input;
        }

        // object for a clip path, under the merge it came in with, else from the avatar root
        private Slot? AnimatedObject(string path, UnityAnimatorProgram program)
        {
            if (_nodes.AtPath(path) is { } slot)
                return slot;
            foreach (var prefix in program.PathPrefixes)
                if (path.StartsWith(prefix + "/", StringComparison.Ordinal) && _nodes.AtPath(path[(prefix.Length + 1)..]) is { } root)
                    return root;
            return null;
        }

        // a curve on an object the package never had moves nothing in the package either, only an object lost on the way gets a line - xlinka
        private bool InSource(string path, UnityAnimatorProgram program)
        {
            if (_nodes.InSource(path))
                return true;
            foreach (var prefix in program.PathPrefixes)
                if (path.StartsWith(prefix + "/", StringComparison.Ordinal) && _nodes.InSource(path[(prefix.Length + 1)..]))
                    return true;
            return false;
        }

        private int Bindings(UnityAnimatorProgram program, ImportedAvatarAnimator animator)
        {
            var graph = program.Graph;
            int bound = 0;
            var materialGroups = new Dictionary<(string Path, int ClassId, string Property), List<int>>();
            var swaps = new Dictionary<int, HashSet<int>>();
            foreach (var clip in graph.Clips)
                foreach (var track in clip.References)
                {
                    if (!swaps.TryGetValue(track.Binding, out var values))
                        swaps[track.Binding] = values = new HashSet<int>();
                    values.UnionWith(track.Values.Where(v => v >= 0));
                }
            var claimed = new HashSet<IWorldElement>();
            var rig = _model.GetComponent<HumanoidRig>();
            var restFed = ConstraintsUnderAnimation(program);

            for (int b = 0; b < graph.Bindings.Count; b++)
            {
                var binding = graph.Bindings[b];
                var key = binding.Key;
                if (binding.Parameter >= 0 || binding.Muscle)
                    continue;
                if (key.Attribute.StartsWith("material.", StringComparison.Ordinal))
                {
                    var (property, _) = MaterialChannel(key.Attribute);
                    var group = (key.Path, key.ClassId, "material." + property);
                    if (!materialGroups.TryGetValue(group, out var list))
                        materialGroups[group] = list = new List<int>();
                    list.Add(b);
                    continue;
                }
                if (key.ClassId == 4 && key.Path.Length == 0)
                {
                    Skip("moves of the avatar's own placement");
                    continue;
                }
                var slot = AnimatedObject(key.Path, program);
                if (slot == null)
                {
                    if (InSource(key.Path, program))
                        Skip("animation targets not present in the imported model");
                    continue;
                }
                if (key.ClassId == 4)
                {
                    // the body solver poses humanoid bones over anything an animation does to them
                    if (key.Attribute != "scale" && rig != null && rig.GetBoneType(slot) != BodyNode.NONE)
                    {
                        Skip("turns of body bones the body pose owns");
                        continue;
                    }
                    // a channel a constraint also writes plays into the constraint's own rest, which it holds when let go
                    var held = HeldChannel(slot, key.Attribute);
                    switch (key.Attribute)
                    {
                        case "position": bound += Bind(key, ImportedAnimatorChannel.Position, held?.RestPosition ?? slot.LocalPosition) ? 1 : 0; break;
                        case "rotation": bound += Bind(key, ImportedAnimatorChannel.Rotation, held?.RestRotation ?? slot.LocalRotation) ? 1 : 0; break;
                        case "scale": bound += Bind(key, ImportedAnimatorChannel.Scale, held?.RestScale ?? slot.LocalScale) ? 1 : 0; break;
                    }
                    continue;
                }
                if (binding.Kind == UnityAnimatorGraph.ValueKind.Reference)
                {
                    if (SlotOf(slot, key.Attribute) is not { } target)
                    {
                        Skip("swaps of things other than materials");
                        continue;
                    }
                    if (target.IsDriven || !claimed.Add(target))
                    {
                        Skip("material swaps on a slot something else drives");
                        continue;
                    }
                    var entry = animator.Bindings.Add();
                    entry.Path.Value = key.Path; entry.ClassId.Value = key.ClassId; entry.Property.Value = key.Attribute; entry.Script.Value = key.Script ?? "";
                    entry.Channel.Value = ImportedAnimatorChannel.Material;
                    entry.Materials.Add().Target = target.Target;
                    entry.MaterialKeys.Add("");
                    foreach (int value in swaps.GetValueOrDefault(b) ?? new HashSet<int>())
                    {
                        var guid = graph.References[value].Guid;
                        if (guid == null || _materialFor?.Invoke(guid) is not { } material)
                            continue;
                        entry.Materials.Add().Target = material;
                        entry.MaterialKeys.Add(guid);
                    }
                    entry.MaterialSlot.DriveTarget(target);
                    bound++;
                    continue;
                }
                if (key.ClassId == 82 && key.Attribute != "m_Enabled")
                {
                    if (AudioField(slot, key.Attribute) is { } audio)
                        bound += Bind(key, ImportedAnimatorChannel.Number, audio) ? 1 : 0;
                    else
                        Skip("changes to " + key.Attribute);
                    continue;
                }
                switch (Classify(key))
                {
                    case Target.Active:
                        bound += Bind(key, ImportedAnimatorChannel.Boolean, slot.ActiveSelf) ? 1 : 0;
                        break;
                    case Target.Enabled:
                        {
                            bool any = false;
                            foreach (var component in EnabledTargets(slot, key).ToList())
                            {
                                // switching off a constraint over an animated bone hands the bone back to the animation,
                                // so the on switch drives how fully it holds and the bone plays its rest while it is off
                                if (component is TransformConstraint gate && restFed.Contains(gate) && key.Attribute is "IsActive" or "m_Active" or "m_IsContraintActive")
                                {
                                    if (_constraintDocs.TryGetValue(gate, out var authored))
                                    {
                                        gate.Enabled.Value = (authored["m_Enabled"]?.Int(1) ?? 1) != 0;
                                        gate.Active.Value = ((authored["IsActive"] ?? authored["m_Active"] ?? authored["m_IsContraintActive"])?.Int(1) ?? 1) != 0 ? 1f : 0f;
                                    }
                                    any |= Bind(key, ImportedAnimatorChannel.Number, gate.Active);
                                    continue;
                                }
                                any |= Bind(key, ImportedAnimatorChannel.Boolean, component.Enabled);
                            }
                            if (any) bound++;
                            else Skip(key.ClassId == 114 ? "switches of scripts that do not come across" : "switches of other components");
                            break;
                        }
                    case Target.ConstraintWeight:
                    case Target.ConstraintSource:
                        if (ConstraintField(slot, key, Classify(key)) is { } field)
                            bound += Bind(key, ImportedAnimatorChannel.Number, field) ? 1 : 0;
                        else
                            Skip("constraint changes on constraints that do not come across");
                        break;
                    case Target.BlendShape:
                        if (slot.GetComponent<SkinnedMeshRenderer>() is { } renderer)
                        {
                            var entry = Entry(key, ImportedAnimatorChannel.BlendShape);
                            entry.Renderer.Target = renderer;
                            bound++;
                        }
                        else
                            Skip("shapes on meshes not in the package");
                        break;
                    default:
                        // an avatar constraint pinned to the world and let go again, a lock or drop switch
                        if (key.ClassId == 114 && key.Attribute == "FreezeToWorld" && ConstraintOn(slot, key) is { } frozen)
                        {
                            bound += Bind(key, ImportedAnimatorChannel.Boolean, frozen.FreezeToWorld) ? 1 : 0;
                            break;
                        }
                        if (key.ClassId == 114 && RigField(slot, key.Attribute, key.Script) is { } rigField)
                        {
                            bound += Bind(key, ImportedAnimatorChannel.Number, rigField) ? 1 : 0;
                            break;
                        }
                        // a skin's cull box held to its rest while the animation says so, as a clip hiding vertices does - xlinka
                        if (key.ClassId == 137 && key.Attribute == "m_UpdateWhenOffscreen" && slot.GetComponent<SkinnedMeshRenderer>() is { } skin)
                        {
                            bound += Bind(key, ImportedAnimatorChannel.Boolean, skin.UpdateWhenOffscreen) ? 1 : 0;
                            break;
                        }
                        if (key.ClassId == 114 && ChainSetting(slot, key.Attribute) is { } setting)
                        {
                            if (Bind(key, ImportedAnimatorChannel.ChainSetting, setting.Field))
                            {
                                animator.Bindings[^1].Rest.Value = new float4(setting.Saved, 0f, 0f, 0f);
                                bound++;
                            }
                            break;
                        }
                        Skip(key.ClassId == 114 ? "changes to script settings" : "changes to " + key.Attribute);
                        break;
                }
            }

            foreach (var ((path, classId, property), channels) in materialGroups)
            {
                var slot = AnimatedObject(path, program);
                if (slot == null)
                {
                    if (InSource(path, program))
                        Skip("animation targets not present in the imported model");
                    continue;
                }
                bool any = false;
                foreach (var material in OwnMaterials(slot))
                    foreach (var (field, channel) in MaterialTargets(material, property["material.".Length..]))
                        any |= Bind(new UnityBinding(path, classId, property, null), channel, field);
                if (any) bound++;
                else Skip("material values with nothing to land on");
            }
            return bound;

            ImportedAnimatorBinding Entry(UnityBinding key, ImportedAnimatorChannel channel)
            {
                var entry = animator.Bindings.Add();
                entry.Path.Value = key.Path; entry.ClassId.Value = key.ClassId;
                entry.Property.Value = key.Attribute; entry.Script.Value = key.Script ?? "";
                entry.Channel.Value = channel;
                return entry;
            }

            bool Bind(UnityBinding key, ImportedAnimatorChannel channel, IField field)
            {
                if (field.IsDriven || !claimed.Add(field))
                {
                    Skip("animation channels already driven by another component");
                    return false;
                }
                var entry = Entry(key, channel);
                entry.Rest.Value = field.BoxedValue switch
                {
                    bool v => new float4(v ? 1f : 0f, 0, 0, 0),
                    float v => new float4(v, 0, 0, 0),
                    float3 v => new float4(v.x, v.y, v.z, 0),
                    floatQ v => new float4(v.x, v.y, v.z, v.w),
                    colorHDR v => new float4(v.r, v.g, v.b, v.a),
                    float4 v => v,
                    _ => float4.Zero,
                };
                entry.Target.DriveTarget(field);
                return true;
            }
        }

        // the chain field an animated setting lands on and the setting's saved value, the object's first chain - xlinka
        private (Sync<float> Field, float Saved)? ChainSetting(Slot slot, string attribute)
        {
            if (!_result.Scripts.TryGetValue(slot, out var built))
                return null;
            SpringChain? chain = null;
            foreach (var component in built)
                if (component is SpringChain { IsDestroyed: false } found)
                {
                    chain = found;
                    break;
                }
            if (chain == null)
                return null;
            foreach (var part in _candidate.Chains)
            {
                if (!ReferenceEquals(_nodes.Resolve(part.Node), slot))
                    continue;
                if (ChainSettingField(chain, part, attribute) is not { } field || part.Doc[attribute]?.Text is not { Length: > 0 })
                    return null;
                return (field, part.Doc[attribute]!.Float());
            }
            return null;
        }

        // material slot from a swap curve attribute, "m_Materials.Array.data[2]" is the third
        private static AssetRef<MaterialAsset>? SlotOf(Slot slot, string attribute)
        {
            const string prefix = "m_Materials.Array.data[";
            if (!attribute.StartsWith(prefix, StringComparison.Ordinal))
                return null;
            int close = attribute.IndexOf(']');
            if (close < 0 || !int.TryParse(attribute.AsSpan(prefix.Length, close - prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                return null;
            var materials = MaterialSlotsOf(slot);
            return index >= 0 && index < materials.Count ? materials[index] : null;
        }

        private IEnumerable<(IField Field, ImportedAnimatorChannel Channel)> MaterialTargets(MaterialProvider material, string property)
        {
            if (material is PoiyomiMaterial poiyomi)
            {
                if (PoiyomiLockedNames.NamesAnother(material, property))
                    yield break;
                if (poiyomi.Ensure(PoiyomiLockedNames.Original(material, property)) is { } param)
                    yield return (param.Value, ImportedAnimatorChannel.Vector);
                yield break;
            }
            // a converted shader keeps the property names as its uniforms
            if (material is Lumora.Core.Components.Assets.CustomShaderMaterial custom)
            {
                foreach (var param in custom.Parameters)
                    if (param.Name.Value == property && param.Type.Value != ShaderUniformType.Texture2D)
                    {
                        yield return (param.Value, ImportedAnimatorChannel.Vector);
                        break;
                    }
                yield break;
            }
            var kind = MaterialProperty(property);
            if (kind == null)
                yield break;
            if (ColorField(material, kind.Value) is { } color)
                yield return (color, ImportedAnimatorChannel.Color);
            else if (FloatField(material, kind.Value) is { } number)
                yield return (number, ImportedAnimatorChannel.Number);
            else if (material is ToonExtendedMaterial toon && kind.Value is MaterialValue.Hue)
                yield return (toon.HueShift, ImportedAnimatorChannel.Number);
            else if (material is ToonExtendedMaterial toonSaturation && kind.Value is MaterialValue.Saturation)
                yield return (toonSaturation.Saturation, ImportedAnimatorChannel.Number);
        }

        private void Audio(UnityAnimatorProgram program, ImportedAvatarAnimator animator)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var clips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var behaviour in program.Graph.Behaviours)
            {
                if (behaviour is not UnityAnimatorGraph.PlayAudio audio)
                    continue;
                if (paths.Add(audio.Path))
                {
                    if (AudioCueAt(audio.Path) is { } cue)
                    {
                        animator.AudioPlayers.Add(cue);
                        animator.AudioPaths.Add(audio.Path);
                    }
                    else
                        Skip("audio a state plays on objects not in the package");
                }
                foreach (var key in audio.Source.Clips)
                {
                    var guid = UnityAnimatorController.Untag(key).Guid;
                    if (clips.Add(guid) && AudioClipFor(guid) is { } clip)
                    {
                        animator.AudioClips.Add().Target = clip;
                        animator.AudioClipKeys.Add(guid);
                    }
                }
            }
        }

        public void BodyAnimators(UnityVrcPlan? plan, UnityModelMeta? meta = null)
        {
            if (plan == null || _animator is not { } animator || plan.Program is not { } program)
                return;
            foreach (var entry in plan.Sliders)
                if (_sliderFor.TryGetValue(entry, out var slider) && !slider.IsDestroyed)
                {
                    slider.Saved.Value = entry.Saved;
                    Icon(plan, slider.Icon, entry.Icon);
                }
            if (program.Graph.MuscleBindings.Length == 0 || _model.GetComponent<HumanoidRig>() is not { } rig)
                return;
            var body = _model.GetComponent<ImportedBodyAnimation>() ?? _model.AttachComponent<ImportedBodyAnimation>();
            if (body.Rig.Target == null)
                body.Capture(rig, meta?.HumanRestRotations());
            body.Sources.Add(animator);
        }

        private readonly Dictionary<string, ImageProvider> _icons = new(StringComparer.OrdinalIgnoreCase);

        // menu control icon from the package, stored with the avatar's other assets
        private void Icon(UnityVrcPlan plan, AssetRef<TextureAsset> icon, string? guid)
        {
            if (string.IsNullOrEmpty(guid) || !plan.IconFiles.TryGetValue(guid, out var source))
                return;
            if (!_icons.TryGetValue(guid, out var provider))
            {
                var holder = MenuSlot().FindChild("Icons", recursive: false) ?? MenuSlot().AddSlot("Icons");
                provider = holder.AttachComponent<ImageProvider>();
                provider.WrapModeU.Value = TextureWrapMode.Clamp;
                provider.WrapModeV.Value = TextureWrapMode.Clamp;
                _icons[guid] = provider;
                var db = _localDB;
                if (db == null)
                    provider.URL.Value = new Uri(source.File);
                else
                    holder.World?.StartTask(async () =>
                    {
                        await WorldContext.ToBackground();
                        string uri;
                        try
                        {
                            var bytes = await System.IO.File.ReadAllBytesAsync(source.File).ConfigureAwait(false);
                            uri = await db.SaveAssetAsync(bytes, source.Extension).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Logging.Logger.Warn($"UnityPackage: menu icon {guid} could not be stored: {ex.Message}");
                            return;
                        }
                        await WorldContext.ToWorld();
                        if (!provider.IsDestroyed && !string.IsNullOrEmpty(uri))
                            provider.URL.Value = new Uri(uri);
                    });
            }
            icon.Target = provider;
        }
    }
}
