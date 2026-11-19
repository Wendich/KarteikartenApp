"""Prueft Monero-Mainnet-Adressen einschliesslich Base58 und Keccak-Pruefsumme."""
ALPHABET = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz"
ROUND_CONSTANTS = (
    0x0000000000000001, 0x0000000000008082, 0x800000000000808A,
    0x8000000080008000, 0x000000000000808B, 0x0000000080000001,
    0x8000000080008081, 0x8000000000008009, 0x000000000000008A,
    0x0000000000000088, 0x0000000080008009, 0x000000008000000A,
    0x000000008000808B, 0x800000000000008B, 0x8000000000008089,
    0x8000000000008003, 0x8000000000008002, 0x8000000000000080,
    0x000000000000800A, 0x800000008000000A, 0x8000000080008081,
    0x8000000000008080, 0x0000000080000001, 0x8000000080008008,
)
ROTATIONS = ((0, 36, 3, 41, 18), (1, 44, 10, 45, 2),
             (62, 6, 43, 15, 61), (28, 55, 25, 21, 56), (27, 20, 39, 8, 14))
MASK = (1 << 64) - 1


def rotate(value, bits):
    return ((value << bits) | (value >> ((64 - bits) % 64))) & MASK


def keccak256(data):
    rate = 136
    padding = rate - len(data) % rate
    data += b"\x81" if padding == 1 else b"\x01" + bytes(padding - 2) + b"\x80"
    state = [0] * 25
    for offset in range(0, len(data), rate):
        block = data[offset:offset + rate]
        for i in range(rate // 8):
            state[i] ^= int.from_bytes(block[i * 8:i * 8 + 8], "little")
        for constant in ROUND_CONSTANTS:
            columns = [state[x] ^ state[x + 5] ^ state[x + 10] ^
                       state[x + 15] ^ state[x + 20] for x in range(5)]
            for x in range(5):
                delta = columns[(x - 1) % 5] ^ rotate(columns[(x + 1) % 5], 1)
                for y in range(5):
                    state[x + 5 * y] ^= delta
            moved = [0] * 25
            for x in range(5):
                for y in range(5):
                    moved[y + 5 * ((2 * x + 3 * y) % 5)] = rotate(state[x + 5 * y], ROTATIONS[x][y])
            for x in range(5):
                for y in range(5):
                    state[x + 5 * y] = (moved[x + 5 * y] ^
                        ((~moved[(x + 1) % 5 + 5 * y]) & moved[(x + 2) % 5 + 5 * y])) & MASK
            state[0] ^= constant
    return b"".join(value.to_bytes(8, "little") for value in state)[:32]


def validate(address):
    if len(address) not in (95, 106) or any(char not in ALPHABET for char in address):
        raise ValueError("Eine oeffentliche Monero-Mainnet-Adresse mit 95 oder 106 Zeichen eingeben.")
    decoded = bytearray()
    sizes = {2: 1, 3: 2, 5: 3, 6: 4, 7: 5, 9: 6, 10: 7, 11: 8}
    for offset in range(0, len(address), 11):
        block = address[offset:offset + 11]
        size = sizes.get(len(block))
        if size is None:
            raise ValueError("Ungueltige Monero-Base58-Blocklaenge.")
        number = 0
        for char in block:
            number = number * 58 + ALPHABET.index(char)
        if number >= 1 << (size * 8):
            raise ValueError("Ungueltiger Monero-Base58-Block.")
        decoded.extend(number.to_bytes(size, "big"))
    expected = {18: 69, 19: 77, 42: 69}
    if expected.get(decoded[0]) != len(decoded):
        raise ValueError("Nur Monero-Mainnet-Empfangsadressen werden unterstuetzt.")
    if keccak256(bytes(decoded[:-4]))[:4] != decoded[-4:]:
        raise ValueError("Monero-Adresspruefsumme stimmt nicht; Adresse bitte erneut kopieren.")
    return address
