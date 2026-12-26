"""Optional, byte-exact prefilters for the compact Windows archive only.

Their inverses are in Setup/RestoreData.cs. No filter is used for a changed
file format. The decoded bytes are verified against the distribution hashes.
"""

from array import array
from collections import Counter
import struct
import re
import sys


def branches(data):
    # Only used by the installer. Normalize relative branch targets in
    # native modules to improve compression of repeated calls. The high
    # byte stays in {00,ff}; false positives round-trip identically.
    if not data.startswith(b"MZ"):
        return
    output = bytearray(data)
    pos = 0
    for candidate in re.finditer(b"[\xe8\xe9]", data):
        i = candidate.start()
        if i < pos or i + 5 > len(data):
            continue
        # Reserve the full instruction even for an unmodified operand.
        # Overlapping candidates could otherwise change an earlier flag.
        pos = i + 5
        if data[i + 4] not in (0, 255):
            continue
        n = int.from_bytes(data[i + 1 : i + 4], "little")
        value = (n + i + 5) & 0xFFFFFF
        output[i + 1 : i + 4] = value.to_bytes(3, "little")
        if (value ^ n) & 0x800000:
            output[i + 4] ^= 255
    return output


def index_delta(data):
    # Sort token IDs in each set by decreasing frequency band, then encode
    # gaps in separate streams according to the bit width of the prior ID.
    # The inverse mapping and row sizes precede the gap data.
    if len(data) < 48 or sys.byteorder != "little":
        return
    total, items = struct.unpack_from("<QQ", data, 32)
    if not 1 < total < 500000 or len(data) != 48 + 8 * total + 4 * items or not 0 < items < 25000000:
        return
    table = array("Q", data[48 : 48 + 8 * total])
    values = array("I", data[48 + 8 * total :])
    if table[0] != 0 or table[-1] != items or max(values) > 65535:
        return
    counts = bytearray()
    streams = [array("H") for _ in range(17)]
    freq = Counter(values)
    order = sorted(freq, key=lambda k: (-((freq[k] + 1) ** 2).bit_length(), k))
    rank = {x: i for i, x in enumerate(order)}
    for begin, end in zip(table, table[1:]):
        if end < begin or end > items or end - begin > 255:
            return
        counts.append(end - begin)
        row = values[begin:end]
        if any(a >= b for a, b in zip(row, row[1:])):
            return
        lo = 0
        for index in sorted(rank[k] for k in row):
            streams[lo.bit_length()].append(index - lo)
            lo = index + 1
    body = b"".join(a.tobytes() for a in streams)
    meta = struct.pack("<18I", len(order), *map(len, streams))
    return data[:48] + meta + array("H", order).tobytes() + counts + body[::2] + body[1::2]


def varint(n):
    return bytes([n]) if n < 128 else bytes([128 + (n >> 7), n & 127])


def fields(page, start, count=6):
    # Parse only ordinary, self-contained SQLite index cells. The remaining
    # pages (including all overflow data) are copied verbatim.
    if start >= 4095:
        return
    size = page[start]
    if size > 127:
        size = ((size - 128) << 7) + page[start + 1]
    if size > 1002 or size < count + 1 or start + size + 1 + (size >= 128) > 4096:
        return
    h = start + 1 + (size >= 128)
    stop = h + page[h]
    if stop > h + size or not count + 1 <= page[h] <= 2 * count + 1:
        return
    s = h + 1
    raw = []
    lengths = []
    while s < stop:
        t = page[s]
        s += 1
        if t >= 128:
            if s == stop or page[s] > 127:
                return
            t = ((t - 128) << 7) + page[s]
            s += 1
        if t < 13 or t % 2 != 1:
            return
        lengths.append((t - 13) // 2)
        raw.append(varint(t))
    if len(lengths) != count or sum(lengths) != size - page[h]:
        return
    if page[start:stop] != varint(size) + bytes([page[h]]) + b"".join(raw):
        return
    return (start, stop, h + size, raw, lengths)


def encode_glosses(data, minimum=4_000_000):
    # One- or two-byte codes for characters in a large bilingual dictionary.
    # Both the UTF-8 symbol table and the original byte lengths are retained.
    # A zero-sized table means that the column uses unmodified bytes.
    ordinary = b"\0\0" + data
    if len(data) < minimum:
        return ordinary
    try:
        text = data.decode("utf8")
    except UnicodeError:
        return ordinary
    chars = Counter(text).most_common()
    first = 224
    if len(chars) > first + 256 * (256 - first):
        return ordinary
    table = bytearray(struct.pack("<H", len(chars)))
    codes = {}
    for i, (char, _) in enumerate(chars):
        b = char.encode("utf8")
        table.append(len(b))
        table.extend(b)
        codes[char] = bytes([i]) if i < first else bytes([first + ((i - first) >> 8), (i - first) & 255])
    for char in text:
        table += codes[char]
    return table if len(table) < len(ordinary) else ordinary


def leaf(page, count=6):
    if page[0] != 10:
        return []
    n = int.from_bytes(page[3:5], "big")
    if not 0 < n <= (410 if count == 6 else 599):
        return []
    records = []
    for start in struct.unpack_from(">" + str(n) + "H", page, 8):
        if start < 8 + 2 * n:
            return []
        cell = fields(page, start, count)
        if not cell:
            return []
        records.append(cell)
    return records


def reverse_cells(data):
    # Some dictionaries also carry a smaller reverse index. Match
    # self-contained leaf cells by exact bytes, never by a collated key.
    index = {}
    for o in range(4096, len(data), 4096):
        if data[o] != 10:
            continue
        page = data[o : o + 4096]
        for start, pos, end, _, lengths in leaf(page, 3):
            a = pos + lengths[0]
            b = a + lengths[1]
            index[page[a:b], page[b:end], page[pos:a]] = (o + start, end - start)
    return index


def remove_reverse(data):
    if len(data) > 8_388_608:
        return data, b""
    index = reverse_cells(data)
    if not index:
        return data, b""
    masked = bytearray(data)
    dest = []
    for o in range(4096, len(data), 4096):
        if data[o] != 10:
            continue
        page = data[o : o + 4096]
        for _, pos, _, _, lengths in leaf(page):
            a = pos + lengths[0]
            b = a + lengths[1]
            c = b + lengths[2]
            offset, size = index.pop((page[pos:a], page[a:b], page[b:c]), (0, 0))
            # Only fill preceding pages, so reconstruction cannot depend on
            # future cells or another restored reverse mapping.
            if size == 0 or offset + size > o:
                dest.append(0)
                continue
            masked[offset : offset + size] = bytes(size)
            dest.append(offset)
    if not any(dest):
        return data, b""
    addresses = b"".join(n.to_bytes(3, "little") for n in dest)
    return bytes(masked), addresses


def casing(raw, lower):
    # ASCII only. Leave UTF-8 bytes and all non-Latin characters untouched.
    if raw == lower:
        return b"\x00"
    if raw == lower.upper():
        return b"\x01"
    if raw[:1].lower() + raw[1:] == lower:
        return b"\x02"
    result = bytearray([3])
    for j in range(0, len(raw), 8):
        result.append(sum((a != b) << bit for bit, (a, b) in enumerate(zip(raw[j : j + 8], lower[j : j + 8]))))
    return result


def columns(data, *, fold=True):
    """Encode six strings per SQLite index cell. Keep the original page layout.

    fold=False emits the previous build-time representation for size controls
    only. Never include that stream in a new archive.
    """
    if not data.startswith(b"SQLite format 3\0\x10\0") or len(data) % 4096:
        return
    if fold:
        data, addresses = remove_reverse(data)
    flags, other, deltas = bytearray(), bytearray(), bytearray()
    sizes = [bytearray() for _ in range(6)]
    groups = [bytearray() for _ in range(6)]
    prior_word = b""
    prefixes, letters, trim = bytearray(), bytearray(), bytearray()
    for o in range(0, len(data), 4096):
        page = data[o : o + 4096]
        records = leaf(page)
        n = len(records)
        if not n:
            flags.append(0)
            other += page
            continue
        flags.append(1)
        other += page[:8]
        last = 8 + 2 * n
        for start, _, end, _, _ in sorted(records, key=lambda r: r[0]):
            if start < last:
                return
            other += page[last:start]
            last = end
        other += page[last:]
        prior = 4096
        for start, pos, end, raw, lengths in records:
            deltas += struct.pack("<h", end - prior)
            prior = start
            for i, length in enumerate(lengths):
                text = page[pos : pos + length]
                pos += length
                if i == 0:
                    # A headword shares its initial bytes with the previous one.
                    word = text.lower() if fold else text
                    limit = min(length, len(prior_word), 255)
                    j = 0
                    while j < limit and word[j] == prior_word[j]:
                        j += 1
                    prefixes.append(j)
                    if fold:
                        letters += casing(text, word)
                    groups[i] += word[j:]
                    sizes[i] += varint(length - j) if fold else raw[i]
                    prior_word = word
                elif fold and i == 4:
                    # A lemma often differs only by an inflection. Zero denotes
                    # no lemma; otherwise keep the trim length and exact suffix.
                    if not text:
                        sizes[i].append(0)
                        continue
                    limit = min(length, len(prior_word))
                    j = 0
                    while j < limit and text[j] == prior_word[j]:
                        j += 1
                    trim += varint(len(prior_word) - j)
                    sizes[i] += varint(length - j + 1)
                    groups[i] += text[j:]
                else:
                    sizes[i] += raw[i]
                    groups[i] += text
    if not fold:
        groups[0] = prefixes + groups[0]
    groups[2] = encode_glosses(groups[2])
    parts = [flags, other, deltas, *sizes, *groups]
    if fold:
        parts[12] = encode_glosses(parts[12], minimum=500_000)
        parts.extend((prefixes, letters, trim, addresses[::3], addresses[1::3], addresses[2::3]))
    return struct.pack("<%dI" % len(parts), *map(len, parts)) + b"".join(parts)


def vocabulary(data, previous=b""):
    # Plain SentencePiece token records. Special tokens and trainer metadata
    # remain verbatim. Store score differences as four separate byte streams.
    if len(data) < 4096 or len(data) > 8000000:
        return
    start = end = 0
    prefixes = bytearray()
    scores = bytearray()
    words = bytearray()
    score = 0
    while end + 10 < len(data) and data[end] == 10 and data[end + 1] < 128:
        n = data[end + 3]
        if data[end + 2] != 10 or end + 9 + n > len(data) or data[end + n + 4] != 21:
            return
        if data[end + 1] != 7 + n:
            if prefixes or data[end + 1] != 9 + n:
                return
            end += n + 11
            start = end
            continue
        value = struct.unpack_from("<I", data, end + 5 + n)[0]
        prefixes.append(n)
        words.extend(data[end + 4 : end + 4 + n])
        scores.extend(struct.pack("<I", (value - score) & 0xFFFFFFFF))
        score = value
        end += n + 9
    if not 1000 < len(prefixes) <= 200000 or end + 64 >= len(data):
        return
    # Reference only a previously verified vocabulary in this same extraction.
    shared = 0
    while shared < min(len(previous), len(data) - end) and previous[-1 - shared] == data[-1 - shared]:
        shared += 1
    if shared < 200:
        shared = 0
    return (
        struct.pack("<III", start, len(prefixes), shared)
        + data[:start]
        + prefixes
        + b"".join(scores[i::4] for i in range(4))
        + words
        + data[end : len(data) - shared]
    )


def word_graph(data):
    """Split the fixed-width edges in the Tesseract LSTM word DAWG.

    References are to the first edge of a node. Store a node ordinal in
    place of its edge offset. The next node is implicit. Older nodes are
    shared suffixes, so only their used ordinals need two-byte indices.
    All other bytes of the traineddata file are copied as-is.
    """
    if len(data)<206 or len(data)>16000000 or struct.unpack_from("<I",data)[0]!=24:
        return
    begin,end=struct.unpack_from("<qq",data,4+19*8)
    if not 196<=begin<begin+10<end<=len(data):
        return
    magic,alphabet,n=struct.unpack_from("<HII",data,begin)
    if magic!=42 or not 0<alphabet<65536 or not 0<n<=1000000 or end-begin!=10+8*n:
        return
    bits=alphabet.bit_length()
    mask=(1<<bits)-1
    start=begin+10
    link=array("i",[-1])*n
    labels=bytearray(n*(1+(bits>8)))
    tags=bytearray(n)
    dest=array("I")
    mark=1
    count=0
    for i,(edge,) in enumerate(struct.iter_unpack("<Q",memoryview(data)[start:end])):
        if mark:
            link[i]=count
            count+=1
        char=edge & mask
        flags=(edge>>bits)&7
        child=edge>>(bits+3)
        if char>=alphabet or flags&2 or child>=n or (not child and not flags&4):
            return
        mark=flags&1
        labels[i]=char&255
        if bits>8:
            labels[i+n]=char>>8
        tags[i]=mark | ((flags&4)>>1)
        dest.append(child)
    if not mark:
        return

    seen=bytearray(count)
    here=0
    for i,child in enumerate(dest):
        if not child:
            tags[i]&=1
        else:
            node=link[child]
            if node<0:
                return
            if node==here+1:
                tags[i]+=2
            elif node<=here:
                tags[i]+=6
                seen[node]=1
            else:
                tags[i]+=10
        here+=tags[i]&1
    if sum(seen)>65536:
        return
    past={index:i for i,index in enumerate(j for j,t in enumerate(seen) if t)}
    old=array("H")
    new=array("I")
    here=0
    for tag,child in zip(tags,dest):
        if tag>=10:
            new.append(link[child]-here)
        elif tag>=6:
            old.append(past[link[child]])
        here+=tag&1
    if sys.byteorder!="little":
        old.byteswap()
        new.byteswap()
    a,b=old.tobytes(),new.tobytes()
    return b"".join((struct.pack("<I",start),data[:start],tags,seen,labels,
                     a[::2],a[1::2],b[::4],b[1::4],b[2::4],data[end:]))
