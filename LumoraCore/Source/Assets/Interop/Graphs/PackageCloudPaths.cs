// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Components.Variables;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets.Interop;

// remap cloud definitions under the importers account with the original owner in the subpath
// keep owner prefixes distinct so definitions cannot collide - xlinka
internal static class PackageCloudPaths
{
    private static readonly string[] Own = { "variable_owner_unsafe" };
    private static readonly string[] Listing = { "definition_owner" };

    // definitions already asked for, per import = the conversions index, the root its components came in under
    private static readonly ConditionalWeakTable<object, HashSet<string>> Asked = new();

    // null when signed out, nobody to own them
    public static string? Importer => CloudVariables.Account;

    // path moved under the importer's account, null if the text isn't a path
    public static string? Moved(string? text, string importer)
    {
        if (!CloudVariablePath.TrySplit(text, out var owner, out var subpath))
            return null;
        string moved = (owner.StartsWith("U-", StringComparison.Ordinal) ? owner[2..] : owner) + "." + subpath;
        return CloudVariablePath.IsSubpath(moved) ? CloudVariablePath.Join(importer, moved) : null;
    }

    public static string? OwnerOf(string? text) => CloudVariablePath.TrySplit(text, out var owner, out _) ? owner : null;

    // true if the type maps to a script type cloud values support
    public static bool Holds(string? type)
        => type != null && ScriptTypes.TryGet(type, out var script) && CloudVariableValues.Supports(script.ClrType);

    // cloud value components, path moves like a nodes, owner too when its the account the path named, definitions get
    // made
    // signed out they stay as they came and link to nothing. run once the packages components are in place
    public static void MoveComponents(Slot root)
    {
        if (Importer is not { } importer || root.IsDestroyed)
            return;
        foreach (var component in root.GetComponentsInChildren<Component>())
        {
            if (component is not ICloudVariableLink link)
                continue;
            string? text = link.PathField.Value;
            if (Moved(text, importer) is not { } moved)
                continue;
            string? pathOwner = OwnerOf(text);
            link.PathField.Value = moved;
            if (link.OwnerField is { } owner && owner.Value == pathOwner)
                owner.Value = importer;
            Need(root, importer, moved, CloudVariableValues.TypeOf(link.ValueType));
        }
    }

    public static string DefinitionType(string scriptType) => CloudVariableValues.TypeOf(ScriptTypes.Get(scriptType).ClrType);

    // makes the moved paths definition on the importers account unless it exists, once per import scope. off the main thread
    public static void Need(object scope, string importer, string movedPath, string definitionType)
    {
        var cache = CloudVariables.Cache;
        if (cache == null || !CloudVariablePath.TrySplit(movedPath, out _, out var subpath))
            return;
        var asked = Asked.GetOrCreateValue(scope);
        lock (asked)
        {
            if (!asked.Add(subpath))
                return;
        }
        var draft = new CloudVariableDefinitionDraft(definitionType, null, Own, Own, Listing, subpath);
        cache.Ensure(importer, draft).ContinueWith(done =>
        {
            var result = done.IsCompletedSuccessfully ? done.Result : null;
            if (result == null)
                LumoraLogger.Warn($"Package import: the cloud variable {movedPath} could not be set up on this account");
            else if (result.Error != null)
                LumoraLogger.Warn($"Package import: the cloud variable {movedPath} was not set up: {result.Error}");
            else if (result.Created)
                LumoraLogger.Log($"Package import: cloud variable {movedPath} ({result.Definition?.VariableType}) set up on this account");
        }, TaskScheduler.Default);
    }
}
