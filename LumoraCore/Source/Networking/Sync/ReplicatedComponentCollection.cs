// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Sync;

public class ReplicatedComponentCollection<C> : ReplicatedObjectCollection<C> where C : ComponentBase<C>
{
    protected override void EncodeElement(BinaryWriter writer, C element)
    {
        if (element == null)
        {
            writer.Write("");
            return;
        }

        World?.Workers?.EncodeType(writer, element.GetType());
    }

    protected override C DecodeElement(BinaryReader reader)
    {
        throw new InvalidOperationException("ReplicatedComponentCollection requires CreateElementWithKey.");
    }

    protected override void SkipElement(BinaryReader reader)
    {
        if (World?.Workers != null)
        {
            World.Workers.DecodeType(reader);
            return;
        }

        int index = (int)reader.Read7BitEncoded();
        if (index == 0)
        {
            _ = reader.ReadString();
        }
    }

    protected override C CreateElementWithKey(RefID key, BinaryReader reader)
    {
        if (World?.Workers == null)
            return null!;

        var type = World.Workers.DecodeType(reader);
        if (type == null || !typeof(C).IsAssignableFrom(type))
        {
            LumoraLogger.Error($"WorkerCollection: Unknown component type for {key}");
            return null!;
        }

        // userspace-only components are never accepted from replication, forged host snapshot included
        // skip just this entry so the rest of the batch still loads
        if (ComponentExecutionPolicy.IsUserspaceOnly(type))
        {
            LumoraLogger.Warn($"WorkerCollection: refused userspace-only component {type.Name} for {key}");
            return null!;
        }
        return (C)WorkerManager.Instantiate(type);
    }
}
