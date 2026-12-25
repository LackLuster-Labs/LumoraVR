// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

// an item's pass, see ItemLookShader and ItemPasses. one material every covered renderer shares, made by this item
// for them alone and never anyone's surface material. values change on it in place, a new set of steps swaps its
// shader in place, and a renderer only applies its materials again when the pass starts or stops drawing on it
// - xlinka
[ImplementableHook(typeof(ItemPostProcessing))]
public sealed class ItemPostProcessingHook : ComponentHook<ItemPostProcessing>
{
    // first of the see-through pass, after every solid surface and before the item's own see-through parts and
    // everything else see-through, which then land on top as they are
    private const int PassPriority = -128;

    private static readonly Dictionary<ItemLookShader.Steps, Shader> _shaders = new();

    private ShaderMaterial? _pass;
    private ItemLookShader.Steps _steps;
    private readonly Dictionary<string, object> _sent = new();
    private readonly PostLook _look = new();
    private readonly PostLookLayer _layer = new();
    private Texture3D? _sentTable;
    private bool _tableSent;
    private readonly List<object> _reach = new();
    private readonly List<object> _moved = new();
    private readonly List<MeshRenderer> _meshes = new();
    private readonly List<SkinnedMeshRenderer> _skinned = new();
    private VolumeTextureAsset? _tableSource;
    private bool _tableWaiting;
    private bool _includeChildren;

    // what a renderer reads as it applies its materials, see ItemPasses
    internal readonly ItemPassBook<Material>.Item Entry = new();

    protected override bool ReadsNodePose => false;

    public static IHook<ItemPostProcessing> Constructor() => new ItemPostProcessingHook();

    public override void Initialize()
    {
        base.Initialize();
        ItemPasses.Add(this);
        // the world switch and the viewer's setting reach items through its tick
        WorldLook.Wake(attachedNode);
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null)
            return;
        bool grades = Owner.Look(_look, _layer);
        bool draws = ItemPassBook<Material>.ItemDraws(grades, Owner.Enabled, WorldEffectRules.IsPersonal(Owner),
            WorldEffectRules.AllowsPeoples(Owner.World), SkyEnvironment.WorldPostAllowed);
        var steps = draws ? ItemLookShader.StepsOf(_look) : ItemLookShader.Steps.None;
        bool reachMoved = Owner.IncludeChildren.Value != _includeChildren;
        _includeChildren = Owner.IncludeChildren.Value;

        if (draws)
        {
            var pass = _pass ??= new ShaderMaterial { RenderPriority = PassPriority };
            if (steps != _steps || pass.Shader == null)
            {
                pass.Shader = ShaderFor(steps);
                _sent.Clear();
                _tableSent = false;
            }
            _steps = steps;
            Send(pass, _look);
            Entry.Pass = pass;
        }

        if (draws != Entry.Draws || reachMoved)
        {
            Entry.Draws = draws;
            Reach();
            ItemPasses.Book.Moved(Entry, _reach, _moved);
            ReapplyMoved();
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        ItemPasses.Remove(this);
        ItemPasses.Book.Gone(Entry, _moved);
        if (!destroyingWorld)
        {
            Reach();
            foreach (var renderer in _reach)
                _moved.Add(renderer);
            ReapplyMoved();
        }
        _moved.Clear();
        _reach.Clear();
        _pass = null;
        _tableSource = null;
        base.Destroy(destroyingWorld);
    }

    // the world switch or the viewer's setting moved
    internal void Recheck()
    {
        if (Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();
    }

    internal void CheckTable()
    {
        if (_tableWaiting && TableTexture(_tableSource) != null && Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();
    }

    private static Shader ShaderFor(ItemLookShader.Steps steps)
    {
        if (!_shaders.TryGetValue(steps, out var shader) || !GodotObject.IsInstanceValid(shader))
            _shaders[steps] = shader = new Shader { Code = ItemLookShader.Code(steps) };
        return shader;
    }

    // only what moved goes to the material
    private void Send(ShaderMaterial pass, PostLook look)
    {
        ItemLookShader.Uniforms(look, _steps, (name, value) => Put(pass, name, value), (name, value) => Put(pass, name, value));
        _tableWaiting = false;
        _tableSource = null;
        if ((_steps & ItemLookShader.Steps.Table) == 0)
            return;
        _tableSource = look.Tables[look.TableCount - 1].Source;
        var texture = TableTexture(_tableSource);
        // a table still uploading draws nothing of itself till it lands
        if (texture == null)
        {
            _tableWaiting = _tableSource != null;
            Put(pass, "table_mix", 0f);
        }
        if (!_tableSent || !ReferenceEquals(_sentTable, texture))
        {
            pass.SetShaderParameter("table_0", texture!);
            _sentTable = texture;
            _tableSent = true;
        }
    }

    private void Put(ShaderMaterial pass, string name, float value)
    {
        if (_sent.TryGetValue(name, out var held) && held is float before && before == value)
            return;
        pass.SetShaderParameter(name, value);
        _sent[name] = value;
    }

    private void Put(ShaderMaterial pass, string name, float3 value)
    {
        if (_sent.TryGetValue(name, out var held) && held is float3 before && before == value)
            return;
        pass.SetShaderParameter(name, new Vector3(value.x, value.y, value.z));
        _sent[name] = value;
    }

    private static Texture3D? TableTexture(VolumeTextureAsset? source)
        => source?.Hook is VolumeTextureAssetHook { IsValid: true } hook ? hook.GodotTexture : null;

    // the renderers this item reaches now, its slot's own and with IncludeChildren every one under it
    private void Reach()
    {
        _reach.Clear();
        var slot = Owner?.Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        _meshes.Clear();
        _skinned.Clear();
        if (_includeChildren)
        {
            slot.GetComponentsInChildren(_meshes);
            slot.GetComponentsInChildren(_skinned);
        }
        else
        {
            _meshes.AddRange(slot.GetComponents<MeshRenderer>());
            _skinned.AddRange(slot.GetComponents<SkinnedMeshRenderer>());
        }
        _reach.AddRange(_meshes);
        _reach.AddRange(_skinned);
        _meshes.Clear();
        _skinned.Clear();
    }

    private void ReapplyMoved()
    {
        foreach (var renderer in _moved)
            ItemPasses.Reapply(renderer);
        _moved.Clear();
        _reach.Clear();
    }
}
