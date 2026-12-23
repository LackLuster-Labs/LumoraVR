// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// windows slows a process whose window isn't on screen, minimised, covered by the headset view or a server with none,
// even on the high performance plan. a hidden game lost 3% of its frames and a second off its world start. the timer
// flag keeps the 1 ms timers while hidden, it made no difference uncapped -xlinka
internal static class PowerThrottling
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref State info, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;

    public static void OptOut()
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            var state = new State { Version = 1, ControlMask = ExecutionSpeed | IgnoreTimerResolution, StateMask = 0 };
            if (!SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<State>()))
                LumoraLogger.Log($"PowerThrottling: windows kept power throttling on (error {Marshal.GetLastWin32Error()})");
        }
        catch (Exception)
        {
            // windows before 10 and wine have no such call
        }
    }
}
