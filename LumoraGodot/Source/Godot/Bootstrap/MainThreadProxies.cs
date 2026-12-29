// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Components.Import;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Bootstrap;

// dialogs and clipboard calls run on main, callbacks re-enter the world between frames - xlinka
// the caller may already hold the world queue lock - xlinka
internal sealed class MainThreadFileDialogs : IFileDialogs
{
    private readonly IFileDialogs _inner;

    public MainThreadFileDialogs(IFileDialogs inner) => _inner = inner;

    public bool PickSave(string title, string folder, string fileName, string filter, Action<string?> done)
        => WorldStepper.RunOnMain(() => _inner.PickSave(title, folder, fileName, filter, Between(done)));

    public bool PickOpen(string title, string folder, string filter, Action<string?> done)
        => WorldStepper.RunOnMain(() => _inner.PickOpen(title, folder, filter, Between(done)));

    public bool PickFolder(string title, string folder, Action<string?> done)
        => WorldStepper.RunOnMain(() => _inner.PickFolder(title, folder, Between(done)));

    private static Action<string?> Between(Action<string?> done)
        => done == null ? null! : path => WorldStepper.PostToMain(() => done(path));
}

internal static class MainThreadStart
{
    // started on main at the next world frame boundary, the returned task follows the real one
    public static Task Run(Func<Task> start)
    {
        if (!WorldStepper.OnWorldThread)
            return start();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        WorldStepper.PostToMain(() =>
        {
            Task task;
            try
            {
                task = start();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
                return;
            }
            task.ContinueWith(finished =>
            {
                if (finished.IsFaulted)
                    done.TrySetException(finished.Exception!.InnerExceptions);
                else if (finished.IsCanceled)
                    done.TrySetCanceled();
                else
                    done.TrySetResult();
            }, TaskScheduler.Default);
        });
        return done.Task;
    }
}

internal sealed class MainThreadImageImport : IImageImportHandler
{
    private readonly IImageImportHandler _inner;

    public MainThreadImageImport(IImageImportHandler inner) => _inner = inner;

    public Task ImportAsync(Lumora.Core.Slot slot, string path) => MainThreadStart.Run(() => _inner.ImportAsync(slot, path));
}

internal sealed class MainThreadModelImport : IModelImportHandler
{
    private readonly IModelImportHandler _inner;

    public MainThreadModelImport(IModelImportHandler inner) => _inner = inner;

    public Task ImportAsync(Lumora.Core.Slot slot, string path, ModelImportRequest request)
        => MainThreadStart.Run(() => _inner.ImportAsync(slot, path, request));
}

internal sealed class MainThreadVideoImport : IVideoImportHandler
{
    private readonly IVideoImportHandler _inner;

    public MainThreadVideoImport(IVideoImportHandler inner) => _inner = inner;

    public Task ImportAsync(Lumora.Core.Slot slot, string source, VideoImportOptions options)
        => MainThreadStart.Run(() => _inner.ImportAsync(slot, source, options));
}

// the paste reads the OS clipboard straight through Win32 and returns nothing, so it waits for the next frame boundary
internal sealed class MainThreadPaste : IClipboardPasteHandler
{
    private readonly IClipboardPasteHandler _inner;

    public MainThreadPaste(IClipboardPasteHandler inner) => _inner = inner;

    public void Paste() => WorldStepper.PostToMain(_inner.Paste);
}
