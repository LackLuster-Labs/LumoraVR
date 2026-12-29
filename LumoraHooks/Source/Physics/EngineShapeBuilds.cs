// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Helpers;

// shape-prebuild runs on any thread, hand over the result on the world thread - xlinka
// unsupported engines use synchronous shape construction - xlinka
internal sealed class EngineShapeBuilds : IShapeBuildBackend
{
    private const string OffArg = "--no-background-colliders";

    private static readonly StringName TagCall = "shape_prebuild_tag";
    private static readonly StringName BuildCall = "shape_prebuild";
    private static readonly StringName LoadCall = "shape_prebuilt_load";
    private static readonly StringName HandCall = "shape_set_prebuilt";
    private static readonly StringName FreeCall = "shape_prebuilt_free";

    private static int _state = -1;

    private readonly GodotObject _server;

    private EngineShapeBuilds(GodotObject server, string tag)
    {
        _server = server;
        Tag = tag;
    }

    public string Tag { get; }

    // main thread, looked up once
    public static bool On
    {
        get
        {
            if (_state < 0)
                Detect();
            return _state == 1 && ShapeBuildQueue.Available;
        }
    }

    private static void Detect()
    {
        _state = 0;
        try
        {
            foreach (var arg in OS.GetCmdlineArgs())
            {
                if (arg == OffArg)
                {
                    LumoraLogger.Log($"ColliderShapes: {OffArg}, mesh colliders build on the main thread");
                    return;
                }
            }
            var server = PhysicsServer3D.Singleton;
            if (!server.HasMethod(TagCall))
            {
                LumoraLogger.Log("ColliderShapes: stock engine, mesh colliders build on the main thread");
                return;
            }
            string tag;
            using (var answer = server.Call(TagCall))
                tag = answer.AsString();
            if (string.IsNullOrEmpty(tag))
            {
                LumoraLogger.Log("ColliderShapes: this physics engine can't build shapes ahead, mesh colliders build on the main thread");
                return;
            }
            ShapeBuildQueue.Use(new EngineShapeBuilds(server, tag));
            _state = 1;
            LumoraLogger.Log($"ColliderShapes: mesh colliders build on {ShapeBuildQueue.Workers} worker thread(s) and load back from the shape cache ({tag}), {OffArg} builds them on the main thread");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ColliderShapes: off, mesh colliders build on the main thread ({ex.Message})");
        }
    }

    // a hand over the engine turned down means the two halves disagree, everything goes back to the old way -xlinka
    public static void Refused()
    {
        if (_state != 1)
            return;
        _state = 0;
        ShapeBuildQueue.Use(null);
        LumoraLogger.Warn("ColliderShapes: the engine refused a built shape, mesh colliders build on the main thread from here on");
    }

    // main thread, before the shape goes on a body. the ticket is used up either way
    public static bool Hand(Shape3D shape, long ticket)
    {
        using var answer = PhysicsServer3D.Singleton.Call(HandCall, shape.GetRid(), ticket);
        return answer.AsBool();
    }

    public byte[]? Build(ShapeBuildData data)
    {
        int type;
        Variant payload;
        global::Godot.Collections.Dictionary? holder = null;
        switch (data.Kind)
        {
            case ShapeBuildKind.Mesh:
                {
                    type = (int)PhysicsServer3D.ShapeType.ConcavePolygon;
                    holder = new global::Godot.Collections.Dictionary();
                    using (var faces = Variant.CreateFrom(Vector3Span(data.Points, data.Count)))
                        holder["faces"] = faces;
                    holder["backface_collision"] = data.BackFaces;
                    payload = holder;
                    break;
                }
            case ShapeBuildKind.Field:
                {
                    type = (int)PhysicsServer3D.ShapeType.Heightmap;
                    holder = new global::Godot.Collections.Dictionary();
                    using (var heights = Variant.CreateFrom(new Span<float>(data.Heights, 0, System.Math.Min(data.Heights.Length, data.Width * data.Depth))))
                        holder["heights"] = heights;
                    holder["width"] = data.Width;
                    holder["depth"] = data.Depth;
                    payload = holder;
                    break;
                }
            default:
                type = (int)PhysicsServer3D.ShapeType.ConvexPolygon;
                payload = Variant.CreateFrom(Vector3Span(data.Points, data.Count));
                break;
        }
        try
        {
            using var answer = _server.Call(BuildCall, type, payload, -1.0);
            var bytes = answer.AsByteArray();
            return bytes.Length == 0 ? null : bytes;
        }
        finally
        {
            payload.Dispose();
            holder?.Dispose();
        }
    }

    public long Load(byte[] bytes)
    {
        using var answer = _server.Call(LoadCall, bytes);
        return answer.AsInt64();
    }

    public void Free(long ticket)
    {
        using var answer = _server.Call(FreeCall, ticket);
    }

    // same layout, three floats each
    private static Span<Vector3> Vector3Span(float3[] points, int count)
        => MemoryMarshal.Cast<float3, Vector3>(new Span<float3>(points, 0, System.Math.Clamp(count, 0, points.Length)));
}
