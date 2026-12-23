"""AES, AES-XTS and AES key wrap for the encrypted test images. Written from the standards, encryption only.

Run directly to check it against the published test vectors.
"""
import struct


def _tables():
    p = q = 1
    s = [0] * 256
    while True:
        p = p ^ (p << 1 & 255) ^ (0x1B if p & 128 else 0)
        for n in (1, 2, 4):
            q ^= q << n & 255
        if q & 128:
            q ^= 9
        r = lambda n: (q << n | q >> 8 - n) & 255
        s[p] = q ^ r(1) ^ r(2) ^ r(3) ^ r(4) ^ 0x63
        if p == 1:
            break
    s[0] = 0x63
    return s


S = _tables()
X2 = [(x << 1 ^ (0x11B if x & 128 else 0)) & 255 for x in range(256)]
T0 = [X2[s] << 24 | s << 16 | s << 8 | X2[s] ^ s for s in S]
T1 = [t >> 8 | (t & 255) << 24 for t in T0]
T2 = [t >> 8 | (t & 255) << 24 for t in T1]
T3 = [t >> 8 | (t & 255) << 24 for t in T2]


class Aes:
    def __init__(self, key):
        n = len(key) // 4
        self.rounds = n + 6
        w = list(struct.unpack(f">{n}I", key))
        rcon = 1
        sub = lambda t: S[t >> 24] << 24 | S[t >> 16 & 255] << 16 | S[t >> 8 & 255] << 8 | S[t & 255]
        for i in range(n, 4 * (self.rounds + 1)):
            t = w[-1]
            if i % n == 0:
                t = sub((t << 8 | t >> 24) & 0xFFFFFFFF) ^ rcon << 24
                rcon = X2[rcon]
            elif n > 6 and i % n == 4:
                t = sub(t)
            w.append(w[i - n] ^ t)
        self.w = w

    def block(self, b):
        w = self.w
        a, c, d, e = (x ^ y for x, y in zip(struct.unpack(">4I", b), w))
        for r in range(4, 4 * self.rounds, 4):
            a, c, d, e = (
                T0[a >> 24] ^ T1[c >> 16 & 255] ^ T2[d >> 8 & 255] ^ T3[e & 255] ^ w[r],
                T0[c >> 24] ^ T1[d >> 16 & 255] ^ T2[e >> 8 & 255] ^ T3[a & 255] ^ w[r + 1],
                T0[d >> 24] ^ T1[e >> 16 & 255] ^ T2[a >> 8 & 255] ^ T3[c & 255] ^ w[r + 2],
                T0[e >> 24] ^ T1[a >> 16 & 255] ^ T2[c >> 8 & 255] ^ T3[d & 255] ^ w[r + 3])
        f = lambda p, q, r, s: S[p >> 24] << 24 | S[q >> 16 & 255] << 16 | S[r >> 8 & 255] << 8 | S[s & 255]
        k = w[-4:]
        return struct.pack(">4I", f(a, c, d, e) ^ k[0], f(c, d, e, a) ^ k[1], f(d, e, a, c) ^ k[2], f(e, a, c, d) ^ k[3])


def xts(key, sector, data, unit=512):
    a, b = Aes(key[:16]), Aes(key[16:32])
    out = bytearray()
    for o in range(0, len(data), unit):
        t = int.from_bytes(b.block((sector + o // unit).to_bytes(16, "little")), "little")
        for i in range(o, min(o + unit, len(data)), 16):
            x = a.block((int.from_bytes(data[i:i + 16], "little") ^ t).to_bytes(16, "little"))
            out += (int.from_bytes(x, "little") ^ t).to_bytes(16, "little")
            t = (t << 1 ^ (0x87 if t >> 127 else 0)) & (1 << 128) - 1
    return bytes(out)


def wrap(key, data):
    e, a, n = Aes(key), b"\xA6" * 8, len(data) // 8
    r = [data[i * 8:i * 8 + 8] for i in range(n)]
    for j in range(6):
        for i in range(n):
            x = e.block(a + r[i])
            a = (int.from_bytes(x[:8], "big") ^ n * j + i + 1).to_bytes(8, "big")
            r[i] = x[8:]
    return a + b"".join(r)


if __name__ == "__main__":
    h = bytes.fromhex
    seq = bytes(range(32))
    assert Aes(seq[:16]).block(h("00112233445566778899aabbccddeeff")) == h("69c4e0d86a7b0430d8cdb78070b4c55a")      # FIPS 197
    assert Aes(seq).block(h("00112233445566778899aabbccddeeff")) == h("8ea2b7ca516745bfeafc49904b496089")
    assert xts(bytes(32), 0, bytes(32)) == h("917cf69ebd68b2ec9b9fe9a3eadda692cd43d2f59598ed858c02c2652fbf922e")    # IEEE 1619
    assert xts(b"\x11" * 16 + b"\x22" * 16, 0x3333333333, b"\x44" * 32) == h(
        "c454185e6a16936e39334038acef838bfb186fff7480adc4289382ecd6d394f0")
    assert wrap(seq[:16], h("00112233445566778899aabbccddeeff")) == h("1fa68b0a8112b447aef34bd8fb5a7b829d3e862371d2cfe5")  # RFC 3394
    assert wrap(seq, h("00112233445566778899aabbccddeeff") + seq[:16]) == h(
        "28c9f404c4b810f4cbccb35cfb87f8263f5786e2d80ed326cbc7f0e71a99f43bfb988b9b7a02dd21")
    print("vectors ok")
