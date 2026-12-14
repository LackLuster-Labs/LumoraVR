# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import hashlib
import json
from pathlib import Path
import struct


def check(path):
    data = path.read_bytes()
    if len(data) < 64 or data[:2] != b"MZ":
        raise ValueError("Missing DOS header")
    pe = struct.unpack_from("<I", data, 60)[0]
    if pe < 64 or pe + 24 > len(data) or data[pe:pe + 4] != b"PE\0\0":
        raise ValueError("Missing PE header")
    machine, section_count = struct.unpack_from("<HH", data, pe + 4)
    optional_size, characteristics = struct.unpack_from("<HH", data, pe + 20)
    optional = pe + 24
    sections = optional + optional_size
    if (machine != 0x14C or not characteristics & 0x2000 or optional_size < 224
            or sections + section_count * 40 > len(data)
            or struct.unpack_from("<H", data, optional)[0] != 0x10B):
        raise ValueError("Expected an AnyCPU PE32/I386 DLL, not an architecture-specific assembly")
    if struct.unpack_from("<I", data, optional + 92)[0] < 15:
        raise ValueError("Missing CLI data directory")

    def offset(rva, size):
        for index in range(section_count):
            entry = sections + index * 40
            virtual_size, address, raw_size, raw = struct.unpack_from("<IIII", data, entry + 8)
            delta = rva - address
            if 0 <= delta < max(virtual_size, raw_size):
                if delta + size > raw_size or raw + delta + size > len(data):
                    raise ValueError("CLI data extends outside its PE section")
                return raw + delta
        raise ValueError("CLI data does not belong to a PE section")

    cli_rva, cli_size = struct.unpack_from("<II", data, optional + 96 + 14 * 8)
    if not cli_rva or cli_size < 72:
        raise ValueError("Missing CLI header")
    cli = offset(cli_rva, cli_size)
    if struct.unpack_from("<I", data, cli)[0] < 72:
        raise ValueError("Truncated CLI header")
    flags = struct.unpack_from("<I", data, cli + 16)[0]
    if not flags & 1 or flags & 0x20012:
        raise ValueError(f"Expected IL-only AnyCPU without 32-bit preference or native entry point, flags={flags:#x}")
    metadata_rva, metadata_size = struct.unpack_from("<II", data, cli + 8)
    metadata = offset(metadata_rva, metadata_size)
    if metadata_size < 4 or data[metadata:metadata + 4] != b"BSJB":
        raise ValueError("Missing managed metadata")
    return {"file": path.name, "sha256": hashlib.sha256(data).hexdigest(),
            "machine": "I386", "format": "PE32", "corflags": flags, "platform": "AnyCPU"}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("assembly", type=Path)
    args = parser.parse_args()
    print(json.dumps(check(args.assembly), indent=2))
