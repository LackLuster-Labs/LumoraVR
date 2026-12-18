// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Device.Windows;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// once per login, in the background: the TPM proves to the server it really holds the endorsement key the sign-in
// reported. the attestation key gets made the first time and kept, which can take a few seconds on a slow chip, so
// nothing ever waits on this. a chip that says no just stays unproven, the game carries on the same - xlinka
public static class DeviceAttestation
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private static int _running;
    private static string? _triedFor;

    public static void Attach(LumoraClient client)
    {
        if (!OperatingSystem.IsWindows() || WinePlatform.IsWine)
            return;
        client.AccountIdentityChanged += () =>
        {
            if (client.HasAccountIdentity)
                _ = Task.Run(() => RunAsync(client));
        };
    }

    private static async Task RunAsync(LumoraClient client)
    {
        var session = client.AccountSessionId;
        if (session == null || session == Volatile.Read(ref _triedFor))
            return;
        // no key is made in the TPM for a service that would not take it
        if (await DeviceService.KnownAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false) != DeviceServiceState.Live)
            return;
        if (Interlocked.Exchange(ref _running, 1) == 1)
            return;
        try
        {
            Volatile.Write(ref _triedFor, session);
            using var limit = new CancellationTokenSource(Limit);
            using var key = TpmAttestationKey.Open(TpmAttestationKey.DefaultName, out var failure);
            if (key == null)
            {
                LumoraLogger.Log($"DeviceAttestation: no attestation key ({failure})");
                return;
            }
            var start = await client.StartDeviceAttestationAsync(key.EkModulus, key.EkExponent, key.IdBinding, limit.Token).ConfigureAwait(false);
            if (start.Failed || start.Data == null || string.IsNullOrEmpty(start.Data.Blob))
            {
                LumoraLogger.Log($"DeviceAttestation: the service did not start one ({(int)start.Status} {start.Error})");
                return;
            }
            var secret = key.Activate(Convert.FromBase64String(start.Data.Blob), out failure);
            if (secret == null)
            {
                LumoraLogger.Log($"DeviceAttestation: the TPM did not open the credential ({failure})");
                return;
            }
            bool proven = await client.FinishDeviceAttestationAsync(start.Data.Id, secret, limit.Token).ConfigureAwait(false);
            LumoraLogger.Log(proven ? "DeviceAttestation: proven" : "DeviceAttestation: the service did not accept the answer");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"DeviceAttestation: failed ({ex.GetType().Name})");
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
