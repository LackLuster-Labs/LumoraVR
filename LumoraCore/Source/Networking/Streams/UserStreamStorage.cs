// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Networking.Streams;

// synced so clients get streams with matching RefIDs. User sets them up through OnElementAdded
public class UserStreamStorage : ReplicatedObjectCollection<Stream>
{
    public User Owner { get; private set; } = null!;

    public UserStreamStorage()
    {
    }

    // initialised with the user, a second init gives a second id and a stuck init phase and no later stream
    // replicates -xlinka
    public void Initialize(User user)
    {
        Owner = user;
    }

    public System.Collections.Generic.IEnumerable<Stream> Streams => Values;

    public void Update()
    {
        foreach (var stream in Values)
        {
            if (stream.Active)
            {
                stream.Update();
            }
        }
    }

    protected override void EncodeElement(BinaryWriter writer, Stream element)
    {
        var typeName = element.GetType().FullName;
        writer.Write(typeName ?? "");
    }

    protected override Stream DecodeElement(BinaryReader reader)
    {
        throw new InvalidOperationException("UserStreamStorage requires CreateElementWithKey");
    }

    protected override void SkipElement(BinaryReader reader)
    {
        reader.ReadString();
    }

    protected override Stream CreateElementWithKey(RefID key, BinaryReader reader)
    {
        return InstantiateStream(reader.ReadString());
    }

    // by reflection so any stream subtype replicates, but only a concrete Stream subclass with a public parameterless
    // ctor
    // the network doesnt get to instantiate arbitrary types -xlinka
    private static Stream InstantiateStream(string typeName)
    {
        var type = ResolveStreamType(typeName);
        if (type == null)
            throw new InvalidOperationException($"Rejected unknown or invalid stream type: '{typeName}'");

        return (Stream)Activator.CreateInstance(type)!;
    }

    private static Type? ResolveStreamType(string typeName)
    {
        if (string.IsNullOrEmpty(typeName))
            return null;

        // calling assembly + corelib first for built-in streams, then loaded assemblies
        var type = Type.GetType(typeName) ?? typeof(Stream).Assembly.GetType(typeName);
        if (type == null)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType(typeName);
                if (type != null)
                    break;
            }
        }

        if (type == null || type.IsAbstract
            || !typeof(Stream).IsAssignableFrom(type)
            || type.GetConstructor(Type.EmptyTypes) == null)
        {
            return null;
        }

        return type;
    }

    public override void Dispose()
    {
        base.Dispose();
    }
}
