// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Persistence;

public enum DataTreeNodeType
{
    Value,
    List,
    Dictionary,
}

public abstract class DataTreeNode
{
    public abstract DataTreeNodeType NodeType { get; }

    // depth first, this node then its descendants in order. one walk with its own stack
    // nested iterators pass every node up through each ancestor, 13 s to find the assets of a
    // few-hundred-thousand-slot package, a fucking joke -xlinka
    public IEnumerable<DataTreeNode> EnumerateTree()
    {
        var pending = new Stack<DataTreeNode>();
        var children = new List<DataTreeNode>();
        pending.Push(this);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;
            children.Clear();
            if (node is DataTreeDictionary dictionary)
                children.AddRange(dictionary.Children.Values);
            else if (node is DataTreeList list)
                children.AddRange(list.Children);
            for (int i = children.Count - 1; i >= 0; i--)
                pending.Push(children[i]);
        }
    }
}
