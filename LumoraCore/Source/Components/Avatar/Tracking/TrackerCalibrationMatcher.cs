// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Avatar;

internal sealed class TrackerCalibrationMatcher
{
    private const float Blocked = 1e9f;
    private int _trackers;
    private int _joints;
    private int _columns;
    private float[] _cost = Array.Empty<float>();
    private float[] _rowPotential = Array.Empty<float>();
    private float[] _columnPotential = Array.Empty<float>();
    private float[] _distance = Array.Empty<float>();
    private int[] _owner = Array.Empty<int>();
    private int[] _previous = Array.Empty<int>();
    private int[] _assignment = Array.Empty<int>();
    private bool[] _visited = Array.Empty<bool>();

    public void Reset(int trackers, int joints)
    {
        if (_trackers != trackers || _joints != joints)
        {
            _trackers = trackers;
            _joints = joints;
            _columns = joints + trackers;
            _cost = new float[trackers * joints];
            _rowPotential = new float[trackers + 1];
            _columnPotential = new float[_columns + 1];
            _distance = new float[_columns + 1];
            _owner = new int[_columns + 1];
            _previous = new int[_columns + 1];
            _visited = new bool[_columns + 1];
            _assignment = new int[trackers];
        }
        Array.Fill(_cost, Blocked);
        Array.Fill(_assignment, -1);
        Array.Clear(_rowPotential);
        Array.Clear(_columnPotential);
        Array.Clear(_owner);
    }

    public void Offer(int tracker, int joint, float cost)
        => _cost[tracker * _joints + joint] = System.Math.Clamp(cost, 0f, 1f);

    public int JointFor(int tracker) => _assignment[tracker];

    public void Solve()
    {
        // unmatched columns cost more than every valid edge combined. closest-first can strand a foot
        // when the other puck could have taken either joint - xlinka
        float unmatched = _trackers + 1f;
        for (int row = 1; row <= _trackers; row++)
        {
            _owner[0] = row;
            Array.Fill(_distance, Blocked);
            Array.Clear(_visited);
            int column = 0;
            do
            {
                _visited[column] = true;
                int current = _owner[column];
                float delta = Blocked;
                int next = 0;
                for (int candidate = 1; candidate <= _columns; candidate++)
                {
                    if (_visited[candidate])
                        continue;
                    float cost = candidate <= _joints ? _cost[(current - 1) * _joints + candidate - 1] : unmatched;
                    float remaining = cost - _rowPotential[current] - _columnPotential[candidate];
                    if (remaining < _distance[candidate])
                    {
                        _distance[candidate] = remaining;
                        _previous[candidate] = column;
                    }
                    if (_distance[candidate] < delta)
                    {
                        delta = _distance[candidate];
                        next = candidate;
                    }
                }
                for (int candidate = 0; candidate <= _columns; candidate++)
                {
                    if (_visited[candidate])
                    {
                        _rowPotential[_owner[candidate]] += delta;
                        _columnPotential[candidate] -= delta;
                    }
                    else
                        _distance[candidate] -= delta;
                }
                column = next;
            } while (_owner[column] != 0);

            do
            {
                int previous = _previous[column];
                _owner[column] = _owner[previous];
                column = previous;
            } while (column != 0);
        }
        for (int column = 1; column <= _joints; column++)
        {
            if (_owner[column] > 0)
                _assignment[_owner[column] - 1] = column - 1;
        }
    }
}
