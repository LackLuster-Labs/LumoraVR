// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;

namespace Lumora.Core.Assets;

public interface IAsset
{
    // hook finished making this asset readable by the renderer, every reference holder re-reads -xlinka
    void NotifyBackingReady();

    void RequestWriteLock(object lockObject, Action<IAsset> callback);

    void RequestReadLock(object lockObject, Action<IAsset> callback);

    void ReleaseWriteLock(object lockObject);

    void ReleaseReadLock(object lockObject);

    Task<IAsset> RequestWriteLock(object lockObject);

    Task<IAsset> RequestReadLock(object lockObject);

    // callback runs with the lock held, released after
    void RequestWrite(Action<IAsset> callback);

    void RequestRead(Action<IAsset> callback);

    // lock released when the task completes
    Task<IAsset> RequestWrite();

    Task<IAsset> RequestRead();
}
