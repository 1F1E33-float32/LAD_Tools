namespace Wwise.Models;

public sealed record MWwiseSeed(string Value);

public sealed record MSoundBankInfo(
    uint BankId,
    string BankName,
    string EncryptedName);

public sealed record MSoundCodeInfo(
    uint BankId,
    string BankCode,
    IReadOnlyDictionary<uint, string> ItemCodes);

public sealed record MWwiseIndex(
    string Language,
    MWwiseSeed Seed,
    IReadOnlyDictionary<uint, MSoundBankInfo> BanksById,
    IReadOnlyDictionary<string, MSoundCodeInfo> CodesByBankFileStem,
    IReadOnlyDictionary<uint, string> WemCodesByItemId);

public sealed record MDecryptResult(
    int BankCount,
    int WemCount,
    int MissingCodeCount,
    int SkippedCount);