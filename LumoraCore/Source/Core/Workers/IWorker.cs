// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core;

// sync members are found by reflection at init
public interface IWorker : IWorldElement
{
    Type WorkerType { get; }

    string WorkerTypeName { get; }

    IField TryGetField(string name);

    IField<T> TryGetField<T>(string name);

    IEnumerable<IWorldElement> GetReferencedObjects(bool assetRefOnly, bool persistentOnly = true);
}
