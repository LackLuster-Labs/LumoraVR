// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public interface IValue<T> : IChangeable
{
    T Value { get; set; }
}

public interface IField : IChangeable, ILinkable, IInitializable
{
    object BoxedValue { get; set; }
    Type ValueType { get; }
    bool CanWrite { get; }
}

public interface IField<T> : IField, IValue<T>
{
}

public delegate void SyncFieldEvent<T>(IField<T> field);
