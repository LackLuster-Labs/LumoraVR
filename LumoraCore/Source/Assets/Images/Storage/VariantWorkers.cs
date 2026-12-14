// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

public static class VariantWorkers
{
    private const int Queued = 0;
    private const int Started = 1;
    private const int Finished = 2;

    private sealed class Job
    {
        public required Action<CancellationToken> Work;
        public required Action<Exception?> Done;
        public required string Label;
        public CancellationTokenSource? Linked;
        public CancellationToken Token;
        public CancellationTokenRegistration Registration;
        public int State;
    }

    private static readonly object _lock = new();
    private static readonly Queue<Job> _urgent = new();
    private static readonly Queue<Job> _background = new();
    private static readonly List<Thread> _threads = new();
    // cancelled on engine shutdown, each job's token is tied to whichever one was current when it was queued
    private static CancellationTokenSource _lifetime = new();
    private static int _running;

    [ThreadStatic]
    private static bool _onWorker;

    // payload, its fast pack, its filtered rows and the dense pack of those, each kept per worker while the queue has
    // work - xlinka
    private const int ScratchSlots = 4;

    [ThreadStatic]
    private static byte[]?[]? _scratch;

    public static int Count => Engine.UseConstrainedResources ? 1 : System.Math.Clamp(Environment.ProcessorCount / 4, 1, 2);

    // a job running or waiting, ladders are built after loads go quiet and churn large buffers all the while - xlinka
    public static bool Busy
    {
        get
        {
            lock (_lock)
                return _running > 0 || _urgent.Count > 0 || _background.Count > 0;
        }
    }

    public static Task Run(string label, Action<CancellationToken> work, bool urgent = false, CancellationToken ct = default)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(label, work, urgent, ct, error =>
        {
            if (error == null)
                done.TrySetResult();
            else if (error is OperationCanceledException)
                done.TrySetCanceled();
            else
                done.TrySetException(error);
        });
        return done.Task;
    }

    public static Task<T> Run<T>(string label, Func<CancellationToken, T> work, bool urgent = false, CancellationToken ct = default)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        T result = default!;
        Enqueue(label, token => result = work(token), urgent, ct, error =>
        {
            if (error == null)
                done.TrySetResult(result);
            else if (error is OperationCanceledException)
                done.TrySetCanceled();
            else
                done.TrySetException(error);
        });
        return done.Task;
    }

    // contents are whatever the last job left. off a worker you get a new array
    public static byte[] Scratch(int which, int length)
    {
        if (!_onWorker)
            return new byte[length];
        ref byte[]? slot = ref (_scratch ??= new byte[]?[ScratchSlots])[which];
        if (slot == null || slot.Length < length)
            slot = new byte[System.Math.Max(length, (int)System.Math.Min(int.MaxValue, (slot?.LongLength ?? 0) * 3 / 2))];
        return slot;
    }

    // queued jobs complete cancelled, running ones see the token at the next step
    // leftovers are whole since variant files are written beside the address and moved in
    public static void Shutdown()
    {
        Interlocked.Exchange(ref _lifetime, new CancellationTokenSource()).Cancel();
    }

    private static void Enqueue(string label, Action<CancellationToken> work, bool urgent, CancellationToken ct, Action<Exception?> done)
    {
        var job = new Job { Work = work, Done = done, Label = label };
        var lifetime = Volatile.Read(ref _lifetime).Token;
        job.Linked = ct.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime) : null;
        job.Token = job.Linked?.Token ?? lifetime;
        // register before queueing so no worker can finish it first. an already cancelled token runs this at once
        job.Registration = job.Token.UnsafeRegister(static state =>
        {
            var cancelled = (Job)state!;
            if (Interlocked.CompareExchange(ref cancelled.State, Finished, Queued) == Queued)
                ThreadPool.UnsafeQueueUserWorkItem(static j => Finish(j, new OperationCanceledException(j.Token)), cancelled, preferLocal: false);
        }, job);
        lock (_lock)
        {
            (urgent ? _urgent : _background).Enqueue(job);
            if (_threads.Count < Count && _running + _urgent.Count + _background.Count > _threads.Count)
                StartThread();
            Monitor.Pulse(_lock);
        }
    }

    private static void Finish(Job job, Exception? error)
    {
        job.Registration.Dispose();
        job.Linked?.Dispose();
        job.Done(error);
    }

    private static void StartThread()
    {
        var thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = $"Variant worker {_threads.Count + 1}",
            Priority = ThreadPriority.BelowNormal,
        };
        _threads.Add(thread);
        thread.Start();
    }

    private static void Loop()
    {
        _onWorker = true;
        while (true)
        {
            Job job;
            lock (_lock)
            {
                while (_urgent.Count == 0 && _background.Count == 0)
                {
                    _scratch = null;
                    Monitor.Wait(_lock);
                }
                job = _urgent.Count > 0 ? _urgent.Dequeue() : _background.Dequeue();
                if (Interlocked.CompareExchange(ref job.State, Started, Queued) != Queued)
                    continue;
                _running++;
            }

            Exception? error = null;
            try
            {
                job.Token.ThrowIfCancellationRequested();
                job.Work(job.Token);
            }
            catch (Exception ex)
            {
                error = ex;
                if (ex is not OperationCanceledException)
                    Logger.Warn($"VariantWorkers: {job.Label} failed: {ex.Message}");
            }
            lock (_lock)
                _running--;
            Volatile.Write(ref job.State, Finished);
            Finish(job, error);
        }
    }
}
