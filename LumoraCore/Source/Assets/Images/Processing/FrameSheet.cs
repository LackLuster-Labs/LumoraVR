// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

public sealed class FrameSheet
{
    public const int MaxEdge = 4096;
    public const int MaxFrames = 128;

    // frames under ShortestFrameMs like 0 or 10 ms show for 100 ms, what readers of the format have always done, dont ask
    public const int ShortestFrameMs = 20;
    public const int UnsetFrameMs = 100;

    public byte[] Pixels { get; }
    public int Width { get; }
    public int Height { get; }
    public int Frames { get; }
    public int Columns { get; }
    public int Rows => (Frames + Columns - 1) / Columns;

    // file's own frame size, before reduction
    public int FrameWidth { get; }
    public int FrameHeight { get; }

    public int[] DurationsMs { get; }

    public bool Reduced => Width != Columns * FrameWidth || Height != Rows * FrameHeight;

    public int LoopMs
    {
        get
        {
            long total = 0;
            foreach (var ms in DurationsMs)
                total += ms;
            return (int)System.Math.Min(int.MaxValue, total);
        }
    }

    // average rate, for players that run the sheet at one speed
    public float Fps
    {
        get
        {
            int loop = LoopMs;
            return loop > 0 ? (float)System.Math.Clamp(Frames * 1000.0 / loop, 0.1, 50.0) : 10f;
        }
    }

    private FrameSheet(byte[] pixels, int width, int height, int frames, int columns, int frameWidth, int frameHeight, int[] durations)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Frames = frames;
        Columns = columns;
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
        DurationsMs = durations;
    }

    public static int FrameDuration(int ms) => ms < ShortestFrameMs ? UnsetFrameMs : ms;

    // GIF or animated WebP with 2+ frames, reads the container only
    public static bool IsAnimatedSource(ReadOnlySpan<byte> data)
        => GifDecoder.IsGif(data) ? GifDecoder.CountFrames(data, 2) >= 2
            : WebpStill.IsAnimated(data) && WebpStill.CountFrames(data, 2) >= 2;

    public static bool IsAnimatedFile(string path)
    {
        try
        {
            return System.IO.File.Exists(path) && IsAnimatedSource(System.IO.File.ReadAllBytes(path));
        }
        catch (Exception)
        {
            return false;
        }
    }

    // kept frame showing at seconds into a loop running forever from 0
    public static int FrameAt(int[]? durationsMs, double seconds)
    {
        if (durationsMs == null || durationsMs.Length <= 1)
            return 0;
        long loop = 0;
        foreach (var ms in durationsMs)
            loop += System.Math.Max(1, ms);
        // session clock reads like the wall clock, ms overflow an int, so go through long first
        long at = (long)System.Math.Floor(seconds * 1000.0) % loop;
        if (at < 0)
            at += loop;
        for (int i = 0; i < durationsMs.Length; i++)
        {
            at -= System.Math.Max(1, durationsMs[i]);
            if (at < 0)
                return i;
        }
        return durationsMs.Length - 1;
    }

    // frame rect on the sheet in UV, V counts down from the top row
    public static Math.Rect FrameRect(int frame, int frames, int columns)
    {
        if (frames <= 1)
            return Math.Rect.UnitRect;
        columns = System.Math.Clamp(columns, 1, frames);
        int rows = (frames + columns - 1) / columns;
        frame = ((frame % frames) + frames) % frames;
        float w = 1f / columns;
        float h = 1f / rows;
        return new Math.Rect(frame % columns * w, frame / columns * h, w, h);
    }

    public sealed class Builder
    {
        private readonly int _count;
        private readonly int _step;
        private readonly int _kept;
        private readonly int _columns;
        private readonly int _frameWidth;
        private readonly int _frameHeight;
        private readonly int _cellWidth;
        private readonly int _cellHeight;
        private readonly int _width;
        private readonly byte[] _pixels;
        private readonly int[] _durations;
        private int _placed;

        private Builder(int count, int step, int kept, int columns, int rows, int frameWidth, int frameHeight, int cellWidth, int cellHeight)
        {
            _count = count;
            _step = step;
            _kept = kept;
            _columns = columns;
            _frameWidth = frameWidth;
            _frameHeight = frameHeight;
            _cellWidth = cellWidth;
            _cellHeight = cellHeight;
            _width = columns * cellWidth;
            _pixels = new byte[(long)_width * rows * cellHeight * 4];
            _durations = new int[kept];
        }

        // count = frames the file holds. cap = the size cap the texture loads under, 0 for none
        public static Builder? Begin(int frameWidth, int frameHeight, int count, int cap)
        {
            if (frameWidth <= 0 || frameHeight <= 0 || count <= 0)
                return null;

            int maxColumns = System.Math.Max(1, MaxEdge / frameWidth);
            int maxRows = System.Math.Max(1, MaxEdge / frameHeight);
            long capacity = (long)maxColumns * maxRows;
            int limit = (int)System.Math.Max(1, System.Math.Min(System.Math.Min(count, MaxFrames), capacity));
            int step = System.Math.Max(1, (count + limit - 1) / limit);
            int kept = (count + step - 1) / step;

            // as close to square as the frames allow so neither edge hits the limit early
            int columns = (int)System.Math.Ceiling(System.Math.Sqrt(kept * (double)frameHeight / frameWidth));
            columns = System.Math.Clamp(columns, 1, System.Math.Min(maxColumns, kept));
            int rows = (kept + columns - 1) / columns;
            if (rows > maxRows)
            {
                rows = maxRows;
                columns = (kept + rows - 1) / rows;
            }

            int edge = cap > 0 ? System.Math.Min(cap, MaxEdge) : MaxEdge;
            long sheetWidth = (long)columns * frameWidth;
            long sheetHeight = (long)rows * frameHeight;
            int cellWidth = frameWidth, cellHeight = frameHeight;
            long longest = System.Math.Max(sheetWidth, sheetHeight);
            if (longest > edge)
            {
                double scale = edge / (double)longest;
                cellWidth = System.Math.Max(1, (int)(frameWidth * scale));
                cellHeight = System.Math.Max(1, (int)(frameHeight * scale));
            }
            return new Builder(count, step, kept, columns, rows, frameWidth, frameHeight, cellWidth, cellHeight);
        }

        public int Count => _count;

        // true if the sheet keeps this frame, callers only pass pixels for those
        public bool Wants(int index) => index % _step == 0 && index / _step < _kept;

        // every frame goes through here for its duration, rgba as the whole canvas in top-down rows only for wanted ones
        public void Add(int index, byte[]? rgba, int durationMs)
        {
            if (index < 0 || index >= _count)
                return;
            int slot = System.Math.Min(index / _step, _kept - 1);
            _durations[slot] += FrameDuration(durationMs);
            if (rgba == null || !Wants(index) || slot != _placed)
                return;

            var cell = _cellWidth == _frameWidth && _cellHeight == _frameHeight
                ? rgba
                : BoxReducer.Reduce(rgba, _frameWidth, _frameHeight, _cellWidth, _cellHeight);
            int x = slot % _columns * _cellWidth;
            int y = slot / _columns * _cellHeight;
            int row = _cellWidth * 4;
            for (int r = 0; r < _cellHeight; r++)
                Buffer.BlockCopy(cell, r * row, _pixels, (((y + r) * _width) + x) * 4, row);
            _placed++;
        }

        // null when no frame landed, a file that ends early keeps what it had
        public FrameSheet? Finish()
        {
            if (_placed == 0)
                return null;
            int frames = _placed;
            int columns = System.Math.Min(_columns, frames);
            var durations = new int[frames];
            Array.Copy(_durations, durations, frames);
            for (int i = 0; i < frames; i++)
            {
                if (durations[i] <= 0)
                    durations[i] = UnsetFrameMs;
            }

            int rows = (frames + columns - 1) / columns;
            int width = columns * _cellWidth;
            int height = rows * _cellHeight;
            byte[] pixels = _pixels;
            if (width != _width || (long)height * width * 4 != pixels.LongLength)
            {
                pixels = new byte[(long)width * height * 4];
                for (int r = 0; r < height; r++)
                    Buffer.BlockCopy(_pixels, r * _width * 4, pixels, r * width * 4, width * 4);
            }
            return new FrameSheet(pixels, width, height, frames, columns, _frameWidth, _frameHeight, durations);
        }
    }
}
