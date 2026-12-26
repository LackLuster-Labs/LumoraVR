// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using Lumora.Core.Photos;

namespace Lumora.Core;

public sealed record MarketSpinSheet(byte[] Bytes, string Extension, int Frames);

// the item page's spin. the publisher's machine films the item from all round on a turntable, one sheet of frames left
// to right then down, so browsing never sends anyone the mesh. the camera goes round, the item is never touched -xlinka
public static class MarketSpinCapture
{
    public const int Frames = 36;
    public const int Columns = 6;
    public const int FrameSize = 512;
    private const float FieldOfView = 30f;
    private const float Deg = MathF.PI / 180f;
    // six cameras at a time, 36 render targets at once is a lot of memory for one picture
    private const int Batch = 6;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    // null when nothing could be filmed, the listing goes up without a spin then
    public static async Task<MarketSpinSheet?> CaptureAsync(Slot slot)
    {
        var world = slot?.World;
        if (slot == null || slot.IsDestroyed || world == null || world.IsDisposed || world.IsDestroyed)
            return null;
        var done = new TaskCompletionSource<MarketSpinSheet?>(TaskCreationOptions.RunContinuationsAsynchronously);
        world.StartTask(async () =>
        {
            try
            {
                done.TrySetResult(await TakeAsync(world, slot));
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException)
                    Logging.Logger.Warn($"Market: no spin of \"{slot.Name}\": {ex.Message}");
                done.TrySetResult(null);
            }
        });
        var first = await Task.WhenAny(done.Task, Task.Delay(Patience)).ConfigureAwait(false);
        if (first != done.Task)
        {
            Logging.Logger.Warn($"Market: the spin of \"{slot.Name}\" took too long, going without one");
            return null;
        }
        return await done.Task.ConfigureAwait(false);
    }

    private static async Task<MarketSpinSheet?> TakeAsync(World world, Slot slot)
    {
        await WorldContext.ToWorld();
        if (slot.IsDestroyed || !Turntable(slot, out var views, out float distance, out float radius))
            return null;
        var lens = new PhotoLens(FieldOfView, FrameSize, FrameSize)
        {
            Only = slot,
            Transparent = true,
            Studio = true,
            NearClip = MathF.Max(0.001f, (distance - radius) * 0.5f),
        };
        int rows = (Frames + Columns - 1) / Columns;
        int width = FrameSize * Columns, height = FrameSize * rows;
        var sheet = new byte[width * height * 4];
        for (int start = 0; start < Frames; start += Batch)
        {
            int count = System.Math.Min(Batch, Frames - start);
            var frames = await PhotoShot.TakeRawAsync(world, new ArraySegment<(float3, floatQ)>(views, start, count), lens);
            if (slot.IsDestroyed || frames == null)
                return null;
            for (int i = 0; i < count; i++)
            {
                if (frames[i] is not { Width: FrameSize, Height: FrameSize } frame)
                    return null;
                int cell = start + i;
                Place(frame.Rgba, sheet, width, (cell % Columns) * FrameSize, (cell / Columns) * FrameSize);
            }
        }
        await WorldContext.ToBackground();
        var (bytes, encoding) = PhotoEncoder.Encode(sheet, width, height, ImageEncoding.Webp, 0.9f);
        return bytes is { Length: > 0 } ? new MarketSpinSheet(bytes, encoding.Extension(), Frames) : null;
    }

    // one distance and one centre for every frame so the item turns in place instead of jumping about. the camera
    // starts at its front, slightly above, and steps round by 10 degrees
    private static bool Turntable(Slot slot, out (float3 Position, floatQ Rotation)[] views, out float distance, out float radius)
    {
        views = Array.Empty<(float3, floatQ)>();
        distance = 0f;
        radius = 0f;
        if (!SlotBoundsHelper.TryComputeLocalBounds(slot, out var box))
            return false;
        Span<float3> corners = stackalloc float3[8];
        var centre = slot.LocalPointToGlobal(box.Center);
        for (int i = 0; i < 8; i++)
        {
            corners[i] = slot.LocalPointToGlobal(new float3(
                (i & 1) == 0 ? box.Min.x : box.Max.x,
                (i & 2) == 0 ? box.Min.y : box.Max.y,
                (i & 4) == 0 ? box.Min.z : box.Max.z));
            radius = MathF.Max(radius, (corners[i] - centre).Length);
        }
        if (!(radius > 1e-5f) || float.IsInfinity(radius))
            return false;

        bool avatar = OwnParts.Component<AvatarForm>(slot) != null;
        var front = slot.GlobalRotation * float3.Backward;
        front.y = 0f;
        front = front.LengthSquared < 1e-8f ? float3.Backward : front.Normalized;
        float rise = (avatar ? 8f : 20f) * Deg;
        float tan = MathF.Tan(FieldOfView * 0.5f * Deg);

        var toward = new float3[Frames];
        for (int f = 0; f < Frames; f++)
        {
            float turn = f * (360f / Frames) * Deg;
            var round = new float3(front.x * MathF.Cos(turn) + front.z * MathF.Sin(turn), 0f, front.z * MathF.Cos(turn) - front.x * MathF.Sin(turn));
            toward[f] = (round * MathF.Cos(rise) + float3.Up * MathF.Sin(rise)).Normalized;
            var rotation = PhotoShot.Looking(-toward[f], float3.Up);
            var right = rotation * float3.Right;
            var up = rotation * float3.Up;
            foreach (var corner in corners)
            {
                var d = corner - centre;
                float reach = MathF.Max(MathF.Abs(float3.Dot(d, right)), MathF.Abs(float3.Dot(d, up)));
                distance = MathF.Max(distance, reach / tan + float3.Dot(d, toward[f]));
            }
        }
        distance = MathF.Max(distance * 1.08f, radius * 1.05f);

        views = new (float3, floatQ)[Frames];
        for (int f = 0; f < Frames; f++)
            views[f] = (centre + toward[f] * distance, PhotoShot.Looking(-toward[f], float3.Up));
        return true;
    }

    // film colours come scaled by coverage, divided back out so the clear background leaves no dark rim
    private static void Place(byte[] frame, byte[] sheet, int sheetWidth, int left, int top)
    {
        for (int y = 0; y < FrameSize; y++)
        {
            int from = y * FrameSize * 4;
            int to = ((top + y) * sheetWidth + left) * 4;
            for (int x = 0; x < FrameSize; x++, from += 4, to += 4)
            {
                int a = frame[from + 3];
                sheet[to + 3] = (byte)a;
                if (a == 0)
                    continue;
                if (a == 255)
                {
                    sheet[to] = frame[from];
                    sheet[to + 1] = frame[from + 1];
                    sheet[to + 2] = frame[from + 2];
                    continue;
                }
                float coverage = a / 255f;
                for (int c = 0; c < 3; c++)
                    sheet[to + c] = (byte)System.Math.Clamp((int)(ToGamma(ToLinear(frame[from + c] / 255f) / coverage) * 255f + 0.5f), 0, 255);
            }
        }
    }

    private static float ToLinear(float v)
        => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);

    private static float ToGamma(float v)
    {
        v = System.Math.Clamp(v, 0f, 1f);
        return v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;
    }
}
