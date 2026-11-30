namespace InMemoryAws.S3;

/// <summary>
/// The xxHash digests S3 accepts as checksums (<c>XXHASH64</c>, <c>XXHASH3</c>, <c>XXHASH128</c>):
/// XXH64, XXH3-64 and XXH3-128, all with seed 0 and the default secret, written out here because the
/// library takes no dependencies. Each digest is its canonical (big-endian) bytes, as S3 sends them.
/// </summary>
internal static class S3XxHash
{
    private const ulong Prime64_1 = 0x9E3779B185EBCA87UL;
    private const ulong Prime64_2 = 0xC2B2AE3D27D4EB4FUL;
    private const ulong Prime64_3 = 0x165667B19E3779F9UL;
    private const ulong Prime64_4 = 0x85EBCA77C2B2AE63UL;
    private const ulong Prime64_5 = 0x27D4EB2F165667C5UL;
    private const uint Prime32_1 = 0x9E3779B1U;
    private const uint Prime32_2 = 0x85EBCA77U;
    private const uint Prime32_3 = 0xC2B2AE3DU;
    private const ulong PrimeMx1 = 0x165667919E3779F9UL;
    private const ulong PrimeMx2 = 0x9FB21C651E98DF25UL;

    private const int StripeLength = 64;
    private const int SecretConsumeRate = 8;
    private const int SecretSizeMin = 136;
    private const int MidSizeStartOffset = 3;
    private const int MidSizeLastOffset = 17;
    private const int SecretLastAccStart = 7;
    private const int SecretMergeAccsStart = 11;

    /// <summary>XXH3's default secret.</summary>
    private static readonly byte[] Secret =
    [
        0xb8, 0xfe, 0x6c, 0x39, 0x23, 0xa4, 0x4b, 0xbe, 0x7c, 0x01, 0x81, 0x2c, 0xf7, 0x21, 0xad, 0x1c,
        0xde, 0xd4, 0x6d, 0xe9, 0x83, 0x90, 0x97, 0xdb, 0x72, 0x40, 0xa4, 0xa4, 0xb7, 0xb3, 0x67, 0x1f,
        0xcb, 0x79, 0xe6, 0x4e, 0xcc, 0xc0, 0xe5, 0x78, 0x82, 0x5a, 0xd0, 0x7d, 0xcc, 0xff, 0x72, 0x21,
        0xb8, 0x08, 0x46, 0x74, 0xf7, 0x43, 0x24, 0x8e, 0xe0, 0x35, 0x90, 0xe6, 0x81, 0x3a, 0x26, 0x4c,
        0x3c, 0x28, 0x52, 0xbb, 0x91, 0xc3, 0x00, 0xcb, 0x88, 0xd0, 0x65, 0x8b, 0x1b, 0x53, 0x2e, 0xa3,
        0x71, 0x64, 0x48, 0x97, 0xa2, 0x0d, 0xf9, 0x4e, 0x38, 0x19, 0xef, 0x46, 0xa9, 0xde, 0xac, 0xd8,
        0xa8, 0xfa, 0x76, 0x3f, 0xe3, 0x9c, 0x34, 0x3f, 0xf9, 0xdc, 0xbb, 0xc7, 0xc7, 0x0b, 0x4f, 0x1d,
        0x8a, 0x51, 0xe0, 0x4b, 0xcd, 0xb4, 0x59, 0x31, 0xc8, 0x9f, 0x7e, 0xc9, 0xd9, 0x78, 0x73, 0x64,
        0xea, 0xc5, 0xac, 0x83, 0x34, 0xd3, 0xeb, 0xc3, 0xc5, 0x81, 0xa0, 0xff, 0xfa, 0x13, 0x63, 0xeb,
        0x17, 0x0d, 0xdd, 0x51, 0xb7, 0xf0, 0xda, 0x49, 0xd3, 0x16, 0x55, 0x26, 0x29, 0xd4, 0x68, 0x9e,
        0x2b, 0x16, 0xbe, 0x58, 0x7d, 0x47, 0xa1, 0xfc, 0x8f, 0xf8, 0xb8, 0xd1, 0x7a, 0xd0, 0x31, 0xce,
        0x45, 0xcb, 0x3a, 0x8f, 0x95, 0x16, 0x04, 0x28, 0xaf, 0xd7, 0xfb, 0xca, 0xbb, 0x4b, 0x40, 0x7e,
    ];

    /// <summary>XXH64 of <paramref name="data"/>, as 8 big-endian bytes.</summary>
    public static byte[] Xxh64(ReadOnlySpan<byte> data) => BigEndian(Xxh64Value(data));

    /// <summary>XXH3-64 of <paramref name="data"/>, as 8 big-endian bytes.</summary>
    public static byte[] Xxh3(ReadOnlySpan<byte> data) => BigEndian(Xxh3Value(data));

    /// <summary>XXH3-128 of <paramref name="data"/>: its high then low half, each big-endian.</summary>
    public static byte[] Xxh128(ReadOnlySpan<byte> data)
    {
        var (low, high) = Xxh128Value(data);
        var bytes = new byte[16];
        BigEndian(high).CopyTo(bytes, 0);
        BigEndian(low).CopyTo(bytes, 8);
        return bytes;
    }

    private static ulong Xxh64Value(ReadOnlySpan<byte> data)
    {
        var length = data.Length;
        var offset = 0;
        ulong hash;
        if (length >= 32)
        {
            var v1 = unchecked(Prime64_1 + Prime64_2);
            var v2 = Prime64_2;
            var v3 = 0UL;
            var v4 = unchecked(0UL - Prime64_1);
            while (offset + 32 <= length)
            {
                v1 = Round(v1, Read64(data, offset));
                v2 = Round(v2, Read64(data, offset + 8));
                v3 = Round(v3, Read64(data, offset + 16));
                v4 = Round(v4, Read64(data, offset + 24));
                offset += 32;
            }

            hash = unchecked(RotateLeft(v1, 1) + RotateLeft(v2, 7) + RotateLeft(v3, 12) + RotateLeft(v4, 18));
            hash = MergeRound(hash, v1);
            hash = MergeRound(hash, v2);
            hash = MergeRound(hash, v3);
            hash = MergeRound(hash, v4);
        }
        else
        {
            hash = Prime64_5;
        }

        unchecked
        {
            hash += (ulong)length;
            while (offset + 8 <= length)
            {
                hash ^= Round(0, Read64(data, offset));
                hash = (RotateLeft(hash, 27) * Prime64_1) + Prime64_4;
                offset += 8;
            }

            if (offset + 4 <= length)
            {
                hash ^= Read32(data, offset) * Prime64_1;
                hash = (RotateLeft(hash, 23) * Prime64_2) + Prime64_3;
                offset += 4;
            }

            while (offset < length)
            {
                hash ^= data[offset] * Prime64_5;
                hash = RotateLeft(hash, 11) * Prime64_1;
                offset++;
            }
        }

        return Xxh64Avalanche(hash);
    }

    private static ulong Round(ulong accumulator, ulong input)
    {
        unchecked
        {
            accumulator += input * Prime64_2;
            return RotateLeft(accumulator, 31) * Prime64_1;
        }
    }

    private static ulong MergeRound(ulong accumulator, ulong value) =>
        unchecked(((accumulator ^ Round(0, value)) * Prime64_1) + Prime64_4);

    private static ulong Xxh3Value(ReadOnlySpan<byte> data)
    {
        var length = data.Length;
        var secret = Secret.AsSpan();
        unchecked
        {
            if (length == 0)
            {
                return Xxh64Avalanche(Read64(secret, 56) ^ Read64(secret, 64));
            }

            if (length <= 3)
            {
                var combined = ((uint)data[0] << 16) | ((uint)data[length >> 1] << 24) | data[length - 1] | ((uint)length << 8);
                var bitflip = (ulong)(Read32(secret, 0) ^ Read32(secret, 4));
                return Xxh64Avalanche(combined ^ bitflip);
            }

            if (length <= 8)
            {
                var input1 = Read32(data, 0);
                var input2 = Read32(data, length - 4);
                var bitflip = Read64(secret, 8) ^ Read64(secret, 16);
                var keyed = (input2 + ((ulong)input1 << 32)) ^ bitflip;
                return RrMxMx(keyed, (ulong)length);
            }

            if (length <= 16)
            {
                var bitflip1 = Read64(secret, 24) ^ Read64(secret, 32);
                var bitflip2 = Read64(secret, 40) ^ Read64(secret, 48);
                var inputLow = Read64(data, 0) ^ bitflip1;
                var inputHigh = Read64(data, length - 8) ^ bitflip2;
                var accumulator = (ulong)length + Swap64(inputLow) + inputHigh + MulFold64(inputLow, inputHigh);
                return Xxh3Avalanche(accumulator);
            }

            if (length <= 128)
            {
                var accumulator = (ulong)length * Prime64_1;
                if (length > 32)
                {
                    if (length > 64)
                    {
                        if (length > 96)
                        {
                            accumulator += Mix16(data, 48, secret, 96);
                            accumulator += Mix16(data, length - 64, secret, 112);
                        }

                        accumulator += Mix16(data, 32, secret, 64);
                        accumulator += Mix16(data, length - 48, secret, 80);
                    }

                    accumulator += Mix16(data, 16, secret, 32);
                    accumulator += Mix16(data, length - 32, secret, 48);
                }

                accumulator += Mix16(data, 0, secret, 0);
                accumulator += Mix16(data, length - 16, secret, 16);
                return Xxh3Avalanche(accumulator);
            }

            if (length <= 240)
            {
                var accumulator = (ulong)length * Prime64_1;
                var rounds = length / 16;
                for (var i = 0; i < 8; i++)
                {
                    accumulator += Mix16(data, 16 * i, secret, 16 * i);
                }

                accumulator = Xxh3Avalanche(accumulator);
                for (var i = 8; i < rounds; i++)
                {
                    accumulator += Mix16(data, 16 * i, secret, (16 * (i - 8)) + MidSizeStartOffset);
                }

                accumulator += Mix16(data, length - 16, secret, SecretSizeMin - MidSizeLastOffset);
                return Xxh3Avalanche(accumulator);
            }

            var accumulators = LongAccumulate(data, secret);
            return MergeAccumulators(accumulators, secret, SecretMergeAccsStart, (ulong)length * Prime64_1);
        }
    }

    private static (ulong Low, ulong High) Xxh128Value(ReadOnlySpan<byte> data)
    {
        var length = data.Length;
        var secret = Secret.AsSpan();
        unchecked
        {
            if (length == 0)
            {
                return (Xxh64Avalanche(Read64(secret, 64) ^ Read64(secret, 72)), Xxh64Avalanche(Read64(secret, 80) ^ Read64(secret, 88)));
            }

            if (length <= 3)
            {
                var combinedLow = ((uint)data[0] << 16) | ((uint)data[length >> 1] << 24) | data[length - 1] | ((uint)length << 8);
                var combinedHigh = RotateLeft32(Swap32(combinedLow), 13);
                var bitflipLow = (ulong)(Read32(secret, 0) ^ Read32(secret, 4));
                var bitflipHigh = (ulong)(Read32(secret, 8) ^ Read32(secret, 12));
                return (Xxh64Avalanche(combinedLow ^ bitflipLow), Xxh64Avalanche(combinedHigh ^ bitflipHigh));
            }

            if (length <= 8)
            {
                var inputLow = Read32(data, 0);
                var inputHigh = Read32(data, length - 4);
                var input64 = inputLow + ((ulong)inputHigh << 32);
                var bitflip = Read64(secret, 16) ^ Read64(secret, 24);
                var keyed = input64 ^ bitflip;
                var (low, high) = Multiply(keyed, Prime64_1 + ((ulong)length << 2));
                high += low << 1;
                low ^= high >> 3;
                low ^= low >> 35;
                low *= PrimeMx2;
                low ^= low >> 28;
                high = Xxh3Avalanche(high);
                return (low, high);
            }

            if (length <= 16)
            {
                var bitflipLow = Read64(secret, 32) ^ Read64(secret, 40);
                var bitflipHigh = Read64(secret, 48) ^ Read64(secret, 56);
                var inputLow = Read64(data, 0);
                var inputHigh = Read64(data, length - 8);
                var (low, high) = Multiply(inputLow ^ inputHigh ^ bitflipLow, Prime64_1);
                low += (ulong)(length - 1) << 54;
                inputHigh ^= bitflipHigh;
                high += inputHigh + ((ulong)(uint)inputHigh * (Prime32_2 - 1UL));
                low ^= Swap64(high);
                var (resultLow, resultHigh) = Multiply(low, Prime64_2);
                resultHigh += high * Prime64_2;
                return (Xxh3Avalanche(resultLow), Xxh3Avalanche(resultHigh));
            }

            if (length <= 128)
            {
                ulong low = (ulong)length * Prime64_1, high = 0;
                if (length > 32)
                {
                    if (length > 64)
                    {
                        if (length > 96)
                        {
                            Mix32(ref low, ref high, data, 48, length - 64, secret, 96, 0);
                        }

                        Mix32(ref low, ref high, data, 32, length - 48, secret, 64, 0);
                    }

                    Mix32(ref low, ref high, data, 16, length - 32, secret, 32, 0);
                }

                Mix32(ref low, ref high, data, 0, length - 16, secret, 0, 0);
                return Finish128(low, high, length);
            }

            if (length <= 240)
            {
                ulong low = (ulong)length * Prime64_1, high = 0;
                var rounds = length / 32;
                for (var i = 0; i < 4; i++)
                {
                    Mix32(ref low, ref high, data, 32 * i, (32 * i) + 16, secret, 32 * i, 0);
                }

                low = Xxh3Avalanche(low);
                high = Xxh3Avalanche(high);
                for (var i = 4; i < rounds; i++)
                {
                    Mix32(ref low, ref high, data, 32 * i, (32 * i) + 16, secret, MidSizeStartOffset + (32 * (i - 4)), 0);
                }

                Mix32(ref low, ref high, data, length - 16, length - 32, secret, SecretSizeMin - MidSizeLastOffset - 16, 0);
                return Finish128(low, high, length);
            }

            var accumulators = LongAccumulate(data, secret);
            return (
                MergeAccumulators(accumulators, secret, SecretMergeAccsStart, (ulong)length * Prime64_1),
                MergeAccumulators(accumulators, secret, secret.Length - StripeLength - SecretMergeAccsStart, ~((ulong)length * Prime64_2)));
        }
    }

    private static (ulong Low, ulong High) Finish128(ulong low, ulong high, int length)
    {
        unchecked
        {
            var resultLow = low + high;
            var resultHigh = (low * Prime64_1) + (high * Prime64_4) + ((ulong)length * Prime64_2);
            return (Xxh3Avalanche(resultLow), 0UL - Xxh3Avalanche(resultHigh));
        }
    }

    private static void Mix32(ref ulong low, ref ulong high, ReadOnlySpan<byte> data, int first, int second, ReadOnlySpan<byte> secret, int secretOffset, ulong seed)
    {
        unchecked
        {
            low += Mix16(data, first, secret, secretOffset, seed);
            low ^= Read64(data, second) + Read64(data, second + 8);
            high += Mix16(data, second, secret, secretOffset + 16, seed);
            high ^= Read64(data, first) + Read64(data, first + 8);
        }
    }

    private static ulong Mix16(ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> secret, int secretOffset, ulong seed = 0) =>
        unchecked(MulFold64(
            Read64(data, offset) ^ (Read64(secret, secretOffset) + seed),
            Read64(data, offset + 8) ^ (Read64(secret, secretOffset + 8) - seed)));

    /// <summary>The stripes-and-blocks loop of inputs over 240 bytes: the eight accumulators.</summary>
    private static ulong[] LongAccumulate(ReadOnlySpan<byte> data, ReadOnlySpan<byte> secret)
    {
        ulong[] accumulators = [Prime32_3, Prime64_1, Prime64_2, Prime64_3, Prime64_4, Prime32_2, Prime64_5, Prime32_1];
        var stripesPerBlock = (secret.Length - StripeLength) / SecretConsumeRate;
        var blockLength = StripeLength * stripesPerBlock;
        var blocks = (data.Length - 1) / blockLength;
        for (var n = 0; n < blocks; n++)
        {
            Accumulate(accumulators, data, n * blockLength, secret, stripesPerBlock);
            Scramble(accumulators, secret, secret.Length - StripeLength);
        }

        var stripes = (data.Length - 1 - (blockLength * blocks)) / StripeLength;
        Accumulate(accumulators, data, blocks * blockLength, secret, stripes);
        Accumulate512(accumulators, data, data.Length - StripeLength, secret, secret.Length - StripeLength - SecretLastAccStart);
        return accumulators;
    }

    private static void Accumulate(ulong[] accumulators, ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> secret, int stripes)
    {
        for (var n = 0; n < stripes; n++)
        {
            Accumulate512(accumulators, data, offset + (n * StripeLength), secret, n * SecretConsumeRate);
        }
    }

    private static void Accumulate512(ulong[] accumulators, ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> secret, int secretOffset)
    {
        unchecked
        {
            for (var i = 0; i < 8; i++)
            {
                var value = Read64(data, offset + (8 * i));
                var key = value ^ Read64(secret, secretOffset + (8 * i));
                accumulators[i ^ 1] += value;
                accumulators[i] += (key & 0xFFFFFFFFUL) * (key >> 32);
            }
        }
    }

    private static void Scramble(ulong[] accumulators, ReadOnlySpan<byte> secret, int secretOffset)
    {
        unchecked
        {
            for (var i = 0; i < 8; i++)
            {
                var accumulator = accumulators[i];
                accumulator ^= accumulator >> 47;
                accumulator ^= Read64(secret, secretOffset + (8 * i));
                accumulators[i] = accumulator * Prime32_1;
            }
        }
    }

    private static ulong MergeAccumulators(ulong[] accumulators, ReadOnlySpan<byte> secret, int secretOffset, ulong start)
    {
        unchecked
        {
            var result = start;
            for (var i = 0; i < 4; i++)
            {
                result += MulFold64(
                    accumulators[2 * i] ^ Read64(secret, secretOffset + (16 * i)),
                    accumulators[(2 * i) + 1] ^ Read64(secret, secretOffset + (16 * i) + 8));
            }

            return Xxh3Avalanche(result);
        }
    }

    private static ulong Xxh64Avalanche(ulong hash)
    {
        unchecked
        {
            hash ^= hash >> 33;
            hash *= Prime64_2;
            hash ^= hash >> 29;
            hash *= Prime64_3;
            return hash ^ (hash >> 32);
        }
    }

    private static ulong Xxh3Avalanche(ulong hash)
    {
        unchecked
        {
            hash ^= hash >> 37;
            hash *= PrimeMx1;
            return hash ^ (hash >> 32);
        }
    }

    private static ulong RrMxMx(ulong hash, ulong length)
    {
        unchecked
        {
            hash ^= RotateLeft(hash, 49) ^ RotateLeft(hash, 24);
            hash *= PrimeMx2;
            hash ^= (hash >> 35) + length;
            hash *= PrimeMx2;
            return hash ^ (hash >> 28);
        }
    }

    private static ulong MulFold64(ulong a, ulong b)
    {
        var (low, high) = Multiply(a, b);
        return low ^ high;
    }

    /// <summary>The full 128-bit product of two 64-bit values.</summary>
    private static (ulong Low, ulong High) Multiply(ulong a, ulong b)
    {
        unchecked
        {
            var aLow = a & 0xFFFFFFFFUL;
            var aHigh = a >> 32;
            var bLow = b & 0xFFFFFFFFUL;
            var bHigh = b >> 32;
            var lowLow = aLow * bLow;
            var highLow = aHigh * bLow;
            var lowHigh = aLow * bHigh;
            var highHigh = aHigh * bHigh;
            var cross = (lowLow >> 32) + (highLow & 0xFFFFFFFFUL) + lowHigh;
            var high = (highLow >> 32) + (cross >> 32) + highHigh;
            var low = (cross << 32) | (lowLow & 0xFFFFFFFFUL);
            return (low, high);
        }
    }

    private static ulong RotateLeft(ulong value, int bits) => (value << bits) | (value >> (64 - bits));

    private static uint RotateLeft32(uint value, int bits) => (value << bits) | (value >> (32 - bits));

    private static uint Swap32(uint value) =>
        ((value & 0xFF) << 24) | ((value & 0xFF00) << 8) | ((value >> 8) & 0xFF00) | (value >> 24);

    private static ulong Swap64(ulong value) => ((ulong)Swap32((uint)value) << 32) | Swap32((uint)(value >> 32));

    private static ulong Read64(ReadOnlySpan<byte> data, int offset) =>
        Read32(data, offset) | ((ulong)Read32(data, offset + 4) << 32);

    private static uint Read32(ReadOnlySpan<byte> data, int offset) =>
        data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);

    private static byte[] BigEndian(ulong value)
    {
        var bytes = new byte[8];
        for (var i = 0; i < 8; i++)
        {
            bytes[i] = (byte)(value >> (56 - (8 * i)));
        }

        return bytes;
    }
}
