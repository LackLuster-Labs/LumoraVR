// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// graph-owned collections map to lists and component SyncLists do not - xlinka
internal static partial class PackageNodeTable
{
    private static void DataLists()
    {
        Same(s => ListAction(s, "ListAdd", "OnAdded", ("Element", "item")), "AddObject", "AddValue");
        Same(s => ListAction(s, "ListClear", "OnCleared"), "Clear");
        Same(s => ListAction(s, "ListInsertAt", "OnInserted", ("Index", "index"), ("Element", "item")), "InsertAtObject", "InsertAtValue");
        Same(s => ListAction(s, "ListRemoveAt", "OnRemoved", ("Index", "index")), "RemoveAt");
        Same(s =>
        {
            if (ListAction(s, "ListRemoveAll", "OnRemoved", ("Element", "item")) is { } remove)
                s.Out("RemovedCount", remove, "removed");
        }, "RemoveAllObject", "RemoveAllValue");

        // index == count appends an item - xlinka
        Same(s => ListAction(s, "ListSetAt", "OnSet", ("Index", "index"), ("Element", "item")), "SetAtObject", "SetAtValue");

        // a missing item takes the failure exit - xlinka
        Same(s =>
        {
            if (ListType(s, out var item) is not { } list)
                return;
            string remove = s.Add("ListRemove", item);
            s.In("Collection", remove, "list");
            s.In("Element", remove, "item");
            s.Op("", remove);
            string found = s.Add("If");
            s.Wire(remove, "removed", found, "condition");
            s.Flow(remove, ActionNode.NextExit, found);
            s.Exit("OnRemoved", found, "true");
            s.Exit("OnFail", found, "false");
            s.Exit("OnFail", remove, ActionNode.FailedExit);
        }, "RemoveObject", "RemoveValue");

        Same(s => ListRead(s, "ListContains", "found", ("Value", "item")), "ContainsObject", "ContainsValue", "ReadOnlyContainsObject", "ReadOnlyContainsValue");
        Same(s => ListRead(s, "ListIsEmpty", "empty"), "IsEmpty", "ReadOnlyIsEmpty");
        Same(s => ListRead(s, "ListCount", "result"), "Count", "ReadOnlyCount");
        Same(s => ListRead(s, "ListGetAt", "item", ("Index", "index")), "GetAtObject", "ReadOnlyGetAtObject", "ReadOnlyGetAtValue");

        // no list = index 0 in the package, -1 in ours
        Same(s => ListRead(s, "ListIndexOf", "index", ("Value", "item")), "IndexOfObject", "IndexOfValue", "ReadOnlyIndexOfObject", "ReadOnlyIndexOfValue");

        // a script's list is never read-only
        On("IsReadOnly", s =>
        {
            if (ListType(s, out _) is null)
                return;
            s.OutConstant("", false);
        });

        Same(ForEach, "ForEachObject", "ForEachValue", "ForEachWithIndexObject", "ForEachWithIndexValue",
            "ReadOnlyForEachWithIndexObject", "ReadOnlyForEachWithIndexValue",
            "AsyncForEachObject", "AsyncForEachValue", "AsyncForEachWithIndexObject", "AsyncForEachWithIndexValue");
    }

    // null, failed, when the collection isnt one a script can hold
    // collection is the first generic arg, item the last when given
    private static string? ListType(PackageNodeScope s, out string item)
    {
        item = string.Empty;
        if (s.Node.Args.Count == 0)
        {
            s.Fail("its collection's type is not given");
            return null;
        }
        string collection = s.Node.Args[0];
        int open = collection.IndexOf('<');
        string kind = open < 0 ? collection : collection[..open];
        if (kind is "SyncRefList" or "SyncFieldList" or "SyncList" or "SyncAssetList" or "SyncElementList" or "ReplicatedDictionary" or "SyncDictionary")
        {
            s.Fail($"works on a {kind} kept in a component's field, which no script here can hold");
            return null;
        }
        bool listKind = kind is "RawArray" or "IReadOnlyList" or "IList" or "List" or "ICollection" or "IReadOnlyCollection" or "IEnumerable";
        // array type names lose their brackets in the stored node name so a plain collection type means its array - xlinka
        bool array = !listKind && open < 0;
        string? element = s.Node.Args.Count > 1 ? s.Node.Args[^1] : array ? kind.TrimEnd('[', ']') : open > 0 ? collection[(open + 1)..^1] : null;
        string? ours = element == null ? null : ObjectType(element);
        if (!(listKind || array) || ours == null || !ScriptTypes.TryGet($"list<{ours}>", out _))
        {
            s.Fail($"works on a {collection}, which has no counterpart here");
            return null;
        }
        item = ours;
        return $"list<{ours}>";
    }

    private static string? ListRead(PackageNodeScope s, string ours, string output, params (string Theirs, string Port)[] inputs)
    {
        if (ListType(s, out var item) is null)
            return null;
        string read = s.Add(ours, item);
        s.In("Collection", read, "list");
        foreach (var (theirs, port) in inputs)
            s.In(theirs, read, port);
        s.Out("", read, output);
        return read;
    }

    // package OnDone maps to next, OnFail to failed
    private static string? ListAction(PackageNodeScope s, string ours, string done, params (string Theirs, string Port)[] inputs)
    {
        if (ListType(s, out var item) is null)
            return null;
        string act = s.Add(ours, item);
        s.In("Collection", act, "list");
        foreach (var (theirs, port) in inputs)
            s.In(theirs, act, port);
        s.Op("", act);
        s.Exit(done, act, ActionNode.NextExit);
        s.Exit("OnFail", act, ActionNode.FailedExit);
        return act;
    }

    // the package fires LoopFailed when the body changes the list. ours takes the count on entry and never fails so
    // LoopFailed never fires. no list = both go straight to LoopEnd
    private static void ForEach(PackageNodeScope s)
    {
        if (ListType(s, out var item) is not { } list)
            return;
        bool reverse = s.Wired("Reverse");
        string loop, element, index, body, done;
        if (!reverse)
        {
            loop = s.Add("ForEachItem", item);
            Waits(s, loop);
            s.In("Collection", loop, "list");
            (element, index, body, done) = ("item", "index", "body", "completed");
        }
        else
        {
            // Reverse on, walk by index from count down and read each item at its index
            string count = s.Add("ListCount", item);
            s.In("Collection", count, "list");
            loop = s.Add("For");
            Waits(s, loop);
            s.Wire(count, "result", loop, "count");
            s.In("Reverse", loop, "reverse");
            string at = s.Add("ListGetAt", item);
            s.In("Collection", at, "list");
            s.Wire(loop, "index", at, "index");
            (body, done, index) = ("body", "completed", "index");
            element = "item";
            KeepTurn(s, loop, at, element, loop, index, body, item);
            Close(s, loop, done);
            return;
        }
        KeepTurn(s, loop, loop, element, loop, index, body, item);
        Close(s, loop, done);
    }

    // the package's waiting For Each is ours with its turns waiting
    private static void Waits(PackageNodeScope s, string loop)
    {
        if (s.Node.Class.StartsWith("Async", StringComparison.Ordinal))
            s.Set(loop, "waits", true);
    }

    // item and index are kept per turn so a body that waits still reads its own afterwards
    private static void KeepTurn(PackageNodeScope s, string loop, string itemNode, string itemPort, string indexNode, string indexPort, string body, string item)
    {
        string from = loop;
        string exit = body;
        foreach (var (theirs, node, port, type) in new[] { ("Element", itemNode, itemPort, item), ("Index", indexNode, indexPort, "int") })
        {
            if (!s.IsRead(theirs))
                continue;
            string kept = s.Add("StoredValue", type);
            string keep = s.Add("WriteValue", type);
            s.Set(keep, "var", kept);
            s.Wire(node, port, keep, "value");
            s.Flow(from, exit, keep);
            (from, exit) = (keep, ActionNode.NextExit);
            s.Out(theirs, kept, "value");
        }
        s.Exit("LoopIteration", from, exit);
    }

    private static void Close(PackageNodeScope s, string loop, string done)
    {
        s.Exit("LoopEnd", loop, done);
        if (s.Node.Class.StartsWith("Async", StringComparison.Ordinal))
            s.Problem("its turns waited on each other; here they run back to back");
        if (!s.Wired("LoopStart"))
        {
            s.Op("", loop);
            return;
        }
        string first = s.Add("Sequence");
        s.Op("", first);
        s.Exit("LoopStart", first, "out0");
        s.Flow(first, "out1", loop);
    }
}
