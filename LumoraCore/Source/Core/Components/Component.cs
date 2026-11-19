// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

public abstract class Component : ComponentBase<Component>
{
    public Slot Slot { get; private set; } = null!;

    public bool IsUnderLocalUser => Slot?.IsUnderLocalUser ?? false;

    protected override bool CanRunUpdates => Slot?.IsActive ?? false;

    internal override void Initialize(ContainerWorker<Component> container, bool isNew)
    {
        Slot = (container as Slot)!;
        base.Initialize(container, isNew);
    }

    // GetReferencedObjects comes from Worker sync-ref members. the owning Slot is reached structurally so it isnt listed

    public override string ParentHierarchyToString()
    {
        return Slot?.ParentHierarchyToString() ?? $"{GetType().Name}(Unattached)";
    }

    public override void OnCommonUpdate()
    {
        var delta = World?.UpdateManager?.DeltaTime ?? 0f;
        OnUpdate(delta);
    }

    public virtual void OnUpdate(float delta) { }

    public virtual void OnLateUpdate(float delta) { }

    public void InternalRunLateUpdate(float delta)
    {
        if (IsDestroyed || !IsExecutionAllowed || !Enabled.Value || !CanRunUpdates)
        {
            return;
        }

        OnLateUpdate(delta);
    }

    public virtual void Encode(BinaryWriter writer)
    {
        if (writer == null)
            throw new ArgumentNullException(nameof(writer));

        writer.Write(SyncMemberCount);
        for (int i = 0; i < SyncMemberCount; i++)
        {
            writer.Write(GetSyncMemberName(i));
            GetSyncMember(i)?.Encode(writer);
        }
    }

    public virtual void Decode(BinaryReader reader)
    {
        if (reader == null)
            throw new ArgumentNullException(nameof(reader));

        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var field = TryGetField(name) as ISyncMember;
            field?.Decode(reader);
        }
    }
}
