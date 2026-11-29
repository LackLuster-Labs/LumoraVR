// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Lumora.Core.Logging;

namespace Lumora.Godot.Debug;

#nullable enable

// fire and forget over localhost UDP, no console running means packets silently drop
public class DebugUdpSender : IDisposable
{
    private readonly UdpClient _client;
    private readonly IPEndPoint _endpoint;
    public const int Port = 19840;

    public DebugUdpSender()
    {
        _client = new UdpClient();
        _endpoint = new IPEndPoint(IPAddress.Loopback, Port);

        Logger.OnLogWritten += OnLog;
        AppDomain.CurrentDomain.UnhandledException += OnCrash;
    }

    private void OnLog(Logger.LogLevel level, string timestamp, string message)
    {
        // '|' is the field separator, a raw one breaks the packet
        var safeMsg = message.Replace('|', '/');
        Send($"{level}|{timestamp}|{safeMsg}");
    }

    private void OnCrash(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        Send($"ERROR|{DateTime.Now:HH:mm:ss}|UNHANDLED EXCEPTION: {ex?.Message}");
        Send($"ERROR|{DateTime.Now:HH:mm:ss}|Stack: {ex?.StackTrace}");
        if (e.IsTerminating)
            Send($"ERROR|{DateTime.Now:HH:mm:ss}|APPLICATION TERMINATING");
    }

    public void SendPerf(
        float fps, float frameTime, float renderTime, float physicsTime,
        string worldName, int slots, int components, int users,
        long gcMemBytes, long videoMemBytes, int godotObjects, int godotNodes)
    {
        // worldName is user-authored so sanitize it. a stray '|' shifts every later field and the receiver only
        // checks the field COUNT so nothing rejects it -xlinka
        Send($"PERF|{fps:F1}|{frameTime:F2}|{renderTime:F2}|{physicsTime:F2}" +
             $"|{SanitizeField(worldName)}|{slots}|{components}|{users}" +
             $"|{gcMemBytes}|{videoMemBytes}|{godotObjects}|{godotNodes}");
    }

    // MEM|committedBytes|gcBytes|gen0|gen1|gen2|estimatedBytes|workingSetBytes|privateBytes|videoBytes|godotObjects|godotNodes|name:count:bytes,name:count:bytes,...
    public void SendMemory(
        long committedBytes,
        long gcBytes,
        int gen0, int gen1, int gen2,
        long estimatedBytes,
        long workingSetBytes,
        long privateBytes,
        long videoBytes,
        int godotObjects,
        int godotNodes,
        IEnumerable<(string name, int count, long bytes)> topComponents)
    {
        var components = string.Join(",",
            topComponents.Select(c => $"{SanitizeField(c.name)}:{c.count}:{c.bytes}"));

        Send(
            $"MEM|{committedBytes}|{gcBytes}|{gen0}|{gen1}|{gen2}|{estimatedBytes}" +
            $"|{workingSetBytes}|{privateBytes}|{videoBytes}|{godotObjects}|{godotNodes}|{components}");
    }

    // RNDR|drawCalls|primitives|objectsInFrame|textureMemBytes|bufferMemBytes|videoMemBytes
    public void SendRenderStats(
        long drawCalls, long primitives, long objectsInFrame,
        long textureMemBytes, long bufferMemBytes, long videoMemBytes)
    {
        Send($"RNDR|{drawCalls}|{primitives}|{objectsInFrame}|{textureMemBytes}|{bufferMemBytes}|{videoMemBytes}");
    }

    // PROF|name:ms:count,name:ms:count,...|name:ms:count,... (components segment | slots segment)
    public void SendProfile(
        IEnumerable<(string name, double ms, int count)> byComponent,
        IEnumerable<(string name, double ms, int count)> bySlot)
    {
        string comps = string.Join(",", byComponent.Select(c =>
            $"{SanitizeField(c.name)}:{c.ms.ToString("F4", CultureInfo.InvariantCulture)}:{c.count}"));
        string slots = string.Join(",", bySlot.Select(c =>
            $"{SanitizeField(c.name)}:{c.ms.ToString("F4", CultureInfo.InvariantCulture)}:{c.count}"));
        Send($"PROF|{comps}|{slots}");
    }

    // NET|role|world|sessionId|visibility|syncRate|connCount|latencyMs|allEncrypted
    // |sDeltas|rDeltas|sFulls|rFulls|sStreams|rStreams|sRaw|rRaw|corrections|processed|lastDeltaChanges
    // |toProcess|toTransmit|incoming|pendingStreams|uploads|downloads|assetRequests|relays
    // |name~transport~endpoint~ping~enc~recvBytes;name~...
    public void SendNetwork(
        string role, string worldName, string sessionId, string visibility,
        int syncRate, int connCount, int latencyMs, bool allEncrypted,
        int sentDeltas, int recvDeltas, int sentFulls, int recvFulls,
        int sentStreams, int recvStreams, int sentRaw, int recvRaw,
        int corrections, int processed, int lastDeltaChanges,
        int toProcess, int toTransmit, int incoming, int pendingStreams,
        int uploads, int downloads, int assetRequests, int relays,
        IEnumerable<(string name, string transport, string endpoint, int ping, bool encrypted, ulong recvBytes)> connections)
    {
        var rows = string.Join(";", connections.Select(c =>
            $"{NetField(c.name)}~{NetField(c.transport)}~{NetField(c.endpoint)}~{c.ping}~{(c.encrypted ? 1 : 0)}~{c.recvBytes}"));

        Send(
            $"NET|{NetField(role)}|{NetField(worldName)}|{NetField(sessionId)}|{NetField(visibility)}" +
            $"|{syncRate}|{connCount}|{latencyMs}|{(allEncrypted ? 1 : 0)}" +
            $"|{sentDeltas}|{recvDeltas}|{sentFulls}|{recvFulls}|{sentStreams}|{recvStreams}|{sentRaw}|{recvRaw}" +
            $"|{corrections}|{processed}|{lastDeltaChanges}" +
            $"|{toProcess}|{toTransmit}|{incoming}|{pendingStreams}|{uploads}|{downloads}|{assetRequests}|{relays}" +
            $"|{rows}");
    }

    private static string SanitizeField(string value)
    {
        return value
            .Replace('|', '/')
            .Replace(':', '_')
            .Replace(',', ';');
    }

    // network rows split on '~' for fields and ';' for rows under the '|' delimiter so strip all three from free text
    // like user names and endpoints
    private static string NetField(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "-";
        return value
            .Replace('|', '/')
            .Replace('~', '-')
            .Replace(';', ',');
    }

    public void SendFrame(in FramePacket f)
    {
        var sb = new StringBuilder(1024);
        sb.Append("FRAM");
        void N(double v) => sb.Append('|').Append(v.ToString("F3", CultureInfo.InvariantCulture));
        void L(long v) => sb.Append('|').Append(v.ToString(CultureInfo.InvariantCulture));

        N(f.CpuFrameMs);
        N(f.WorldTotalMs); N(f.SyncMs); N(f.PreMs); N(f.CompMs); N(f.ChangeMs); N(f.HooksMs); N(f.EndMs); N(f.LateMs);
        N(f.RenderCpuMs); N(f.RenderGpuMs); N(f.FrameSetupCpuMs);
        N(f.EngineInputMs); N(f.EngineCoroutinesMs); N(f.EngineFixedMs); N(f.EngineAssetsMs);
        N(f.HostNetworkMs); N(f.HostEngineMs); N(f.HostTailMs);
        L(f.DrawsVisible); L(f.DrawsShadow); L(f.DrawsCanvas);
        L(f.ObjectsVisible); L(f.ObjectsShadow);
        L(f.GpuTextureBytes); L(f.GpuBufferBytes); L(f.GpuTotalBytes);
        L(f.OrphanNodes); L(f.StaticMemBytes);
        L(f.PhysicsActiveObjects); L(f.PhysicsCollisionPairs); L(f.PhysicsIslands);
        L(f.PipeCanvas); L(f.PipeMesh); L(f.PipeSurface); L(f.PipeDraw); L(f.PipeSpecialization);
        L(f.DriverAllocationCount); L(f.DriverTotalMemBytes);

        sb.Append('|');
        bool first = true;
        foreach (var entry in f.HookCosts)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append(SanitizeField(entry.Name)).Append(':')
              .Append(entry.Ms.ToString("F4", CultureInfo.InvariantCulture)).Append(':')
              .Append(entry.Count.ToString(CultureInfo.InvariantCulture));
        }

        sb.Append('|');
        first = true;
        foreach (var viewport in f.Viewports)
        {
            if (!first) sb.Append(';');
            first = false;
            sb.Append(NetField(viewport.Name)).Append('~')
              .Append(viewport.Draws.ToString(CultureInfo.InvariantCulture)).Append('~')
              .Append(viewport.GpuMs.ToString("F3", CultureInfo.InvariantCulture)).Append('~')
              .Append(viewport.CpuMs.ToString("F3", CultureInfo.InvariantCulture));
        }

        sb.Append('|').Append(SanitizeField(f.PerfReport ?? string.Empty));
        N(f.ScriptsMs);

        N(f.GodotAfterMs); N(f.GodotDrawMs); N(f.GodotBetweenMs); N(f.GodotPhysicsMs); N(f.GodotBeforeMs);
        N(f.RunnerMs); N(f.OursGodotMs);
        sb.Append('|');
        first = true;
        if (f.GodotSideCosts != null)
        {
            foreach (var entry in f.GodotSideCosts)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(SanitizeField(entry.Name)).Append(':')
                  .Append(entry.Ms.ToString("F4", CultureInfo.InvariantCulture)).Append(':')
                  .Append(entry.Count.ToString(CultureInfo.InvariantCulture));
            }
        }

        for (int pass = 0; pass < GpuPassFields; pass++)
            N(f.GpuPassMs != null && pass < f.GpuPassMs.Length ? f.GpuPassMs[pass] : -1.0);
        N(f.OtherWorldsMs);

        Send(sb.ToString());
    }

    // main view GPU ms by pass, prepass then shadows and opaque, sky, before transparent, transparent, post and 2d
    public const int GpuPassFields = 6;
    // fields after the godot side list, the passes then the other worlds
    public const int FrameTailFields = GpuPassFields + 1;

    public readonly struct FrameViewport
    {
        public FrameViewport(string name, long draws, double gpuMs, double cpuMs)
        {
            Name = name; Draws = draws; GpuMs = gpuMs; CpuMs = cpuMs;
        }
        public string Name { get; }
        public long Draws { get; }
        public double GpuMs { get; }
        public double CpuMs { get; }
    }

    public struct FramePacket
    {
        public double CpuFrameMs;
        public double WorldTotalMs, SyncMs, PreMs, CompMs, ChangeMs, HooksMs, EndMs, LateMs, ScriptsMs;
        public double RenderCpuMs, RenderGpuMs, FrameSetupCpuMs;
        public double EngineInputMs, EngineCoroutinesMs, EngineFixedMs, EngineAssetsMs;
        public double HostNetworkMs, HostEngineMs, HostTailMs;
        public long DrawsVisible, DrawsShadow, DrawsCanvas, ObjectsVisible, ObjectsShadow;
        public long GpuTextureBytes, GpuBufferBytes, GpuTotalBytes;
        public long OrphanNodes, StaticMemBytes;
        public long PhysicsActiveObjects, PhysicsCollisionPairs, PhysicsIslands;
        public long PipeCanvas, PipeMesh, PipeSurface, PipeDraw, PipeSpecialization;
        public long DriverAllocationCount, DriverTotalMemBytes;
        public string? PerfReport;
        // godots own frame stages with our hook code taken out, -1 when the stages didn't see the frame whole
        public double GodotAfterMs, GodotDrawMs, GodotBetweenMs, GodotPhysicsMs, GodotBeforeMs;
        public double RunnerMs, OursGodotMs;
        public IEnumerable<(string Name, double Ms, int Count)>? GodotSideCosts;
        public IEnumerable<(string Name, double Ms, int Count)> HookCosts;
        public IEnumerable<FrameViewport> Viewports;
        public double[]? GpuPassMs;
        public double OtherWorldsMs;
    }

    // UDP datagram ceiling with headroom, anything bigger can't be sent at all
    private const int MaxDatagramBytes = 65000;

    private void Send(string message)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(message);
            if (bytes.Length <= MaxDatagramBytes)
            {
                _client.Send(bytes, bytes.Length, _endpoint);
                return;
            }

            // marker not a log call, Send is what Logger.OnLogWritten calls so logging here would recurse -xlinka
            int split = message.IndexOf('|');
            string prefix = split > 0 ? message.Substring(0, split) : "?";
            var marker = Encoding.UTF8.GetBytes($"DROP|{prefix}|{bytes.Length}");
            _client.Send(marker, marker.Length, _endpoint);
        }
        catch { /* fire and forget */ }
    }

    public void Dispose()
    {
        Logger.OnLogWritten -= OnLog;
        AppDomain.CurrentDomain.UnhandledException -= OnCrash;
        _client?.Dispose();
    }
}

