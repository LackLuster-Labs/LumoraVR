// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public class RangeAttribute : Attribute
{
    public float Min { get; }

    public float Max { get; }

    public string TextFormat { get; }

    // 0 = auto
    public float Step { get; }

    public bool Exponential { get; }

    // the slider spans Min..Max but a typed number may go past either end, for a value that usually sits in the range
    // and can still sensibly leave it, like a shape weight pushed past full -xlinka
    public bool Soft { get; }

    public RangeAttribute(float min, float max, string textFormat = "F2", float step = 0f, bool exponential = false, bool soft = false)
    {
        Min = min;
        Max = max;
        TextFormat = textFormat;
        Step = step;
        Exponential = exponential;
        Soft = soft;
    }

    public RangeAttribute(int min, int max, string textFormat = "F0", float step = 1f, bool exponential = false)
    {
        Min = min;
        Max = max;
        TextFormat = textFormat;
        Step = step;
        Exponential = exponential;
    }
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public class ReadOnlyAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public class TooltipAttribute : Attribute
{
    public string Text { get; }

    public TooltipAttribute(string text)
    {
        Text = text;
    }
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public class GroupAttribute : Attribute
{
    public string Name { get; }

    public GroupAttribute(string name)
    {
        Name = name;
    }
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public class SpaceAttribute : Attribute
{
    public float Height { get; }

    public SpaceAttribute(float height = 10f)
    {
        Height = height;
    }
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public class HeaderAttribute : Attribute
{
    public string Text { get; }

    public HeaderAttribute(string text)
    {
        Text = text;
    }
}
