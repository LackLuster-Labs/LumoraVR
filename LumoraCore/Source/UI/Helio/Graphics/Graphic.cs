// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Helio.UI;

public abstract class Graphic : CanvasParticipant
{
    public abstract bool NeedsMeshPrep { get; }

    // if false, batcher can reorder graphics on the same rect for fewer drawcalls - xlinka
    public virtual bool KeepsSiblingOrder => true;

    // true = EmitGeometry trims to RenderData.GeometryClipRect, needed for a clip moving with the chunk
    // false keeps the window on the material, stale as the chunk scrolls. default false so nothing is left unclipped -xlinka
    public virtual bool TrimsGeometryToClip => false;

    // has to be a superset of what EmitGeometry emits, too big costs a draw call and too small fucks up what covers
    // what
    // null = a surface of its own. main thread, after SnapshotState -xlinka
    public virtual Rect? MeasureBounds() => null;

    public abstract void EmitGeometry(DrawBatch.RenderData renderData);

    public abstract bool HitsPoint(in float2 point);

    public virtual ValueTask PrepareMeshAsync() => default;
}
