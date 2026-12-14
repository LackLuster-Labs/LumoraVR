// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Threading;
using Lumora.Core;

namespace Lumora.Fluids;

// per-account stick mode uses the core account store, including migration of the old stamp key - xlinka
public static class FluidAccountSync
{
    private static int _version;
    private static int _registered;

    // mode changed, here, from the account or an account swap. raised on the changing thread, a worker for account
    // changes. reread StickMode on your own thread, or watch Version
    public static event Action? Changed;

    // bumps on every change, for world thread pollers
    public static int Version => Volatile.Read(ref _version);

    public static FluidStickMode StickMode
    {
        get
        {
            Register();
            return ReadMode();
        }
    }

    // module boot calls this before the store is first read, so the first account to sign in takes the mode with the
    // rest. bookkeeping only, safe before the data folder is pinned
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
            return;
        AccountSettings.FollowModuleKey(FluidSettingKeys.StickMode, FluidSettingKeys.StickModeChanged);
        Settings.Changed += OnSettingChanged;
    }

    public static void SetStickMode(FluidStickMode mode)
    {
        Register();
        if (!Enum.IsDefined(mode))
            mode = FluidStickMode.Sticky;
        if (Settings.HasValue(FluidSettingKeys.StickMode) && ReadMode() == mode)
            return;
        Settings.WriteValue(FluidSettingKeys.StickMode, ((int)mode).ToString(CultureInfo.InvariantCulture));
    }

    private static FluidStickMode ReadMode()
    {
        int raw = Settings.ReadValue(FluidSettingKeys.StickMode, (int)FluidStickMode.Sticky);
        return Enum.IsDefined(typeof(FluidStickMode), raw) ? (FluidStickMode)raw : FluidStickMode.Sticky;
    }

    // the Self ring or anything else can write the key straight into the store, still a change
    private static void OnSettingChanged(string key, bool fromAccount)
    {
        if (key != FluidSettingKeys.StickMode)
            return;
        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }
}
