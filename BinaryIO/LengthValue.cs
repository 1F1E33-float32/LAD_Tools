using System.Buffers.Binary;

namespace BinaryIO;

public static class LengthValue
{
    public static uint ReadUInt32At(ReadOnlySpan<byte> data, int offset)
    {
        var payload = ReadPayloadAt(data, offset);
        if (payload.Length != 4)
        {
            throw new InvalidDataException($"Expected uint32 payload length 4 at offset {offset}, got {payload.Length}.");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(payload);
    }

    public static ReadOnlySpan<byte> ReadPayloadAt(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset + 4 > data.Length)
        {
            throw new InvalidDataException($"Offset out of range: {offset}.");
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
        if (length < 0 || offset + 4 + length > data.Length)
        {
            throw new InvalidDataException($"Invalid payload length {length} at offset {offset}.");
        }

        return data.Slice(offset + 4, length);
    }
}