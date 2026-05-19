using BinaryIO;
using XPackage.Models;

namespace XPackage;

public sealed class LuaChunkConverter
{
    private readonly LuaChunkParser _parser = new();
    private readonly LuaChunkWriter _writer = new();

    public byte[] ConvertUnityToStandard53(ReadOnlySpan<byte> data)
    {
        var chunk = _parser.ParseUnity(data);
        return _writer.WriteStandard53(chunk);
    }

    public void ConvertUnityToStandard53(string inputPath, string outputPath)
    {
        var standard = ConvertUnityToStandard53(File.ReadAllBytes(inputPath));
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(outputPath, standard);
    }
}

public sealed class LuaChunkParser
{
    public MLuaChunk ParseUnity(ReadOnlySpan<byte> data)
    {
        var reader = new BinaryDataReader(data.ToArray());
        var signature = reader.ReadBytes(4);
        if (signature is not [0x1B, (byte)'L', (byte)'u', (byte)'a'])
        {
            throw new InvalidDataException("Input is not a Lua chunk.");
        }

        var version = reader.ReadByte();
        var format = reader.ReadByte();
        var luacData = reader.ReadBytes(6);
        var cIntSize = reader.ReadByte();
        var instructionSize = reader.ReadByte();
        var luaIntegerSize = reader.ReadByte();
        var luaNumberSize = reader.ReadByte();
        var luacInt = reader.ReadBytes(8);
        var luacNum = reader.ReadBytes(8);
        var mainUpValueCount = reader.ReadByte();

        var header = new MLuaChunkHeader(
            signature,
            version,
            format,
            luacData,
            cIntSize,
            instructionSize,
            luaIntegerSize,
            luaNumberSize,
            luacInt,
            luacNum,
            mainUpValueCount);

        var main = ReadUnityPrototype(reader, null);
        if (!reader.EndOfData)
        {
            throw new InvalidDataException($"Lua chunk has trailing data: {reader.Length - reader.Position} bytes.");
        }

        return new MLuaChunk(header, main);
    }

    private static MLuaPrototype ReadUnityPrototype(BinaryDataReader reader, byte[]? parentSource)
    {
        var source = ReadUnityString(reader) ?? parentSource;
        var lineDefined = reader.ReadUInt32();
        var lastLineDefined = reader.ReadUInt32();
        var numParams = reader.ReadByte();
        var isVarArg = reader.ReadByte();
        var maxStackSize = reader.ReadByte();

        var codeCount = reader.ReadUInt32() ^ 0x37U;
        var encryptedCode = reader.ReadBytes(checked((int)codeCount * 4));
        var decryptedCode = XPackageCrypto.XorAlternating(encryptedCode, 0x0C, 0xC4);
        var code = new List<uint>(checked((int)codeCount));
        var codeReader = new BinaryDataReader(decryptedCode);
        while (!codeReader.EndOfData)
        {
            code.Add(LuaOpcodeMapper.UnityToStandard(codeReader.ReadUInt32()));
        }

        var constantCount = reader.ReadUInt32();
        var constants = new List<MLuaConstant>(checked((int)constantCount));
        for (var i = 0; i < constantCount; i++)
        {
            constants.Add(ReadUnityConstant(reader));
        }

        var upValueCount = reader.ReadUInt32();
        var upValues = new List<(byte InStack, byte Index)>(checked((int)upValueCount));
        for (var i = 0; i < upValueCount; i++)
        {
            upValues.Add((reader.ReadByte(), reader.ReadByte()));
        }

        var prototypeCount = reader.ReadUInt32();
        var prototypes = new List<MLuaPrototype>(checked((int)prototypeCount));
        for (var i = 0; i < prototypeCount; i++)
        {
            prototypes.Add(ReadUnityPrototype(reader, source));
        }

        var lineInfoCount = reader.ReadUInt32();
        var lineInfo = new List<uint>(checked((int)lineInfoCount));
        for (var i = 0; i < lineInfoCount; i++)
        {
            lineInfo.Add(reader.ReadUInt32());
        }

        var localVariableCount = reader.ReadUInt32();
        var localVariables = new List<MLuaLocalVariable>(checked((int)localVariableCount));
        for (var i = 0; i < localVariableCount; i++)
        {
            localVariables.Add(new MLuaLocalVariable(
                ReadUnityString(reader),
                reader.ReadUInt32(),
                reader.ReadUInt32()));
        }

        var upValueNameCount = reader.ReadUInt32();
        var upValueNames = new List<byte[]?>(checked((int)upValueNameCount));
        for (var i = 0; i < upValueNameCount; i++)
        {
            upValueNames.Add(ReadUnityString(reader));
        }

        return new MLuaPrototype(
            source,
            lineDefined,
            lastLineDefined,
            numParams,
            isVarArg,
            maxStackSize,
            code,
            constants,
            upValues,
            prototypes,
            lineInfo,
            localVariables,
            upValueNames);
    }

    private static MLuaConstant ReadUnityConstant(BinaryDataReader reader)
    {
        var tag = reader.ReadByte();
        object? value = tag switch
        {
            0 => null,
            1 => reader.ReadByte() != 0,
            3 => reader.ReadDouble(),
            0x13 => reader.ReadInt64(),
            4 or 0x14 => ReadUnityString(reader) ?? Array.Empty<byte>(),
            _ => throw new InvalidDataException($"Unsupported Lua constant tag 0x{tag:X2} at offset {reader.Position}.")
        };

        return new MLuaConstant(tag, value);
    }

    private static byte[]? ReadUnityString(BinaryDataReader reader)
    {
        var firstLengthByte = reader.ReadByte();
        if (firstLengthByte == 0)
        {
            return null;
        }

        var length = firstLengthByte == 0xFF ? reader.ReadUInt32() : firstLengthByte;
        if (length == 0)
        {
            return null;
        }

        var payload = reader.ReadBytes(checked((int)length - 1));
        return XPackageCrypto.XorAlternating(payload, 0xAC, 0xCF);
    }
}

public sealed class LuaChunkWriter
{
    public byte[] WriteStandard53(MLuaChunk chunk)
    {
        var writer = new BinaryDataWriter();
        var header = chunk.Header;

        writer.WriteBytes(header.Signature);
        writer.WriteByte(header.Version);
        writer.WriteByte(0);
        writer.WriteBytes(header.LuacData);
        writer.WriteByte(header.CIntSize);
        writer.WriteByte(8);
        writer.WriteByte(header.InstructionSize);
        writer.WriteByte(header.LuaIntegerSize);
        writer.WriteByte(header.LuaNumberSize);
        writer.WriteBytes(header.LuacInt);
        writer.WriteBytes(header.LuacNum);
        writer.WriteByte(header.MainUpValueCount);
        WritePrototype(writer, chunk.Main);

        return writer.ToArray();
    }

    private static void WritePrototype(BinaryDataWriter writer, MLuaPrototype prototype)
    {
        WriteString(writer, prototype.Source);
        writer.WriteUInt32(prototype.LineDefined);
        writer.WriteUInt32(prototype.LastLineDefined);
        writer.WriteByte(prototype.NumParams);
        writer.WriteByte(prototype.IsVarArg);
        writer.WriteByte(prototype.MaxStackSize);

        writer.WriteUInt32(checked((uint)prototype.Code.Count));
        foreach (var instruction in prototype.Code)
        {
            writer.WriteUInt32(instruction);
        }

        writer.WriteUInt32(checked((uint)prototype.Constants.Count));
        foreach (var constant in prototype.Constants)
        {
            WriteConstant(writer, constant);
        }

        writer.WriteUInt32(checked((uint)prototype.UpValues.Count));
        foreach (var (inStack, index) in prototype.UpValues)
        {
            writer.WriteByte(inStack);
            writer.WriteByte(index);
        }

        writer.WriteUInt32(checked((uint)prototype.Prototypes.Count));
        foreach (var child in prototype.Prototypes)
        {
            WritePrototype(writer, child);
        }

        writer.WriteUInt32(checked((uint)prototype.LineInfo.Count));
        foreach (var line in prototype.LineInfo)
        {
            writer.WriteUInt32(line);
        }

        writer.WriteUInt32(checked((uint)prototype.LocalVariables.Count));
        foreach (var local in prototype.LocalVariables)
        {
            WriteString(writer, local.Name);
            writer.WriteUInt32(local.StartPc);
            writer.WriteUInt32(local.EndPc);
        }

        writer.WriteUInt32(checked((uint)prototype.UpValueNames.Count));
        foreach (var name in prototype.UpValueNames)
        {
            WriteString(writer, name);
        }
    }

    private static void WriteConstant(BinaryDataWriter writer, MLuaConstant constant)
    {
        writer.WriteByte(constant.Tag);
        switch (constant.Tag)
        {
            case 0:
                return;
            case 1:
                writer.WriteByte(constant.Value is true ? (byte)1 : (byte)0);
                return;
            case 3:
                writer.WriteDouble(Convert.ToDouble(constant.Value));
                return;
            case 0x13:
                writer.WriteInt64(Convert.ToInt64(constant.Value));
                return;
            case 4:
            case 0x14:
                WriteString(writer, (byte[])constant.Value!);
                return;
            default:
                throw new InvalidDataException($"Unsupported Lua constant tag 0x{constant.Tag:X2}.");
        }
    }

    private static void WriteString(BinaryDataWriter writer, byte[]? value)
    {
        if (value is null)
        {
            writer.WriteByte(0);
            return;
        }

        var length = checked((ulong)value.Length + 1);
        if (length < 0xFF)
        {
            writer.WriteByte((byte)length);
        }
        else
        {
            writer.WriteByte(0xFF);
            writer.WriteUInt64(length);
        }

        writer.WriteBytes(value);
    }
}

public static class LuaOpcodeMapper
{
    private const int Lua53OpcodeCount = 47;

    private static readonly byte[] UnityToStandardOpcode =
    [
        13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24,
        30, 31, 32, 33, 34, 35, 36, 37, 38,
        25, 26, 27, 28, 29,
        39, 40, 41, 42, 43, 44, 45, 46,
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12
    ];

    public static uint UnityToStandard(uint instruction)
    {
        var opcode = instruction & 0x3FU;
        if (opcode >= Lua53OpcodeCount)
        {
            return instruction;
        }

        return (instruction & ~0x3FU) | UnityToStandardOpcode[opcode];
    }
}