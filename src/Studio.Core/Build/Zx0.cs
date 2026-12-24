/*
 * ZX0 compression, ported to C# from https://github.com/einar-saukas/ZX0
 *
 * (c) Copyright 2021 by Einar Saukas. All rights reserved.
 *
 * Redistribution and use in source and binary forms, with or without
 * modification, are permitted provided that the following conditions are met:
 *     * Redistributions of source code must retain the above copyright
 *       notice, this list of conditions and the following disclaimer.
 *     * Redistributions in binary form must reproduce the above copyright
 *       notice, this list of conditions and the following disclaimer in the
 *       documentation and/or other materials provided with the distribution.
 *     * The name of its author may not be used to endorse or promote products
 *       derived from this software without specific prior written permission.
 *
 * THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
 * ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
 * WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
 * DISCLAIMED. IN NO EVENT SHALL <COPYRIGHT HOLDER> BE LIABLE FOR ANY
 * DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
 * (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
 * LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
 * ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
 * (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
 * SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
 */
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Studio.Core.Build;

/// <summary>
/// Packed data. It can be unpacked over itself if it is placed to end at least
/// <paramref name="Delta"/> bytes after the unpacked data does.
/// </summary>
public sealed record PackedData(byte[] Bytes, int Delta);

public static class Zx0
{
    /// <summary>How far back copies may reach. The full 32,640 is much slower and saves under 1% here.</summary>
    private const int MostOffset = 2176;
    private const int FirstOffset = 1;
    private const int MostRemembered = 100;
    private static readonly ConcurrentDictionary<string, PackedData> Remembered = new();

    /// <summary>Packs data, or returns the result from last time: most builds change little.</summary>
    public static PackedData Pack(byte[] data)
    {
        if (data.Length == 0) throw new ArgumentException("There is nothing to pack.", nameof(data));
        var key = Convert.ToHexString(SHA256.HashData(data));
        if (Remembered.TryGetValue(key, out var known)) return known;
        var packed = new Writer(data).Write(Optimise(data));
        if (!Unpack(packed.Bytes).AsSpan().SequenceEqual(data)) throw new InvalidOperationException("Packed data did not unpack correctly.");
        if (Remembered.Count >= MostRemembered) Remembered.Clear();
        return Remembered[key] = packed;
    }

    public static byte[] Unpack(byte[] packed)
    {
        var (at, mask, bits, last) = (0, 0, 0, FirstOffset);
        var output = new List<byte>();
        var backtrack = false;
        int Byte() => at < packed.Length ? packed[at++] : throw new InvalidDataException("The packed data is cut short.");
        int Bit()
        {
            if (backtrack) { backtrack = false; return packed[at - 1] & 1; }
            if ((mask >>= 1) == 0) (mask, bits) = (128, Byte());
            return (bits & mask) != 0 ? 1 : 0;
        }
        int Gamma(bool inverted)
        {
            var value = 1;
            while (Bit() == 0) value = value << 1 | Bit() ^ (inverted ? 1 : 0);
            return value;
        }
        void Copy(int length)
        {
            if (last > output.Count) throw new InvalidDataException("The packed data is damaged.");
            for (; length > 0; length--) output.Add(output[^last]);
        }
        while (true)
        {
            for (var n = Gamma(false); n > 0; n--) output.Add((byte)Byte());
            if (Bit() == 0)
            {
                Copy(Gamma(false));
                if (Bit() == 0) continue;
            }
            do
            {
                var high = Gamma(true);
                if (high == 256) return [.. output];
                last = high * 128 - (Byte() >> 1);
                backtrack = true;
                Copy(Gamma(false) + 1);
            } while (Bit() == 1);
        }
    }

    private sealed class Node
    {
        public Node? Chain, NextFree;
        public int Bits, Index, Offset, References;
    }

    /// <summary>Nodes are counted and used again, because most turn out not to be part of the best answer.</summary>
    private sealed class Pool
    {
        private Node? _free;

        public Node Take(int bits, int index, int offset, Node? chain)
        {
            Node node;
            if (_free is null) node = new Node();
            else
            {
                node = _free;
                _free = node.NextFree;
                if (node.Chain is { } old && --old.References == 0) (old.NextFree, _free) = (_free, old);
            }
            (node.Bits, node.Index, node.Offset, node.Chain, node.References) = (bits, index, offset, chain, 0);
            if (chain is not null) chain.References++;
            return node;
        }

        public void Set(ref Node? place, Node node)
        {
            node.References++;
            if (place is not null && --place.References == 0) (place.NextFree, _free) = (_free, place);
            place = node;
        }
    }

    private static int GammaBits(int value) => 1 + 2 * System.Numerics.BitOperations.Log2((uint)value);

    private static Node Optimise(byte[] data)
    {
        static int Furthest(int index) => Math.Clamp(index, FirstOffset, MostOffset);
        var size = Furthest(data.Length - 1) + 1;
        var (literal, match, matchLength) = (new Node?[size], new Node?[size], new int[size]);
        var (best, bestLength) = (new Node?[data.Length], new int[Math.Max(3, data.Length)]);
        var pool = new Pool();
        bestLength[2] = 2;
        pool.Set(ref match[FirstOffset], pool.Take(-1, -1, FirstOffset, null));
        for (var index = 0; index < data.Length; index++)
        {
            var known = 2;
            var most = Furthest(index);
            for (var offset = 1; offset <= most; offset++)
            {
                if (index != 0 && index >= offset && data[index] == data[index - offset])
                {
                    if (literal[offset] is { } from)            // copy from the last offset
                    {
                        var bits = from.Bits + 1 + GammaBits(index - from.Index);
                        pool.Set(ref match[offset], pool.Take(bits, index, offset, from));
                        if (best[index] is null || best[index]!.Bits > bits) pool.Set(ref best[index], match[offset]!);
                    }
                    if (++matchLength[offset] > 1)              // copy from a new offset
                    {
                        if (known < matchLength[offset])
                        {
                            var bits = best[index - bestLength[known]]!.Bits + GammaBits(bestLength[known] - 1);
                            do
                            {
                                known++;
                                var other = best[index - known]!.Bits + GammaBits(known - 1);
                                if (other <= bits) (bestLength[known], bits) = (known, other);
                                else bestLength[known] = bestLength[known - 1];
                            } while (known < matchLength[offset]);
                        }
                        var length = bestLength[matchLength[offset]];
                        var before = best[index - length]!;
                        var total = before.Bits + 8 + GammaBits((offset - 1) / 128 + 1) + GammaBits(length - 1);
                        if (match[offset] is not { } last || last.Index != index || last.Bits > total)
                        {
                            pool.Set(ref match[offset], pool.Take(total, index, offset, before));
                            if (best[index] is null || best[index]!.Bits > total) pool.Set(ref best[index], match[offset]!);
                        }
                    }
                }
                else
                {
                    matchLength[offset] = 0;
                    if (match[offset] is not { } from) continue;
                    var length = index - from.Index;
                    var bits = from.Bits + 1 + GammaBits(length) + length * 8;
                    pool.Set(ref literal[offset], pool.Take(bits, index, 0, from));
                    if (best[index] is null || best[index]!.Bits > bits) pool.Set(ref best[index], literal[offset]!);
                }
            }
        }
        return best[^1]!;
    }

    private sealed class Writer(byte[] data)
    {
        private readonly List<byte> _output = [];
        private int _bitAt, _mask, _ahead, _delta;
        private bool _backtrack = true;

        private void Byte(int value)
        {
            _output.Add((byte)value);
            _ahead--;
        }

        private void Read(int count)
        {
            _ahead += count;
            _delta = Math.Max(_delta, _ahead);
        }

        private void Bit(bool set)
        {
            if (_backtrack)
            {
                if (set) _output[^1] |= 1;
                _backtrack = false;
                return;
            }
            if (_mask == 0)
            {
                (_mask, _bitAt) = (128, _output.Count);
                Byte(0);
            }
            if (set) _output[_bitAt] |= (byte)_mask;
            _mask >>= 1;
        }

        private void Gamma(int value, bool inverted = false)
        {
            for (var i = 1 << System.Numerics.BitOperations.Log2((uint)value) >> 1; i > 0; i >>= 1)
            {
                Bit(false);
                Bit((value & i) != 0 != inverted);
            }
            Bit(true);
        }

        public PackedData Write(Node end)
        {
            var steps = new List<Node>();
            for (var node = end; node.Chain is not null; node = node.Chain) steps.Add(node);
            steps.Reverse();
            var size = (end.Bits + 25) / 8;
            var (at, last) = (0, FirstOffset);
            _ahead = size - data.Length;
            foreach (var step in steps)
            {
                var length = step.Index + 1 - at;
                if (step.Offset == 0)
                {
                    Bit(false);
                    Gamma(length);
                    for (var i = 0; i < length; i++)
                    {
                        Byte(data[at + i]);
                        Read(1);
                    }
                }
                else if (step.Offset == last)
                {
                    Bit(false);
                    Gamma(length);
                    Read(length);
                }
                else
                {
                    Bit(true);
                    Gamma((step.Offset - 1) / 128 + 1, inverted: true);
                    Byte(127 - (step.Offset - 1) % 128 << 1);
                    _backtrack = true;
                    Gamma(length - 1);
                    Read(length);
                    last = step.Offset;
                }
                at += length;
            }
            Bit(true);
            Gamma(256, inverted: true);
            return new PackedData([.. _output], _delta);
        }
    }
}
