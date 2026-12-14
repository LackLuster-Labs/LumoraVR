// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;

namespace Lumora.Godot.Hooks;

public abstract class NodeBackedComponentHook<D, N> : ComponentHook<D>
    where D : ImplementableComponent<IHook>
    where N : Node
{
    private N _node = null!;

    public N PlatformNode => _node;

    protected abstract N CreatePlatformNode();

    protected abstract void SyncProperties();

    protected virtual string NodeName => GetType().Name.Replace("Hook", "");

    // true when CreatePlatformNode names the node itself, reading the name back is a native call and two allocations
    protected virtual bool NamesItsNode => false;

    public override void Initialize()
    {
        base.Initialize();

        _node = CreatePlatformNode();
        if (_node != null)
        {
            if (!NamesItsNode && string.IsNullOrEmpty(_node.Name))
                _node.Name = NodeName;
            attachedNode.AddChild(_node);
        }

        OnAfterAttach();
    }

    public override void ApplyChanges()
    {
        if (_node == null || !GodotObject.IsInstanceValid(_node))
            return;
        SyncProperties();
    }

    protected virtual void OnAfterAttach() { }

    // for hooks whose node type depends on owner state, like a light switching between DirectionalLight3D,
    // OmniLight3D and SpotLight3D
    protected void ReplacePlatformNode(N newNode)
    {
        if (_node != null && GodotObject.IsInstanceValid(_node))
            _node.QueueFree();

        _node = newNode;
        if (_node != null)
        {
            if (!NamesItsNode && string.IsNullOrEmpty(_node.Name))
                _node.Name = NodeName;
            attachedNode.AddChild(_node);
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld && _node != null && GodotObject.IsInstanceValid(_node))
            _node.QueueFree();
        _node = null!;
        base.Destroy(destroyingWorld);
    }
}
