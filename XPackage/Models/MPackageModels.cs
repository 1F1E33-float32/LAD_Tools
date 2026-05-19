namespace XPackage.Models;

public sealed record MHeaderInfo(
    uint Capacity,
    uint ExternalTag,
    string TypeKey,
    int SplitCount,
    uint KeyOffset);

public sealed record MHeaderRow(
    uint KeyHash,
    uint OffsetPointer,
    uint NextRow,
    uint AuxPointer);

public sealed record MNxRecordInfo(
    int Index,
    int Offset,
    int Length,
    string Kind);

public sealed record MNxPayload(
    int Index,
    int Offset,
    byte[] Data,
    string Kind);

public sealed record MHeaderPayloadReference(
    int RowIndex,
    uint KeyHash,
    uint NxOffset);

public sealed record MUInt32IndexedPayload(
    uint Key,
    uint NxOffset,
    byte[] Payload);

public sealed record MExtractAllResult(
    string OutputDirectory,
    int ContainerCount,
    int FileCount,
    int MissingCount,
    int SkippedCount);