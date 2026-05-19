namespace XPackage.Models;

public sealed record MManifest(
    string Version,
    byte[] EncodeBytes,
    string PackageExt,
    string PackageHeadExt,
    uint ManifestFileId,
    IReadOnlyList<MManifestEntry> Entries,
    IReadOnlyDictionary<uint, string> LocaleMap);

public sealed record MManifestEntry(
    uint FileId,
    uint ZipXxHash32,
    uint PackageXxHash32,
    uint PackageHeadXxHash32);

public sealed record MResolvedFile(
    string QueryKey,
    uint QueryHash,
    uint FileId,
    MManifestEntry Entry,
    string PackagePath,
    string PackageHeadPath);