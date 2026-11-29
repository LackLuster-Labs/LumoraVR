// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using Lumora.Core;

namespace Lumora.Source.Godot.Bootstrap;

// main-thread-lending exposes the main-thread role through dynamic OS calls, without regenerated bindings. Builds lacking those calls keep the world on main. - xlinka
// On Windows, a parked main answers synchronous window sends only; the patched window procedure defers engine work until the next frame. - xlinka
internal sealed class GodotMainRole : IMainThreadRole
{
    private static readonly StringName ReleaseCall = "release_main_role";
    private static readonly StringName TakeCall = "take_main_role";

    private const uint QsSendMessage = 0x0040;
    private const uint PmNoRemove = 0x0000;
    private const uint PmQsSendMessage = QsSendMessage << 16;
    private const uint SendArrived = 1;
    private const uint WaitFailed = 0xFFFFFFFF;

    private readonly GodotObject _os;

    private GodotMainRole(GodotObject os) => _os = os;

    // main thread
    public static GodotMainRole? Create()
    {
        var os = OS.Singleton;
        if (os == null || !os.HasMethod(ReleaseCall) || !os.HasMethod(TakeCall))
            return null;
        return new GodotMainRole(os);
    }

    public bool Release() => _os.Call(ReleaseCall).AsBool();

    public bool Take(bool force = false) => _os.Call(TakeCall, force).AsBool();

    public void Wait(WaitHandle wake, int timeoutMs)
    {
        if (OperatingSystem.IsWindows())
            WaitAnsweringSends(wake, timeoutMs);
        else
            wake.WaitOne(timeoutMs);
    }

    // a managed wait on this thread would pump whatever com likes, this one answers sends and nothing else
    private static void WaitAnsweringSends(WaitHandle wake, int timeoutMs)
    {
        var handle = wake.SafeWaitHandle;
        bool added = false;
        try
        {
            handle.DangerousAddRef(ref added);
            IntPtr raw = handle.DangerousGetHandle();
            PeekMessageW(out _, IntPtr.Zero, 0, 0, PmNoRemove | PmQsSendMessage);
            uint woke = MsgWaitForMultipleObjectsEx(1, ref raw, (uint)System.Math.Max(0, timeoutMs), QsSendMessage, 0);
            if (woke == SendArrived)
                PeekMessageW(out _, IntPtr.Zero, 0, 0, PmNoRemove | PmQsSendMessage);
            else if (woke == WaitFailed)
                wake.WaitOne(timeoutMs);
        }
        finally
        {
            if (added)
                handle.DangerousRelease();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowMessage
    {
        public IntPtr Window;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, ref IntPtr handles, uint milliseconds, uint wakeMask, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out WindowMessage message, IntPtr window, uint filterMin, uint filterMax, uint remove);
}
