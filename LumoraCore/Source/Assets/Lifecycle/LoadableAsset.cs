// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// static = gathers and decodes from its URL in LoadSelf, refcounted by requesters, shared per URL and type
// dynamic = procedural, no requesters, loaded straight away
public abstract class LoadableAsset : Asset, Lumora.Nexus.Cloud.Cdn.IContentRank
{
    private readonly HashSet<IAssetRequester> _requests = new();
    private readonly object _stateLock = new();
    private bool _runningUpdate;
    private bool _unload;

    internal AssetVariantManager? VariantManager { get; set; }

    // null = default variant. variant manager sets it on create, before LoadSelf reads it
    public IAssetVariantDescriptor? TargetVariant { get; internal set; }

    public override int ActiveRequestCount
    {
        get { lock (_stateLock) { return _requests.Count; } }
    }

    // variant manager calls this under its lock, first request starts the load
    internal void TryAddRequest(IAssetRequester requester)
    {
        CheckStatic();
        lock (_stateLock)
        {
            _requests.Add(requester);
        }

        requester.AssignAsset(this);

        if (LoadState == AssetLoadState.Created)
        {
            RunUpdate();
        }
        else
        {
            requester.AssetLoadStateUpdated(this);
        }
    }

    internal void RemoveRequest(IAssetRequester requester)
    {
        CheckStatic();
        lock (_stateLock)
        {
            _requests.Remove(requester);
        }
    }

    internal void CollectRequesters(List<IAssetRequester> into)
    {
        lock (_stateLock)
        {
            into.AddRange(_requests);
        }
    }

    // publish better ranks immediately and let worse ranks age out after the window
    // offers arrive from the world thread while download queues read the published rank - xlinka
    private const double RankWindowSeconds = 0.5;
    private double _rank = Lumora.Nexus.Cloud.Cdn.ContentTurns.UnknownRank;
    private double _rankGathering = double.MaxValue;
    private long _rankWindow;

    public double Rank => System.Threading.Volatile.Read(ref _rank);

    // world thread only
    internal void OfferRank(double rank)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now - _rankWindow > (long)(RankWindowSeconds * System.Diagnostics.Stopwatch.Frequency))
        {
            if (_rankGathering < double.MaxValue)
                System.Threading.Volatile.Write(ref _rank, _rankGathering);
            _rankGathering = rank;
            _rankWindow = now;
        }
        else if (rank < _rankGathering)
            _rankGathering = rank;
        if (rank < _rank)
            System.Threading.Volatile.Write(ref _rank, rank);
    }

    internal void QueueUnload()
    {
        _unload = true;
        RunUpdate();
    }

    protected override void OnLoadStateChanged()
    {
        base.OnLoadStateChanged();

        if (LoadState == AssetLoadState.Unloaded)
        {
            return;
        }

        NotifyRequestersUpdated();
        if (LoadState == AssetLoadState.Failed)
            VariantManager?.OnAssetFailed(this);
        else if (LoadState is AssetLoadState.FullyLoaded or AssetLoadState.PartiallyLoaded)
            VariantManager?.OnAssetAnswered(this);
    }

    // a progressive load only changes state once, later replacements go here or the material keeps its bloody first bind -xlinka
    protected void NotifyRequestersUpdated()
    {
        IAssetRequester[] snapshot;
        lock (_stateLock)
        {
            snapshot = _requests.ToArray();
        }
        foreach (var requester in snapshot)
        {
            requester.AssetLoadStateUpdated(this);
        }
    }

    // usable but not final contents are in. safe to repeat, first call moves the state and later ones re-notify,
    // never goes backwards
    protected void ReportPartiallyLoaded()
    {
        if (LoadState < AssetLoadState.PartiallyLoaded)
        {
            SetLoadState(AssetLoadState.PartiallyLoaded);
        }
        else
        {
            NotifyRequestersUpdated();
        }
    }

    private void RunUpdate()
    {
        lock (_stateLock)
        {
            if (_runningUpdate)
            {
                return;
            }
            _runningUpdate = true;
        }
        _ = Task.Run(ProcessUpdate);
    }

    private async Task ProcessUpdate()
    {
        // detached Task.Run, anything escaping is an unobserved fault that logs fuck all
        // inner try guards the load, outer one catches the state transitions SetLoadState, Unload, OnAssetUnloaded -xlinka
        try
        {
            try
            {
                if (LoadState == AssetLoadState.Created)
                {
                    SetLoadState(AssetLoadState.LoadStarted);
                }

                if (!_unload)
                {
                    // every gather inside the load queues under this assets rank, stages that only refine pick their own urgency
                    using var ask = Lumora.Nexus.Cloud.Cdn.ContentAsk.Use(Lumora.Nexus.Cloud.Cdn.ContentUrgency.FirstLook, this);
                    try
                    {
                        await LoadSelf().ConfigureAwait(false);
                        if (LoadState != AssetLoadState.FullyLoaded && LoadState != AssetLoadState.Failed)
                        {
                            SetLoadState(AssetLoadState.FullyLoaded);
                        }
                    }
                    catch (Exception ex)
                    {
                        FailLoad(ex.Message);
                    }
                }
            }
            finally
            {
                lock (_stateLock)
                {
                    _runningUpdate = false;
                }
            }

            if (_unload)
            {
                if (AssetUnloads.Pumped)
                    AssetUnloads.Enqueue(this);
                else
                    FinishUnload();
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"LoadableAsset: unhandled error processing update for {AssetURL}: {ex.Message}");
        }
    }

    // a request can land between the timed out release and the frame getting here, that one keeps it
    internal void FinishUnload()
    {
        try
        {
            if (ActiveRequestCount > 0 && LoadState is AssetLoadState.FullyLoaded or AssetLoadState.PartiallyLoaded)
            {
                _unload = false;
                return;
            }
            Unload();
            if (LoadState != AssetLoadState.Unloaded)
            {
                SetLoadState(AssetLoadState.Unloaded);
            }
            VariantManager?.OnAssetUnloaded(this);
        }
        catch (Exception ex)
        {
            Logger.Error($"LoadableAsset: unhandled error unloading {AssetURL}: {ex.Message}");
        }
    }

    // static instances only. starts off the main thread, see DecodeOffThread for where decode has to run
    protected abstract Task LoadSelf();

    // LoadSelf resumes on the thread that did its gather, the bloody world update loop
    // hop explicitly so a parse cant freeze a frame -xlinka
    protected static Task<T> DecodeOffThread<T>(Func<T> decode) => Task.Run(decode);
}
