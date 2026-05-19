namespace XPackage.Models;

public sealed record MLuaChunk(
    MLuaChunkHeader Header,
    MLuaPrototype Main);

public sealed record MLuaChunkHeader(
    byte[] Signature,
    byte Version,
    byte Format,
    byte[] LuacData,
    byte CIntSize,
    byte InstructionSize,
    byte LuaIntegerSize,
    byte LuaNumberSize,
    byte[] LuacInt,
    byte[] LuacNum,
    byte MainUpValueCount);

public sealed record MLuaConstant(
    byte Tag,
    object? Value);

public sealed record MLuaLocalVariable(
    byte[]? Name,
    uint StartPc,
    uint EndPc);

public sealed record MLuaPrototype(
    byte[]? Source,
    uint LineDefined,
    uint LastLineDefined,
    byte NumParams,
    byte IsVarArg,
    byte MaxStackSize,
    IReadOnlyList<uint> Code,
    IReadOnlyList<MLuaConstant> Constants,
    IReadOnlyList<(byte InStack, byte Index)> UpValues,
    IReadOnlyList<MLuaPrototype> Prototypes,
    IReadOnlyList<uint> LineInfo,
    IReadOnlyList<MLuaLocalVariable> LocalVariables,
    IReadOnlyList<byte[]?> UpValueNames);