using System.Buffers.Binary;
using System.Text;

namespace BinaryIO;

public sealed class BinaryDataReader
{
    private readonly ReadOnlyMemory<byte> _data;

    public BinaryDataReader(byte[] data)
    {
        _data = data;
    }

    public int Position { get; private set; }

    public int Length => _data.Length;

    public bool EndOfData => Position >= Length;

    public byte ReadByte()
    {
        EnsureAvailable(1);
        return _data.Span[Position++];
    }

    public byte[] ReadBytes(int count)
    {
        EnsureAvailable(count);
        var value = _data.Slice(Position, count).ToArray();
        Position += count;
        return value;
    }

    public int ReadInt32()
    {
        EnsureAvailable(4);
        var value = BinaryPrimitives.ReadInt32LittleEndian(_data.Span.Slice(Position, 4));
        Position += 4;
        return value;
    }

    public uint ReadUInt32()
    {
        EnsureAvailable(4);
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_data.Span.Slice(Position, 4));
        Position += 4;
        return value;
    }

    public long ReadInt64()
    {
        EnsureAvailable(8);
        var value = BinaryPrimitives.ReadInt64LittleEndian(_data.Span.Slice(Position, 8));
        Position += 8;
        return value;
    }

    public double ReadDouble()
    {
        return BitConverter.Int64BitsToDouble(ReadInt64());
    }

    public byte[] ReadLengthPayload()
    {
        var length = ReadInt32();
        if (length < 0)
        {
            throw new InvalidDataException($"Negative payload length {length} at offset {Position - 4}.");
        }

        return ReadBytes(length);
    }

    public uint ReadLengthUInt32()
    {
        var payload = ReadLengthPayload();
        if (payload.Length != 4)
        {
            throw new InvalidDataException($"Expected uint32 payload length 4, got {payload.Length}.");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(payload);
    }

    public int ReadLengthInt32()
    {
        var payload = ReadLengthPayload();
        if (payload.Length != 4)
        {
            throw new InvalidDataException($"Expected int32 payload length 4, got {payload.Length}.");
        }

        return BinaryPrimitives.ReadInt32LittleEndian(payload);
    }

    public string ReadLengthString()
    {
        return Encoding.UTF8.GetString(ReadLengthPayload());
    }

    private void EnsureAvailable(int count)
    {
        if (count < 0 || Position + count > Length)
        {
            throw new EndOfStreamException($"Read out of range: position={Position}, need={count}, size={Length}.");
        }
    }
}