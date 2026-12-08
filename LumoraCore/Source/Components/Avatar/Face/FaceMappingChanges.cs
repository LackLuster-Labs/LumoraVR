// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Avatar;

internal static class FaceMappingChanges
{
    internal static void Watch<T>(SyncFieldList<T> list, Action changed)
    {
        list.ElementsAdded += Added;
        list.ElementsRemoving += Removing;
        list.ElementsRemoved += Removed;

        void ValueChanged(IChangeable member) => changed();

        void Added(SyncElementList<Sync<T>> entries, int index, int count)
        {
            for (int i = index; i < index + count; i++)
                entries[i].Changed += ValueChanged;
            changed();
        }

        void Removing(SyncElementList<Sync<T>> entries, int index, int count)
        {
            for (int i = index; i < index + count; i++)
                entries[i].Changed -= ValueChanged;
        }

        void Removed(SyncElementList<Sync<T>> entries, int index, int count) => changed();
    }
}
