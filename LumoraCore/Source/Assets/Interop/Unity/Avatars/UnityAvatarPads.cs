// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private sealed partial class FeatureBuilder
    {
        private readonly List<(UnityVrcPlan.Pad Entry, AvatarPad Pad)> _pads = new();
        // where a parameters value lives once a pad sets it, a second pad setting it shares the first ones -xlinka
        private readonly Dictionary<string, IField<float>> _padFields = new(StringComparer.Ordinal);

        // a pad only plays through the live program, a menu turned into poses one by one has nowhere to put one
        private void Pads(UnityVrcPlan plan, bool live)
        {
            if (plan.Pads.Count == 0)
                return;
            if (!live)
            {
                foreach (var _ in plan.Pads)
                    Skip("menu sticks on an avatar whose animator is not kept");
                return;
            }
            foreach (var entry in plan.Pads)
            {
                var slot = MenuSlot().AddSlot(string.IsNullOrEmpty(entry.Path) ? "Pad" : entry.Path);
                var pad = slot.AttachComponent<AvatarPad>();
                pad.Path.Value = entry.Path;
                pad.FourWay.Value = entry.FourWay;
                pad.UpLabel.Value = entry.Labels[0];
                pad.RightLabel.Value = entry.Labels[1];
                pad.DownLabel.Value = entry.Labels[2];
                pad.LeftLabel.Value = entry.Labels[3];
                pad.Default.Value = new float2(entry.DefaultX, entry.DefaultY);
                pad.Saved.Value = entry.Saved;
                Icon(plan, pad.Icon, entry.Icon);
                _pads.Add((entry, pad));
                _result.Pads++;
            }
        }

        // ahead of the dials inputs. each way sets the field its parameter is read from, a dials own value when a
        // dial turns the same parameter, else one of the pads own. the parameter the control holds while up is
        // switched by the pad being open, same as a dials
        private void PadInputs()
        {
            foreach (var (entry, pad) in _pads)
            {
                if (pad.IsDestroyed)
                    continue;
                for (int way = 0; way < entry.Parameters.Count; way++)
                {
                    var link = pad.Ways.Add();
                    if (PadField(entry, pad, way) is { } field)
                        link.Target = field;
                }
                // first in the list, or a switch of the same parameter thats on, like fly mode for a fly stick, would
                // win and the pad would hold fuck all while up
                if (entry.ControlParameter.Length > 0 && AnimatorInput(entry.ControlParameter) is { IsDestroyed: false } control)
                {
                    control.Switches.Insert(0, pad.Open);
                    control.SwitchValues.Insert(0, entry.ControlValue);
                }
            }
        }

        private IField<float>? PadField(UnityVrcPlan.Pad entry, AvatarPad pad, int way)
        {
            var name = entry.Parameters[way];
            if (name.Length == 0)
                return null;
            if (_padFields.TryGetValue(name, out var known) && !known.IsDestroyed)
                return known;
            IField<float> field;
            if (_sliderByParameter.TryGetValue(name, out var dial) && !dial.IsDestroyed)
            {
                field = dial.Holder.Value;
            }
            else
            {
                // already driven by something like a bone chain or a touch, the pad leaves it alone and that
                // direction holds still
                var input = AnimatorInput(name);
                if (input?.Source.Target != null || _receivers.ContainsKey(name))
                    return null;
                var holder = pad.Slot.AttachComponent<ValueHolder<float>>();
                var rest = new float2(entry.DefaultX, entry.DefaultY);
                holder.Value.Value = !entry.FourWay ? (way == 0 ? rest.x : rest.y) : way switch
                {
                    0 => MathF.Max(0f, rest.y),
                    1 => MathF.Max(0f, rest.x),
                    2 => MathF.Max(0f, -rest.y),
                    _ => MathF.Max(0f, -rest.x),
                };
                field = holder.Value;
                if (input != null)
                    input.Source.Target = holder.Value;
            }
            _padFields[name] = field;
            return field;
        }
    }
}
