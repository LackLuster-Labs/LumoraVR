// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

public interface IUpdatable : IWorldElement
{
    bool IsStarted { get; }

    new bool IsDestroyed { get; }

    bool IsChangeDirty { get; }

    int LastChangeUpdateIndex { get; }

    // lower runs first. -1000000 tracked devices, -5000 avatar IK, 0 default, 1000000 late update
    int UpdateOrder { get; }

    void InternalRunStartup();

    // the check InternalRunUpdate starts with, a pass that times each one skips the ones that wont run before the clock
    bool ShouldRunUpdate { get; }

    void InternalRunUpdate();

    void InternalRunApplyChanges(int changeUpdateIndex);

    void InternalRunDestruction();
}

[System.AttributeUsage(System.AttributeTargets.Class, Inherited = true)]
public class DefaultUpdateOrderAttribute : System.Attribute
{
    public int Order { get; }

    public DefaultUpdateOrderAttribute(int order)
    {
        Order = order;
    }
}
