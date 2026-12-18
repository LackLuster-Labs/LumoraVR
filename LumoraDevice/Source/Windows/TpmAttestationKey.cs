// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;

namespace Lumora.Device.Windows;

// the endorsement key and one attestation key in the TPM, through the platform crypto provider so no raw TPM
// commands and no admin. the attestation key gets made once and kept, making one can take seconds on a slow chip.
// the server encrypts a secret to the endorsement key for this keys name and only that TPM can open it - xlinka
public sealed class TpmAttestationKey : IDisposable
{
    public const string DefaultName = "Lumora Device Attestation";
    private const string EkPublic = "PCP_EKPUB";
    private const string Binding = "PCP_TPM12_IDBINDING";
    private const string Activation = "PCP_TPM12_IDACTIVATION";
    private const string UsagePolicy = "PCP_KEY_USAGE_POLICY";
    private const uint RsaPublicMagic = 0x31415352;

    private IntPtr _provider;
    private IntPtr _key;

    private TpmAttestationKey(IntPtr provider, IntPtr key, byte[] modulus, byte[] exponent, byte[] binding, bool made)
    {
        _provider = provider;
        _key = key;
        EkModulus = modulus;
        EkExponent = exponent;
        IdBinding = binding;
        Made = made;
    }

    public byte[] EkModulus { get; }
    public byte[] EkExponent { get; }
    // TPM2B_PUBLIC of the attestation key first, the server names the key from it
    public byte[] IdBinding { get; }
    public bool Made { get; }

    // the endorsement key as the server rebuilds it from an attestation, upper hex of the big endian modulus
    public static string EndorsementText(byte[] modulus) => Convert.ToHexString(modulus);

    // big endian modulus of the endorsement key, null with no TPM or no provider
    public static byte[]? ReadEndorsement(out byte[]? exponent)
    {
        exponent = null;
        if (!OperatingSystem.IsWindows())
            return null;
        if (WindowsNative.NCryptOpenStorageProvider(out var provider, WindowsNative.PlatformProvider, 0) != 0)
            return null;
        try
        {
            return ParseRsa(WindowsNative.Property(provider, EkPublic), out exponent);
        }
        finally
        {
            WindowsNative.NCryptFreeObject(provider);
        }
    }

    public static TpmAttestationKey? Open(string name, out string? failure)
    {
        failure = null;
        if (!OperatingSystem.IsWindows())
        {
            failure = "not windows";
            return null;
        }
        int status = WindowsNative.NCryptOpenStorageProvider(out var provider, WindowsNative.PlatformProvider, 0);
        if (status != 0)
        {
            failure = "no provider " + status.ToString("X8");
            return null;
        }
        IntPtr key = IntPtr.Zero;
        try
        {
            var modulus = ParseRsa(WindowsNative.Property(provider, EkPublic), out var exponent);
            if (modulus == null || exponent == null)
            {
                failure = "no endorsement key";
                return Fail(provider, key);
            }

            bool made = false;
            byte[]? binding = null;
            if (WindowsNative.NCryptOpenKey(provider, out key, name, 0, 0) == 0)
                binding = WindowsNative.Property(key, Binding);
            if (binding == null)
            {
                if (key != IntPtr.Zero)
                {
                    WindowsNative.NCryptFreeObject(key);
                    key = IntPtr.Zero;
                }
                status = WindowsNative.NCryptCreatePersistedKey(provider, out key, "RSA", name, 0, WindowsNative.OverwriteKey);
                if (status != 0)
                {
                    failure = "create " + status.ToString("X8");
                    return Fail(provider, key);
                }
                var usage = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(usage, WindowsNative.IdentityKeyUsage);
                status = WindowsNative.NCryptSetProperty(key, UsagePolicy, usage, usage.Length, 0);
                if (status == 0)
                    status = WindowsNative.NCryptFinalizeKey(key, 0);
                if (status != 0)
                {
                    failure = "finalise " + status.ToString("X8");
                    WindowsNative.NCryptDeleteKey(key, 0);
                    key = IntPtr.Zero;
                    return Fail(provider, key);
                }
                made = true;
                binding = WindowsNative.Property(key, Binding);
            }
            if (binding == null || binding.Length < 4)
            {
                failure = "no binding";
                return Fail(provider, key);
            }
            return new TpmAttestationKey(provider, key, modulus, exponent, binding, made);
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name;
            return Fail(provider, key);
        }
    }

    // credential blob then encrypted seed, both size prefixed. the secret back, or null when the TPM says no
    public byte[]? Activate(byte[] blob, out string? failure)
    {
        failure = null;
        if (_key == IntPtr.Zero)
        {
            failure = "closed";
            return null;
        }
        int status = WindowsNative.NCryptSetProperty(_key, Activation, blob, blob.Length, 0);
        if (status != 0)
        {
            failure = "activate " + status.ToString("X8");
            return null;
        }
        // no size query first, the provider runs the activation on every read
        var secret = new byte[256];
        status = WindowsNative.NCryptGetProperty(_key, Activation, secret, secret.Length, out int size, 0);
        if (status != 0)
        {
            failure = "secret " + status.ToString("X8");
            return null;
        }
        return size == secret.Length ? secret : secret.AsSpan(0, size).ToArray();
    }

    public void Delete()
    {
        if (_key == IntPtr.Zero)
            return;
        WindowsNative.NCryptDeleteKey(_key, 0);
        _key = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_key != IntPtr.Zero)
            WindowsNative.NCryptFreeObject(_key);
        if (_provider != IntPtr.Zero)
            WindowsNative.NCryptFreeObject(_provider);
        _key = IntPtr.Zero;
        _provider = IntPtr.Zero;
    }

    private static TpmAttestationKey? Fail(IntPtr provider, IntPtr key)
    {
        if (key != IntPtr.Zero)
            WindowsNative.NCryptFreeObject(key);
        if (provider != IntPtr.Zero)
            WindowsNative.NCryptFreeObject(provider);
        return null;
    }

    // BCRYPT_RSAKEY_BLOB, six little endian uints then exponent and modulus big endian
    private static byte[]? ParseRsa(byte[]? blob, out byte[]? exponent)
    {
        exponent = null;
        if (blob == null || blob.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(blob) != RsaPublicMagic)
            return null;
        int exponentSize = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(8));
        int modulusSize = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(12));
        if (exponentSize <= 0 || modulusSize <= 0 || 24 + exponentSize + modulusSize > blob.Length)
            return null;
        exponent = blob.AsSpan(24, exponentSize).ToArray();
        return blob.AsSpan(24 + exponentSize, modulusSize).ToArray();
    }
}
