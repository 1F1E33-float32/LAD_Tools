using MessagePack;
using Wwise.Models;
using XPackage;

namespace Wwise;

public sealed class WwiseIndexLoader
{
    public MWwiseIndex Load(string xpackageDirectory, string language)
    {
        var repository = new XPackageRepository(xpackageDirectory);
        var seed = LoadSeed(repository);
        var banks = LoadBanks(repository, language);
        var codes = LoadCodes(repository, language);

        var codesByBankFileStem = new Dictionary<string, MSoundCodeInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (bankId, bank) in banks)
        {
            if (codes.TryGetValue(bankId, out var code))
            {
                codesByBankFileStem[bank.EncryptedName] = code;
            }
        }

        var wemCodes = new Dictionary<uint, string>();
        foreach (var code in codes.Values)
        {
            foreach (var (itemId, itemCode) in code.ItemCodes)
            {
                wemCodes[itemId] = itemCode;
            }
        }

        return new MWwiseIndex(language, seed, banks, codesByBankFileStem, wemCodes);
    }

    private static MWwiseSeed LoadSeed(XPackageRepository repository)
    {
        var payload = repository.LoadPayload("MessagePack/GameSetting", true);
        var reader = new MessagePackReader(payload);
        var count = reader.ReadArrayHeader();
        if (count < 1)
        {
            throw new InvalidDataException("MessagePack/GameSetting did not contain WwiseSeed at index 0.");
        }

        return new MWwiseSeed(ReadString(ref reader) ?? string.Empty);
    }

    private IReadOnlyDictionary<uint, MSoundBankInfo> LoadBanks(XPackageRepository repository, string language)
    {
        return repository.LoadUInt32IndexedPayloads($"LocaleSound/{language}/BlobFiles/SoundBanksInfo", true)
            .Select(ParseBankInfo)
            .Where(item => item is not null)
            .ToDictionary(item => item!.BankId, item => item!);
    }

    private IReadOnlyDictionary<uint, MSoundCodeInfo> LoadCodes(XPackageRepository repository, string language)
    {
        return repository.LoadUInt32IndexedPayloads($"LocaleSound/{language}/BlobFiles/SoundCodesInfo", true)
            .Select(ParseCodeInfo)
            .Where(item => item is not null)
            .ToDictionary(item => item!.BankId, item => item!);
    }

    private static MSoundBankInfo? ParseBankInfo(XPackage.Models.MUInt32IndexedPayload item)
    {
        var reader = new MessagePackReader(item.Payload);
        var count = reader.ReadArrayHeader();
        if (count < 3)
        {
            return null;
        }

        var bankId = ReadUInt32(ref reader);
        var bankName = ReadString(ref reader) ?? string.Empty;
        var encryptedName = ReadString(ref reader) ?? string.Empty;
        for (var i = 3; i < count; i++)
        {
            reader.Skip();
        }

        if (string.IsNullOrWhiteSpace(encryptedName))
        {
            return null;
        }

        return new MSoundBankInfo(bankId, bankName, encryptedName);
    }

    private static MSoundCodeInfo? ParseCodeInfo(XPackage.Models.MUInt32IndexedPayload item)
    {
        var reader = new MessagePackReader(item.Payload);
        var count = reader.ReadArrayHeader();
        if (count < 3)
        {
            return null;
        }

        var codeValue = ReadString(ref reader) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(codeValue))
        {
            return null;
        }

        var itemIds = ReadUInt32Array(ref reader);
        var itemCodes = ReadStringArray(ref reader);
        for (var i = 3; i < count; i++)
        {
            reader.Skip();
        }

        var map = new Dictionary<uint, string>();
        for (var i = 0; i < Math.Min(itemIds.Count, itemCodes.Count); i++)
        {
            map[itemIds[i]] = itemCodes[i];
        }

        return new MSoundCodeInfo(
            item.Key,
            codeValue,
            map);
    }

    private static uint ReadUInt32(ref MessagePackReader reader)
    {
        return reader.NextMessagePackType switch
        {
            MessagePackType.Integer => reader.ReadUInt32(),
            _ => Convert.ToUInt32(reader.ReadInt64())
        };
    }

    private static string? ReadString(ref MessagePackReader reader)
    {
        return reader.TryReadNil() ? null : reader.ReadString();
    }

    private static IReadOnlyList<uint> ReadUInt32Array(ref MessagePackReader reader)
    {
        if (reader.TryReadNil())
        {
            return Array.Empty<uint>();
        }

        var count = reader.ReadArrayHeader();
        var values = new uint[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = ReadUInt32(ref reader);
        }

        return values;
    }

    private static IReadOnlyList<string> ReadStringArray(ref MessagePackReader reader)
    {
        if (reader.TryReadNil())
        {
            return Array.Empty<string>();
        }

        var count = reader.ReadArrayHeader();
        var values = new string[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = ReadString(ref reader) ?? string.Empty;
        }

        return values;
    }
}

public sealed class WwiseAudioDecryptor
{
    public MDecryptResult DecryptDirectory(MWwiseIndex index, string audioDirectory, string outputDirectory, bool overwrite)
    {
        var audioRoot = Path.GetFullPath(audioDirectory);
        var outputRoot = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(outputRoot);

        var bankCount = 0;
        var wemCount = 0;
        var missingCodeCount = 0;
        var skippedCount = 0;

        foreach (var path in Directory.EnumerateFiles(audioRoot, "*.bnk", SearchOption.TopDirectoryOnly))
        {
            var stem = Path.GetFileNameWithoutExtension(path);
            if (!index.CodesByBankFileStem.TryGetValue(stem, out var code))
            {
                missingCodeCount++;
                continue;
            }

            var outputPath = Path.Combine(outputRoot, Path.GetFileName(path));
            if (!WriteDecrypted(path, outputPath, index.Seed.Value, code.BankCode, overwrite))
            {
                skippedCount++;
                continue;
            }

            bankCount++;
        }

        var mediaDirectory = Path.Combine(audioRoot, "Media");
        if (Directory.Exists(mediaDirectory))
        {
            foreach (var path in Directory.EnumerateFiles(mediaDirectory, "*.wem", SearchOption.TopDirectoryOnly))
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                if (!uint.TryParse(stem, out var itemId) || !index.WemCodesByItemId.TryGetValue(itemId, out var code))
                {
                    missingCodeCount++;
                    continue;
                }

                var outputPath = Path.Combine(outputRoot, "Media", Path.GetFileName(path));
                if (!WriteDecrypted(path, outputPath, index.Seed.Value, code, overwrite))
                {
                    skippedCount++;
                    continue;
                }

                wemCount++;
            }
        }

        return new MDecryptResult(bankCount, wemCount, missingCodeCount, skippedCount);
    }

    private static bool WriteDecrypted(string inputPath, string outputPath, string seed, string code, bool overwrite)
    {
        if (!overwrite && File.Exists(outputPath))
        {
            return false;
        }

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var data = File.ReadAllBytes(inputPath);
        WwiseCrypto.DecryptHeaderInPlace(data, seed, code);
        File.WriteAllBytes(outputPath, data);
        return true;
    }
}

public static class WwiseCrypto
{
    public static void DecryptHeaderInPlace(Span<byte> data, string seed, string code)
    {
        if (string.IsNullOrEmpty(seed))
        {
            throw new ArgumentException("Seed must not be empty.", nameof(seed));
        }

        if (string.IsNullOrEmpty(code))
        {
            throw new ArgumentException("Code must not be empty.", nameof(code));
        }

        var seedBytes = System.Text.Encoding.ASCII.GetBytes(seed);
        var codeBytes = System.Text.Encoding.ASCII.GetBytes(code);
        var keyLength = codeBytes.Length > 0x2F
            ? codeBytes.Length
            : codeBytes.Length * (0x30 / codeBytes.Length + 1);
        Span<byte> key = keyLength <= 1024 ? stackalloc byte[keyLength] : new byte[keyLength];
        for (var i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(seedBytes[i % seedBytes.Length] ^ codeBytes[i % codeBytes.Length]);
        }

        var length = Math.Min(data.Length, 0x200);
        for (var i = 0; i < length; i++)
        {
            data[i] ^= key[i % key.Length];
        }
    }
}