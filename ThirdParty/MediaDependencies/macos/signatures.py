# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import hashlib
from pathlib import Path
import struct

import macho


def verify_adhoc(path):
    data = Path(path).read_bytes()
    slices = macho.read(path)
    if not slices:
        raise ValueError(f"Not a Mach-O binary: {path}")
    for item in slices:
        offset, size = item.signature
        if size < 12:
            raise ValueError(f"Missing embedded signature: {path}")
        signature = data[item.offset + offset:item.offset + offset + size]
        magic, length, count = struct.unpack_from(">III", signature)
        if magic != 0xFADE0CC0 or length > size or 12 + count * 8 > length:
            raise ValueError(f"Invalid signature container: {path}")
        blobs = {}
        for index in range(count):
            kind, start = struct.unpack_from(">II", signature, 12 + index * 8)
            if start < 12 + count * 8 or start + 8 > length or kind in blobs:
                raise ValueError(f"Invalid signature entry: {path}")
            blob_size = struct.unpack_from(">I", signature, start + 4)[0]
            if blob_size < 8 or start + blob_size > length:
                raise ValueError(f"Invalid signature blob: {path}")
            blobs[kind] = signature[start:start + blob_size]
        directories = [blob for kind, blob in blobs.items() if kind == 0 or 0x1000 <= kind < 0x1006]
        if not directories:
            raise ValueError(f"Missing CodeDirectory: {path}")
        for directory in directories:
            if len(directory) < 44 or struct.unpack_from(">I", directory)[0] != 0xFADE0C02:
                raise ValueError(f"Invalid CodeDirectory: {path}")
            version, flags, hashes, _, special, slots, limit = struct.unpack_from(">IIIIIII", directory, 8)
            hash_size, hash_type, _, page_shift = struct.unpack_from(">BBBB", directory, 36)
            algorithms = {1: ("sha1", 20), 2: ("sha256", 32), 3: ("sha256", 20), 4: ("sha384", 48)}
            if not flags & 2 or hash_type not in algorithms or hash_size != algorithms[hash_type][1] or page_shift > 20:
                raise ValueError(f"Unsupported ad-hoc CodeDirectory: {path}")
            if version >= 0x20100 and (len(directory) < 48 or struct.unpack_from(">I", directory, 44)[0]):
                raise ValueError(f"Unsupported signature scatter table: {path}")
            if version >= 0x20300:
                if len(directory) < 64:
                    raise ValueError(f"Truncated CodeDirectory: {path}")
                wide_limit = struct.unpack_from(">Q", directory, 56)[0]
                if wide_limit:
                    limit = wide_limit
            page = (1 << page_shift) if page_shift else limit
            if not page or limit != offset or slots != (limit + page - 1) // page:
                raise ValueError(f"Incomplete signed code range: {path}")
            if hashes - special * hash_size < 44 or hashes + slots * hash_size > len(directory):
                raise ValueError(f"Invalid signature hash table: {path}")
            algorithm = algorithms[hash_type][0]
            for index in range(slots):
                start = index * page
                content = data[item.offset + start:item.offset + min(start + page, limit)]
                expected = directory[hashes + index * hash_size:hashes + (index + 1) * hash_size]
                if hashlib.new(algorithm, content).digest()[:hash_size] != expected:
                    raise ValueError(f"Signed code page {index} changed: {path}")
            for index in range(1, special + 1):
                expected = directory[hashes - index * hash_size:hashes - (index - 1) * hash_size]
                if index in blobs:
                    actual = hashlib.new(algorithm, blobs[index]).digest()[:hash_size]
                else:
                    actual = bytes(hash_size)
                if actual != expected:
                    raise ValueError(f"Signed special slot {index} changed or needs external data: {path}")
