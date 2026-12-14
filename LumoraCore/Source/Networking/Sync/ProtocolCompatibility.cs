// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Lumora.Core.Networking.Sync;

// hashes the schema not a binary so same-source builds match across platforms
// per-join response salts it with the hosts random nonce so each join gives a distinct value -xlinka
public static class ProtocolCompatibility
{
    // bump when wire formats, handshakes or encoders change outside the component schema.
    // User members and nested row layouts are not covered by the schema hash - xlinka
    private const int ProtocolVersion = 24;

    private static byte[]? _baseHash;
    private static readonly object _lock = new();

    // same on every platform for the same source, cached after first use
    public static byte[] BaseHash
    {
        get
        {
            if (_baseHash != null)
            {
                return _baseHash;
            }
            lock (_lock)
            {
                _baseHash ??= ComputeBaseHash();
                return _baseHash;
            }
        }
    }

    private static byte[] ComputeBaseHash()
    {
        var types = new List<Type>(ComponentTypeRegistry.GetRegisteredTypes());
        // sort by full name so both peers serialize the schema identically -xlinka
        types.Sort((a, b) => string.CompareOrdinal(GetSchemaTypeName(a), GetSchemaTypeName(b)));

        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(ProtocolVersion);
            writer.Write(types.Count);

            foreach (var type in types)
            {
                writer.Write(GetSchemaTypeName(type));

                WorkerInitInfo info;
                try
                {
                    info = WorkerInitializer.GetInitInfo(type);
                }
                catch
                {
                    writer.Write(-1); // unreadable layout, still part of the digest, deterministically
                    continue;
                }

                var names = info.SyncMemberNames;
                var fields = info.SyncMemberFields;
                int count = names?.Length ?? 0;
                writer.Write(count);
                for (int i = 0; i < count; i++)
                {
                    writer.Write(names![i] ?? string.Empty);
                    writer.Write(GetSchemaTypeName(fields![i].FieldType));
                }
            }
        }

        ms.Position = 0;
        using var sha = SHA256.Create();
        return sha.ComputeHash(ms);
    }

    private static string GetSchemaTypeName(Type type)
    {
        if (type.IsArray)
        {
            string suffix = type.IsSZArray ? "[]" : type.GetArrayRank() == 1
                ? "[*]" : "[" + new string(',', type.GetArrayRank() - 1) + "]";
            return GetSchemaTypeName(type.GetElementType()!) + suffix;
        }
        if (type.IsByRef || type.IsPointer)
            return GetSchemaTypeName(type.GetElementType()!) + (type.IsByRef ? "&" : "*");
        if (type.IsGenericParameter)
            return (type.DeclaringMethod == null ? "!" : "!!") + type.GenericParameterPosition;
        if (!type.IsGenericType)
            return type.FullName ?? type.Name;

        // FullName sneaks the runtime assembly version into generic arguments - xlinka
        var definition = type.GetGenericTypeDefinition();
        var name = new StringBuilder(definition.FullName ?? definition.Name);
        name.Append('[');
        var arguments = type.GetGenericArguments();
        for (int i = 0; i < arguments.Length; i++)
        {
            if (i > 0)
                name.Append(',');
            name.Append(GetSchemaTypeName(arguments[i]));
        }
        return name.Append(']').ToString();
    }

    // SHA-256 of build identity then host's challenge nonce. identity folds in BaseHash, release, integrity verdict
    public static byte[] ComputeChallengeResponse(byte[] nonce)
    {
        var baseHash = Lumora.Core.Security.Integrity.BuildIdentity.Bytes;
        int nonceLen = nonce?.Length ?? 0;
        var buffer = new byte[baseHash.Length + nonceLen];
        Buffer.BlockCopy(baseHash, 0, buffer, 0, baseHash.Length);
        if (nonceLen > 0)
        {
            Buffer.BlockCopy(nonce!, 0, buffer, baseHash.Length, nonceLen);
        }
        using var sha = SHA256.Create();
        return sha.ComputeHash(buffer);
    }

    // constant-time compare against our build identity for this nonce
    public static bool Verify(byte[] nonce, byte[]? response)
    {
        if (response == null || response.Length == 0)
        {
            return false;
        }
        var expected = ComputeChallengeResponse(nonce);
        return CryptographicOperations.FixedTimeEquals(expected, response);
    }
}
