namespace Studio.Core.Build;

/// <summary>Bytes that will sit at a known address, so they can hold the addresses of their own parts.</summary>
public sealed class DataBlock(int address)
{
    private readonly List<byte> _bytes = [];

    public int Address => address;
    public int Size => _bytes.Count;
    public int Here => address + _bytes.Count;
    public Dictionary<string, int> Labels { get; } = [];

    public int this[string label] => Labels[label];

    public void Mark(string label) => Labels.Add(label, Here);

    public void Bytes(params IEnumerable<int> values) => _bytes.AddRange(values.Select(v => (byte)v));

    public void Bytes(IEnumerable<byte> values) => _bytes.AddRange(values);

    public void Word(int value) => Bytes(value, value >> 8);

    public void SetWord(int at, int value) => (_bytes[at - address], _bytes[at - address + 1]) = ((byte)value, (byte)(value >> 8));

    /// <summary>The bytes from an address on.</summary>
    public byte[] From(int at, int count) => [.. _bytes.Skip(at - address).Take(count)];

    public byte[] ToArray() => [.. _bytes];
}
