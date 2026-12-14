// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Persistence;

internal static class WorkerSaveLoad
{
    // member names of the preserved payload, written by the placeholder's normal member save. kept here so both
    // halves of the round trip live in one file
    private const string PreservedTypeMember = nameof(UnresolvedComponent.MissingType);
    private const string PreservedVersionMember = nameof(UnresolvedComponent.MissingTypeVersion);
    private const string PreservedDataMember = nameof(UnresolvedComponent.Data);

    public static DataTreeDictionary SaveWorker(Worker worker, SaveControl control)
    {
        var dictionary = new DataTreeDictionary();

        // preserved component saves AS WHAT IT WAS so a build with the type still finds it intact -xlinka
        if (worker is UnresolvedComponent { HasPreservedData: true } unresolved
            && !string.IsNullOrEmpty(unresolved.MissingType.Value))
        {
            dictionary.Add("Type", DataTreeValue.RawString(unresolved.MissingType.Value));
            dictionary.Add("Data", unresolved.Data.Node!);
            return dictionary;
        }

        dictionary.Add("Type", DataTreeValue.RawString(worker.WorkerTypeName));
        dictionary.Add("Data", worker.Save(control));
        return dictionary;
    }

    // pass the load's control when there is one, without it a migration can't see the file's version stamp and
    // version-ranged entries fall back to the ambient load
    public static (string typeName, DataTreeNode data) ExtractWorker(DataTreeNode node, LoadControl? control)
    {
        var dictionary = (DataTreeDictionary)node;
        var typeName = ((DataTreeValue)dictionary["Type"]).Extract<string>();
        var data = dictionary["Data"];


        var replacement = control?.ResolveReplacement(typeName, data)
            ?? LoadControl.ResolveWithoutVersion(typeName, data);

        if (replacement.Type != null)
            return (replacement.Type.FullName!, replacement.Data);

        // UNTRANSFORMED data under the files name, a migration that fired here aimed at a type this build lacks
        // and its half-applied output would reach a build that has the old type -xlinka
        LumoraLogger.Warn($"WorkerSaveLoad: type '{typeName}' does not resolve in this build - preserving its data as an inert placeholder.");

        var preserved = new DataTreeDictionary();
        preserved.Add(PreservedTypeMember, DataTreeValue.RawString(typeName));
        preserved.Add(PreservedVersionMember, control?.GetSavedTypeVersion(typeName) ?? 0);
        preserved.Add(PreservedDataMember, data);
        return (typeof(UnresolvedComponent).FullName!, preserved);
    }
}
