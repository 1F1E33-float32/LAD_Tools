using BinaryIO;
using XPackage.Models;

namespace XPackage;

public sealed class ManifestParser
{
    public MManifest Parse(string path, byte xorKey)
    {
        var encrypted = File.ReadAllBytes(path);
        var data = XPackageCrypto.XorCopy(encrypted, xorKey);
        var reader = new BinaryDataReader(data);

        var version = reader.ReadLengthString();
        var encodeBytes = reader.ReadLengthPayload();
        var packageExt = reader.ReadLengthString();
        var packageHeadExt = reader.ReadLengthString();
        var manifestFileId = reader.ReadLengthUInt32();
        var entryCount = reader.ReadLengthInt32();
        if (entryCount < 0)
        {
            throw new InvalidDataException($"Invalid manifest entry count {entryCount}.");
        }

        var entries = new List<MManifestEntry>(entryCount);
        for (var i = 0; i < entryCount; i++)
        {
            entries.Add(new MManifestEntry(
                reader.ReadLengthUInt32(),
                reader.ReadLengthUInt32(),
                reader.ReadLengthUInt32(),
                reader.ReadLengthUInt32()));
        }

        var localeCount = reader.ReadLengthInt32();
        if (localeCount < 0)
        {
            throw new InvalidDataException($"Invalid manifest locale count {localeCount}.");
        }

        var localeMap = new Dictionary<uint, string>(localeCount);
        for (var i = 0; i < localeCount; i++)
        {
            localeMap[reader.ReadLengthUInt32()] = reader.ReadLengthString();
        }

        return new MManifest(
            version,
            encodeBytes,
            packageExt,
            packageHeadExt,
            manifestFileId,
            entries,
            localeMap);
    }
}

public sealed class PackageHeaderParser
{
    public MHeaderInfo ParseInfo(byte[] headerData)
    {
        var reader = new BinaryDataReader(headerData);
        return new MHeaderInfo(
            reader.ReadLengthUInt32(),
            reader.ReadLengthUInt32(),
            reader.ReadLengthString(),
            reader.ReadLengthInt32(),
            reader.ReadLengthUInt32());
    }

    public (uint NxOffset, MHeaderRow Row, int RowIndex) ResolveNxOffset(byte[] headerData, string key)
    {
        var info = ParseInfo(headerData);
        var keyHash = XPackageHash.StringToHash(key);
        var rowIndex = (int)(keyHash % info.Capacity);

        for (var visited = 0; visited < info.Capacity; visited++)
        {
            var row = ReadRow(headerData, info, rowIndex);
            if (row.KeyHash == keyHash)
            {
                var nxOffset = LengthValue.ReadUInt32At(headerData, checked((int)row.OffsetPointer));
                return (nxOffset, row, rowIndex);
            }

            if (row.NextRow == uint.MaxValue)
            {
                break;
            }

            rowIndex = checked((int)row.NextRow);
        }

        throw new KeyNotFoundException($"Key '{key}' was not found in package header. hash=0x{keyHash:X8}");
    }

    public IReadOnlyDictionary<uint, IReadOnlyList<MHeaderPayloadReference>> ReadPayloadReferences(byte[] headerData)
    {
        var info = ParseInfo(headerData);
        var references = new Dictionary<uint, List<MHeaderPayloadReference>>();

        for (var rowIndex = 0; rowIndex < info.Capacity; rowIndex++)
        {
            var row = ReadRow(headerData, info, rowIndex);
            if (row.KeyHash == 0 || row.OffsetPointer == 0)
            {
                continue;
            }

            try
            {
                var nxOffset = LengthValue.ReadUInt32At(headerData, checked((int)row.OffsetPointer));
                if (!references.TryGetValue(nxOffset, out var list))
                {
                    list = [];
                    references[nxOffset] = list;
                }

                list.Add(new MHeaderPayloadReference(rowIndex, row.KeyHash, nxOffset));
            }
            catch (InvalidDataException)
            {
                // Some header rows are empty/tombstone slots. Ignore rows that do not point to a uint32 offset payload.
            }
            catch (ArgumentOutOfRangeException)
            {
                // Same as above, but thrown by span slicing before LengthValue can normalize the error.
            }
            catch (OverflowException)
            {
                // Malformed/tombstone offsets may not fit an Int32 offset.
            }
        }

        return references.ToDictionary(
            item => item.Key,
            item => (IReadOnlyList<MHeaderPayloadReference>)item.Value);
    }

    private static MHeaderRow ReadRow(byte[] headerData, MHeaderInfo info, int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= info.Capacity)
        {
            throw new InvalidDataException($"Header row index out of range: {rowIndex}.");
        }

        var offset = checked((int)info.KeyOffset + rowIndex * 32);
        return new MHeaderRow(
            LengthValue.ReadUInt32At(headerData, offset),
            LengthValue.ReadUInt32At(headerData, offset + 8),
            LengthValue.ReadUInt32At(headerData, offset + 16),
            LengthValue.ReadUInt32At(headerData, offset + 24));
    }
}

public sealed class NxRecordScanner
{
    public IReadOnlyList<MNxRecordInfo> Scan(byte[] nxData, int maxRecords)
    {
        var reader = new BinaryDataReader(nxData);
        var records = new List<MNxRecordInfo>();

        while (!reader.EndOfData && records.Count < maxRecords)
        {
            var offset = reader.Position;
            byte[] payload;
            try
            {
                payload = reader.ReadLengthPayload();
            }
            catch
            {
                break;
            }

            records.Add(new MNxRecordInfo(records.Count, offset, payload.Length, GuessKind(payload)));
        }

        return records;
    }

    private static string GuessKind(ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= 5 && payload[0] == 0x1B && payload[1] == (byte)'L' && payload[2] == (byte)'u' && payload[3] == (byte)'a' && payload[4] == 0x53)
        {
            return "lua";
        }

        if (payload.Length > 0)
        {
            var first = payload[0];
            if ((first >= 0x90 && first <= 0x9F) || first is 0xDC or 0xDD or 0xDE or 0xDF)
            {
                return "msgpack?";
            }
        }

        var textSampleLength = Math.Min(payload.Length, 64);
        if (textSampleLength > 0)
        {
            var textLike = true;
            for (var i = 0; i < textSampleLength; i++)
            {
                var c = payload[i];
                if ((c < 32 || c > 126) && c is not 9 and not 10 and not 13)
                {
                    textLike = false;
                    break;
                }
            }

            if (textLike)
            {
                return "text?";
            }
        }

        return "bin";
    }
}

public sealed class NxPayloadReader
{
    public IReadOnlyList<MNxPayload> ReadAll(byte[] nxData)
    {
        var reader = new BinaryDataReader(nxData);
        var records = new List<MNxPayload>();

        while (!reader.EndOfData)
        {
            var offset = reader.Position;
            byte[] payload;
            try
            {
                payload = reader.ReadLengthPayload();
            }
            catch
            {
                break;
            }

            records.Add(new MNxPayload(records.Count, offset, payload, GuessKind(payload)));
        }

        return records;
    }

    private static string GuessKind(ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= 5 && payload[0] == 0x1B && payload[1] == (byte)'L' && payload[2] == (byte)'u' && payload[3] == (byte)'a' && payload[4] == 0x53)
        {
            return "lua";
        }

        if (payload.Length > 0)
        {
            var first = payload[0];
            if ((first >= 0x90 && first <= 0x9F) || first is 0xDC or 0xDD or 0xDE or 0xDF)
            {
                return "msgpack";
            }
        }

        var textSampleLength = Math.Min(payload.Length, 64);
        if (textSampleLength > 0)
        {
            var textLike = true;
            for (var i = 0; i < textSampleLength; i++)
            {
                var c = payload[i];
                if ((c < 32 || c > 126) && c is not 9 and not 10 and not 13)
                {
                    textLike = false;
                    break;
                }
            }

            if (textLike)
            {
                return "text";
            }
        }

        return "bin";
    }
}

public sealed class XPackageContainerExtractor
{
    private readonly NxPayloadReader _payloadReader = new();
    private readonly LuaChunkConverter _luaConverter = new();

    public MExtractAllResult Extract(
        XPackageRepository repository,
        string outputDirectory,
        uint? fileId,
        bool overwrite)
    {
        var outputRoot = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(outputRoot);

        var entries = fileId.HasValue
            ? repository.EntryMap.TryGetValue(fileId.Value, out var selectedEntry)
                ? new[] { selectedEntry }
                : throw new KeyNotFoundException($"Manifest entry missing for file id {fileId.Value}.")
            : repository.Manifest.Entries;

        var containerCount = 0;
        var fileCount = 0;
        var missingCount = 0;
        var skippedCount = 0;

        foreach (var entry in entries)
        {
            var nxPath = repository.GetPackagePath(entry);
            if (!File.Exists(nxPath))
            {
                missingCount++;
                continue;
            }

            containerCount++;
            var nxData = repository.DecryptPackageFile(nxPath);
            var payloads = _payloadReader.ReadAll(nxData);

            foreach (var payload in payloads)
            {
                if (payload.Kind != "lua")
                {
                    continue;
                }

                var containerDirectory = Path.Combine(outputRoot, entry.FileId.ToString());
                Directory.CreateDirectory(containerDirectory);

                var path = Path.Combine(containerDirectory, MakePayloadFileName(payload));
                if (!overwrite && File.Exists(path))
                {
                    skippedCount++;
                    continue;
                }

                var data = _luaConverter.ConvertUnityToStandard53(payload.Data);
                File.WriteAllBytes(path, data);
                fileCount++;
            }
        }

        return new MExtractAllResult(outputRoot, containerCount, fileCount, missingCount, skippedCount);
    }

    private static string MakePayloadFileName(MNxPayload payload)
    {
        return $"{payload.Index:D6}_off{payload.Offset:X8}.std53.luac";
    }
}

public sealed class XPackageRepository
{
    public const byte DefaultManifestXor = 0x0C;
    public const string ManifestHashName = "papegames.x3.x3blobhashfilename";

    private readonly ManifestParser _manifestParser = new();
    private readonly PackageHeaderParser _headerParser = new();

    public XPackageRepository(string xpackageDirectory, byte manifestXor = DefaultManifestXor, uint? manifestId = null)
    {
        XPackageDirectory = Path.GetFullPath(xpackageDirectory);
        ManifestId = manifestId ?? XPackageHash.StringToHash(ManifestHashName);
        ManifestPath = Path.Combine(XPackageDirectory, $"{ManifestId}.bin");
        Manifest = _manifestParser.Parse(ManifestPath, manifestXor);
        PackageXorKey = XPackageCrypto.FoldXorKey(Manifest.EncodeBytes);
        EntryMap = Manifest.Entries.ToDictionary(item => item.FileId);
    }

    public string XPackageDirectory { get; }

    public uint ManifestId { get; }

    public string ManifestPath { get; }

    public MManifest Manifest { get; }

    public byte PackageXorKey { get; }

    public IReadOnlyDictionary<uint, MManifestEntry> EntryMap { get; }

    public byte[] DecryptPackageFile(string path)
    {
        return XPackageCrypto.XorCopy(File.ReadAllBytes(path), PackageXorKey);
    }

    public MResolvedFile Resolve(string logicalPath, bool tryVariants)
    {
        var keys = tryVariants ? PathKeyResolver.MakeCandidates(logicalPath) : new[] { logicalPath };
        Exception? last = null;

        foreach (var key in keys)
        {
            try
            {
                var fileId = ResolveFileIdFromManifestIndex(key);
                if (!EntryMap.TryGetValue(fileId, out var entry))
                {
                    throw new KeyNotFoundException($"Manifest entry missing for file id {fileId}.");
                }

                return new MResolvedFile(
                    key,
                    XPackageHash.StringToHash(key),
                    fileId,
                    entry,
                    GetPackagePath(entry),
                    GetPackageHeadPath(entry));
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }

        throw new KeyNotFoundException($"Unable to resolve '{logicalPath}'. Last error: {last?.Message}");
    }

    public byte[] LoadPayload(string logicalPath, bool tryVariants)
    {
        var resolved = Resolve(logicalPath, tryVariants);
        var nxData = DecryptPackageFile(resolved.PackagePath);
        var nxfData = DecryptPackageFile(resolved.PackageHeadPath);
        Exception? last = null;

        foreach (var key in PathKeyResolver.MakeCandidates(logicalPath).Append(resolved.QueryKey).Distinct(StringComparer.Ordinal))
        {
            try
            {
                var (nxOffset, _, _) = _headerParser.ResolveNxOffset(nxfData, key);
                return LengthValue.ReadPayloadAt(nxData, checked((int)nxOffset)).ToArray();
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }

        throw new KeyNotFoundException($"Unable to load payload for '{logicalPath}'. Last error: {last?.Message}");
    }

    public IReadOnlyList<MUInt32IndexedPayload> LoadUInt32IndexedPayloads(string logicalPath, bool tryVariants)
    {
        var resolved = Resolve(logicalPath, tryVariants);
        var nxData = DecryptPackageFile(resolved.PackagePath);
        var nxfData = DecryptPackageFile(resolved.PackageHeadPath);
        var info = _headerParser.ParseInfo(nxfData);
        if (!string.Equals(info.TypeKey, "UInt32", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Expected UInt32 package header for '{logicalPath}', got '{info.TypeKey}'.");
        }

        var result = new List<MUInt32IndexedPayload>();
        foreach (var (nxOffset, references) in _headerParser.ReadPayloadReferences(nxfData))
        {
            try
            {
                var payload = LengthValue.ReadPayloadAt(nxData, checked((int)nxOffset)).ToArray();
                foreach (var reference in references)
                {
                    result.Add(new MUInt32IndexedPayload(
                        reference.KeyHash,
                        nxOffset,
                        payload));
                }
            }
            catch
            {
                // Ignore malformed or tombstone rows.
            }
        }

        return result;
    }

    public string GetPackagePath(MManifestEntry entry)
    {
        return Path.Combine(XPackageDirectory, $"{entry.FileId}{Manifest.PackageExt}");
    }

    public string GetPackageHeadPath(MManifestEntry entry)
    {
        return Path.Combine(XPackageDirectory, $"{entry.FileId}{Manifest.PackageHeadExt}");
    }

    private uint ResolveFileIdFromManifestIndex(string key)
    {
        var indexNxPath = Path.Combine(XPackageDirectory, $"{Manifest.ManifestFileId}{Manifest.PackageExt}");
        var indexNxfPath = Path.Combine(XPackageDirectory, $"{Manifest.ManifestFileId}{Manifest.PackageHeadExt}");
        var nxData = DecryptPackageFile(indexNxPath);
        var nxfData = DecryptPackageFile(indexNxfPath);
        var (nxOffset, _, _) = _headerParser.ResolveNxOffset(nxfData, key);
        return LengthValue.ReadUInt32At(nxData, checked((int)nxOffset));
    }
}