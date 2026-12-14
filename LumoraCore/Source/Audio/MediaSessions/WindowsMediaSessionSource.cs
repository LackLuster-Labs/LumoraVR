// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Lumora.Core.Audio;

// the system media transport controls through bare WinRT calls. the projection wants a Windows-only target framework
// on this assembly
// and Linux and Android build it too, so no. every pointer here lives on the watch thread -xlinka
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsMediaSessionSource : IMediaSessionSource
{
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";

    private static readonly Guid ManagerStaticsId = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid AsyncInfoId = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid ClassicStreamId = new("0000000c-0000-0000-c000-000000000046");

    // vtable slots, IUnknown holds 0 to 2 and IInspectable 3 to 5 so every WinRT method starts at 6
    private const int SlotQueryInterface = 0;
    private const int SlotRelease = 2;
    private const int SlotRequestAsync = 6;
    private const int SlotGetCurrentSession = 6;
    private const int SlotTryGetMediaPropertiesAsync = 7;
    private const int SlotGetPlaybackInfo = 9;
    private const int SlotTrySkipNextAsync = 16;
    private const int SlotTrySkipPreviousAsync = 17;
    private const int SlotTryTogglePlayPauseAsync = 20;
    private const int SlotTitle = 6;
    private const int SlotArtist = 9;
    private const int SlotAlbumTitle = 10;
    private const int SlotThumbnail = 15;
    private const int SlotControls = 6;
    private const int SlotPlaybackStatus = 7;
    private const int SlotIsNextEnabled = 12;
    private const int SlotIsPreviousEnabled = 13;
    private const int SlotIsPlayPauseToggleEnabled = 16;
    private const int SlotOpenReadAsync = 6;
    private const int SlotAsyncStatus = 7;
    private const int SlotAsyncCancel = 9;
    private const int SlotGetResults = 8;
    private const int SlotClassicRead = 3;

    private const int PlaybackPlaying = 4;
    private const int AsyncStarted = 0;
    private const int AsyncCompleted = 1;
    private const int MultiThreaded = 1;
    private const int MaxCoverBytes = 4 << 20;
    private const long PatienceMs = 3000;

    // MTA, an async operation here is waited on by polling it, never by a callback into this thread
    [ThreadStatic] private static bool _apartment;

    private nint _manager;
    private nint _properties;

    // the session manager arrived in 1809
    public static WindowsMediaSessionSource? TryCreate()
        => Environment.OSVersion.Version.Build >= 17763 ? new WindowsMediaSessionSource() : null;

    public MediaSessionState? Read()
    {
        Enter();
        Free(ref _properties);
        nint session = CurrentSession();
        if (session == 0)
            return null;
        nint info = 0, controls = 0;
        try
        {
            if (GetPointer(session, SlotTryGetMediaPropertiesAsync, out nint operation) < 0)
                return null;
            _properties = Finish(operation);
            if (_properties == 0)
                return null;

            string title = GetString(_properties, SlotTitle);
            string artist = GetString(_properties, SlotArtist);
            string album = GetString(_properties, SlotAlbumTitle);

            bool playing = false, toggle = false, next = false, previous = false;
            if (GetPointer(session, SlotGetPlaybackInfo, out info) >= 0 && info != 0)
            {
                int status;
                if (((delegate* unmanaged<nint, int*, int>)Method(info, SlotPlaybackStatus))(info, &status) >= 0)
                    playing = status == PlaybackPlaying;
                if (GetPointer(info, SlotControls, out controls) >= 0 && controls != 0)
                {
                    toggle = GetBool(controls, SlotIsPlayPauseToggleEnabled);
                    next = GetBool(controls, SlotIsNextEnabled);
                    previous = GetBool(controls, SlotIsPreviousEnabled);
                }
            }

            return new MediaSessionState
            {
                Title = title,
                Artist = artist,
                Album = album,
                Playing = playing,
                CanPlayPause = toggle,
                CanNext = next,
                CanPrevious = previous,
                // only bytes come out of here, never a name for them, so the track stands in for the cover
                CoverKey = title + "\n" + artist + "\n" + album,
            };
        }
        finally
        {
            Free(ref controls);
            Free(ref info);
            Free(ref session);
        }
    }

    public byte[]? ReadCover(MediaSessionState state)
    {
        if (_properties == 0)
            return null;
        Enter();
        nint reference = 0, stream = 0, classic = 0;
        try
        {
            if (GetPointer(_properties, SlotThumbnail, out reference) < 0 || reference == 0)
                return null;
            if (GetPointer(reference, SlotOpenReadAsync, out nint operation) < 0)
                return null;
            stream = Finish(operation);
            if (stream == 0)
                return null;
            Guid iid = ClassicStreamId;
            nint opened = 0;
            if (CreateStreamOverRandomAccessStream(stream, &iid, &opened) < 0 || opened == 0)
                return null;
            classic = opened;

            using var bytes = new MemoryStream();
            var chunk = new byte[64 * 1024];
            fixed (byte* buffer = chunk)
            {
                var read = (delegate* unmanaged<nint, byte*, uint, uint*, int>)Method(classic, SlotClassicRead);
                while (true)
                {
                    uint got = 0;
                    int hr = read(classic, buffer, (uint)chunk.Length, &got);
                    if (hr < 0)
                        return null;
                    if (got > 0)
                        bytes.Write(chunk, 0, (int)got);
                    if (bytes.Length > MaxCoverBytes)
                        return null;
                    if (got == 0 || hr != 0)
                        break;
                }
            }
            return bytes.Length > 0 ? bytes.ToArray() : null;
        }
        finally
        {
            Free(ref classic);
            Free(ref stream);
            Free(ref reference);
        }
    }

    public bool Send(MediaCommand command)
    {
        Enter();
        nint session = CurrentSession();
        if (session == 0)
            return false;
        try
        {
            int slot = command switch
            {
                MediaCommand.Next => SlotTrySkipNextAsync,
                MediaCommand.Previous => SlotTrySkipPreviousAsync,
                _ => SlotTryTogglePlayPauseAsync,
            };
            return GetPointer(session, slot, out nint operation) >= 0 && FinishBool(operation);
        }
        finally
        {
            Free(ref session);
        }
    }

    public void Dispose()
    {
        Free(ref _properties);
        Free(ref _manager);
    }

    private static void Enter()
    {
        if (_apartment)
            return;
        _apartment = true;
        // S_FALSE and a thread already in another apartment both still work, these objects are agile
        RoInitialize(MultiThreaded);
    }

    // a manager left over from a restarted media service fails every bloody call, drop it so the next read makes a new one
    private nint CurrentSession()
    {
        nint manager = Manager();
        int hr = GetPointer(manager, SlotGetCurrentSession, out nint session);
        if (hr < 0)
        {
            Free(ref _manager);
            throw new COMException("GetCurrentSession failed", hr);
        }
        return session;
    }

    private nint Manager()
    {
        if (_manager != 0)
            return _manager;
        nint name = 0, factory = 0;
        try
        {
            fixed (char* text = ManagerClass)
                Check(WindowsCreateString(text, (uint)ManagerClass.Length, &name), "WindowsCreateString");
            Guid iid = ManagerStaticsId;
            Check(RoGetActivationFactory(name, &iid, &factory), "RoGetActivationFactory");
            Check(GetPointer(factory, SlotRequestAsync, out nint operation), "RequestAsync");
            _manager = Finish(operation);
            if (_manager == 0)
                throw new InvalidOperationException("the media session manager did not come up");
            return _manager;
        }
        finally
        {
            Free(ref factory);
            if (name != 0)
                WindowsDeleteString(name);
        }
    }

    private static nint Finish(nint operation)
    {
        if (operation == 0)
            return 0;
        try
        {
            if (!Wait(operation))
                return 0;
            nint result = 0;
            return ((delegate* unmanaged<nint, nint*, int>)Method(operation, SlotGetResults))(operation, &result) >= 0 ? result : 0;
        }
        finally
        {
            Free(ref operation);
        }
    }

    private static bool FinishBool(nint operation)
    {
        if (operation == 0)
            return false;
        try
        {
            if (!Wait(operation))
                return false;
            byte result = 0;
            return ((delegate* unmanaged<nint, byte*, int>)Method(operation, SlotGetResults))(operation, &result) >= 0 && result != 0;
        }
        finally
        {
            Free(ref operation);
        }
    }

    private static bool Wait(nint operation)
    {
        Guid iid = AsyncInfoId;
        nint info = 0;
        if (((delegate* unmanaged<nint, Guid*, nint*, int>)Method(operation, SlotQueryInterface))(operation, &iid, &info) < 0 || info == 0)
            return false;
        try
        {
            var status = (delegate* unmanaged<nint, int*, int>)Method(info, SlotAsyncStatus);
            long until = Environment.TickCount64 + PatienceMs;
            while (true)
            {
                int state;
                if (status(info, &state) < 0)
                    return false;
                if (state == AsyncCompleted)
                    return true;
                if (state != AsyncStarted)
                    return false;
                if (Environment.TickCount64 > until)
                {
                    ((delegate* unmanaged<nint, int>)Method(info, SlotAsyncCancel))(info);
                    return false;
                }
                Thread.Sleep(4);
            }
        }
        finally
        {
            Free(ref info);
        }
    }

    private static string GetString(nint target, int slot)
    {
        nint text = 0;
        if (((delegate* unmanaged<nint, nint*, int>)Method(target, slot))(target, &text) < 0 || text == 0)
            return string.Empty;
        try
        {
            uint length;
            char* raw = WindowsGetStringRawBuffer(text, &length);
            return raw == null ? string.Empty : new string(raw, 0, (int)length);
        }
        finally
        {
            WindowsDeleteString(text);
        }
    }

    private static bool GetBool(nint target, int slot)
    {
        byte value = 0;
        return ((delegate* unmanaged<nint, byte*, int>)Method(target, slot))(target, &value) >= 0 && value != 0;
    }

    private static int GetPointer(nint target, int slot, out nint value)
    {
        nint result = 0;
        int hr = ((delegate* unmanaged<nint, nint*, int>)Method(target, slot))(target, &result);
        value = result;
        return hr;
    }

    private static void* Method(nint target, int slot) => (*(void***)target)[slot];

    private static void Free(ref nint target)
    {
        nint held = target;
        target = 0;
        if (held != 0)
            ((delegate* unmanaged<nint, uint>)Method(held, SlotRelease))(held);
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0)
            throw new COMException(what + " failed", hr);
    }

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(int type);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(nint classId, Guid* iid, nint* factory);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsCreateString(char* source, uint length, nint* text);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint text);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern char* WindowsGetStringRawBuffer(nint text, uint* length);

    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int CreateStreamOverRandomAccessStream(nint randomAccessStream, Guid* iid, nint* stream);
}
