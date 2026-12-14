// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Security.Cryptography;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// MachineID hashes the persistent RSA public key; nonce signatures prove key possession
// encrypt the private key at rest; account identity is checked separately - xlinka
public sealed class MachineIdentity
{
    private static readonly Lazy<MachineIdentity> _local = new(LoadOrCreate);

    public static MachineIdentity Local => _local.Value;

    private readonly RSA _rsa;

    // DER SubjectPublicKeyInfo, safe to send over the wire
    public byte[] PublicKey { get; }

    // url-safe base64 of SHA256(public key)
    public string MachineId { get; }

    private MachineIdentity(RSA rsa)
    {
        _rsa = rsa;
        PublicKey = rsa.ExportSubjectPublicKeyInfo();
        MachineId = ComputeMachineId(PublicKey);
    }

    // RSA SHA256 PKCS1
    public byte[] SignChallenge(byte[] payload)
        => _rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    // domain-separate nonce signatures by context; when supplied, bind the exact link key exchange against relayed proofs
    // both ends must encode the same payload - xlinka
    public static byte[] BuildJoinPayload(byte[] nonce, string context, byte[]? linkBinding)
    {
        var prefix = System.Text.Encoding.UTF8.GetBytes(context + ":");
        int nonceLength = nonce?.Length ?? 0;
        int bindingLength = linkBinding?.Length ?? 0;
        var payload = new byte[prefix.Length + 2 + nonceLength + 2 + bindingLength];
        int at = 0;
        Buffer.BlockCopy(prefix, 0, payload, at, prefix.Length);
        at += prefix.Length;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(at, 2), (ushort)nonceLength);
        at += 2;
        if (nonceLength > 0)
            Buffer.BlockCopy(nonce!, 0, payload, at, nonceLength);
        at += nonceLength;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(at, 2), (ushort)bindingLength);
        at += 2;
        if (bindingLength > 0)
            Buffer.BlockCopy(linkBinding!, 0, payload, at, bindingLength);
        return payload;
    }

    public static string ComputeMachineId(byte[] publicKeySpki)
    {
        var hash = SHA256.HashData(publicKeySpki);
        // url-safe base64, no padding. 32-byte hash lands at 43 chars, well under the 128 wire cap
        return Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static bool IsMachineIdForKey(string? machineId, byte[]? publicKeySpki)
    {
        if (string.IsNullOrEmpty(machineId) || publicKeySpki == null || publicKeySpki.Length == 0)
            return false;
        return string.Equals(machineId, ComputeMachineId(publicKeySpki), StringComparison.Ordinal);
    }

    // valid signature for the nonce under the presented key AND that key hashes to the claimed MachineID. both together prove the private key is held, no more
    public static bool VerifyChallenge(string? claimedMachineId, byte[]? publicKeySpki, byte[]? nonce, byte[]? signature)
    {
        if (!IsMachineIdForKey(claimedMachineId, publicKeySpki))
            return false;
        return VerifyRsaSignature(publicKeySpki, nonce, signature);
    }

    // ACCOUNT signature at join, the host verifies against the key fetched from the cloud. false on bad input, never throws -xlinka
    public static bool VerifyRsaSignature(byte[]? publicKeySpki, byte[]? data, byte[]? signature)
    {
        if (publicKeySpki == null || publicKeySpki.Length == 0 || data == null || data.Length == 0
            || signature == null || signature.Length == 0)
            return false;

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKeySpki, out _);
            return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception ex)
        {
            // garbage key or signature is a plain false, never blow up the join handler -xlinka
            LumoraLogger.Warn($"MachineIdentity: RSA verify threw ({ex.Message}); treating as failed.");
            return false;
        }
    }

    private static MachineIdentity LoadOrCreate()
    {
        var path = KeyPath();
        string? failure = null;
        try
        {
            // a key half written by a crash falls back to the copy the last write kept
            RSA? loaded = null;
            DurableFile.Read(path, bytes =>
            {
                var rsa = RSA.Create();
                try
                {
                    rsa.ImportPkcs8PrivateKey(LocalEncryption.Decrypt(bytes), out _);
                    loaded = rsa;
                    return true;
                }
                catch (Exception ex)
                {
                    rsa.Dispose();
                    failure = ex.Message;
                    return false;
                }
            });
            if (loaded != null)
                return new MachineIdentity(loaded);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        if (DurableFile.Exists(path))
        {
            // unreadable key, corrupt or vault rotated, means a new identity. old MachineID stops working like a
            // reinstall. not worth hard failing -xlinka
            LumoraLogger.Warn($"MachineIdentity: couldn't load existing key ({failure}); generating a new one.");
        }

        var created = RSA.Create(2048);
        try
        {
            var pkcs8 = created.ExportPkcs8PrivateKey();
            DurableFile.Write(path, LocalEncryption.Encrypt(pkcs8));
            if (OperatingSystem.IsWindows())
            {
                try { File.SetAttributes(path, FileAttributes.Hidden); } catch { /* best effort */ }
            }
            else
            {
                try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { /* best effort */ }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"MachineIdentity: failed to persist machine key ({ex.Message}); identity won't survive a restart.");
        }
        return new MachineIdentity(created);
    }

    private static string KeyPath()
        => Lumora.Core.Persistence.PathResolver.Resolve("machine_identity.key");
}
