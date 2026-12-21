// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Server.Terminal;

// the Windows build is a windowed program, so it starts with no console of its own. it joins the one it was started
// from, or makes one, and takes Ctrl+C and the close button there itself. the engine's console wrapper can't be in
// between: it dies on Ctrl+C and its job takes the server down with it before anything is saved - xlinka
public static class WindowsConsole
{
    private const int StdInput = -10;
    private const int StdOutput = -11;
    private const int StdError = -12;
    private const uint AttachParent = 0xFFFFFFFF;
    private const int AccessDenied = 5;
    private const uint FileTypeDisk = 1;
    private const uint FileTypePipe = 3;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareRead = 1;
    private const uint ShareWrite = 2;
    private const uint OpenExisting = 3;

    // before anything touches System.Console, it keeps the handles it found first. says what it did - xlinka
    public static string Use()
    {
        if (!OperatingSystem.IsWindows())
            return "not Windows";
        try
        {
            // a supervisor or a panel that took our output keeps it, lines and commands go through its pipes - xlinka
            var output = GetStdHandle(StdOutput);
            bool redirected = output != IntPtr.Zero && output != new IntPtr(-1) && GetFileType(output) is FileTypeDisk or FileTypePipe;
            // refused with access denied = already in one, a console with no window counts too - xlinka
            bool joined = AttachConsole(AttachParent);
            bool inOne = joined || Marshal.GetLastPInvokeError() == AccessDenied;
            string how = redirected ? "output redirected, kept"
                : joined ? "joined the console it was started from"
                : inOne ? "has a console"
                : AllocConsole() ? "opened its own console" : string.Empty;
            if (how.Length == 0)
                return "no console to join or open";
            // start /b and a new process group both come up with Ctrl+C turned off, a server takes it back so a
            // supervisor's Ctrl+C reaches it even when it reads our output through pipes - xlinka
            SetConsoleCtrlHandler(IntPtr.Zero, false);
            if (redirected)
                return inOne ? how + ", Ctrl+C from the console it runs in" : how;
            // a windowed program handed a console still has no handles to it, a piped input stays piped - xlinka
            if (!Usable(GetStdHandle(StdOutput)))
            {
                var written = CreateFile("CONOUT$", GenericRead | GenericWrite, ShareRead | ShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (written != new IntPtr(-1))
                {
                    SetStdHandle(StdOutput, written);
                    SetStdHandle(StdError, written);
                }
            }
            if (!Usable(GetStdHandle(StdInput)))
            {
                var read = CreateFile("CONIN$", GenericRead | GenericWrite, ShareRead | ShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (read != new IntPtr(-1))
                    SetStdHandle(StdInput, read);
            }
            return how;
        }
        catch (Exception ex)
        {
            return "console setup failed: " + ex.Message;
        }
    }

    private static bool Usable(IntPtr handle) => handle != IntPtr.Zero && handle != new IntPtr(-1) && GetFileType(handle) != 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int which);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetStdHandle(int which, IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
