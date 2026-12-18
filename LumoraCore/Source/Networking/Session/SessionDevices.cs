// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Session;

public partial class SessionConnectionManager
{
    // the account service's answer for a login whose machine is under a device ban, only a service with device
    // checks on ever sends it
    public const string DeviceBannedCode = "device_banned";
    // a machine under a public level ban joining someone else's session
    public const string DevicePublicBannedCode = "device_public_banned";

    // the user only exists once the grant ran, on the world thread, so the machine pseudonyms attach right after it
    private void RememberDevicesAfterGrant(IConnection connection, IReadOnlyList<string> devices)
    {
        if (devices.Count > 0 && TryGetUser(connection, out var user) && user != null)
            Lumora.Core.Security.BanManager.RememberDevices(user, devices);
    }
}
