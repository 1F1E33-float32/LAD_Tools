namespace XPackage;

public static class XPackageCrypto
{
    public static byte FoldXorKey(ReadOnlySpan<byte> data)
    {
        byte value = 0;
        foreach (var item in data)
        {
            value ^= item;
        }

        return value;
    }

    public static byte[] XorCopy(ReadOnlySpan<byte> data, byte key)
    {
        var output = data.ToArray();
        XorInPlace(output, key);
        return output;
    }

    public static void XorInPlace(Span<byte> data, byte key)
    {
        for (var i = 0; i < data.Length; i++)
        {
            data[i] ^= key;
        }
    }

    public static byte[] XorAlternating(ReadOnlySpan<byte> data, byte evenKey, byte oddKey)
    {
        var output = data.ToArray();
        for (var i = 0; i < output.Length; i++)
        {
            output[i] ^= (i & 1) == 0 ? evenKey : oddKey;
        }

        return output;
    }
}

public static class XPackageHash
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public static uint StringToHash(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        uint hash = 0;
        foreach (var ch in value)
        {
            var index = (byte)((hash ^ (byte)ch) & 0xFF);
            hash = Crc32Table[index] ^ (hash >> 8);
        }

        return hash;
    }

    private static uint[] BuildCrc32Table()
    {
        const uint poly = 0xEDB88320;
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var c = i;
            for (var j = 0; j < 8; j++)
            {
                c = (c & 1) != 0 ? poly ^ (c >> 1) : c >> 1;
            }

            table[i] = c;
        }

        return table;
    }
}

public static class PathKeyResolver
{
    public static IReadOnlyList<string> MakeCandidates(string rawKey)
    {
        var value = rawKey.Trim();
        if (value.Length == 0)
        {
            return Array.Empty<string>();
        }

        var mode = value.Contains('/') ? "slash" : "point";
        var slashBase = value.Replace('.', '/');
        var dotBase = value.Replace('/', '.');
        var seeds = new[]
        {
            value,
            slashBase,
            dotBase,
            $"@BlobFile@.{value}",
            $"@BlobFile@/{value}",
            $"@BlobFile@.{slashBase}",
            $"@BlobFile@/{slashBase}",
            $"@BlobFile@.{dotBase}",
            $"@BlobFile@/{dotBase}"
        };

        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var seed in seeds)
        {
            result.Add(seed);
            result.Add(NormalizeReadPath(seed, mode));
            result.Add(NormalizeReadPath(seed, "point"));
            result.Add(NormalizeReadPath(seed, "slash"));
        }

        result.Remove(string.Empty);
        return result.ToArray();
    }

    private static string NormalizeReadPath(string path, string mode)
    {
        var value = path.Replace("@BlobFile@", string.Empty, StringComparison.Ordinal);
        if (mode == "point")
        {
            return value.Replace('/', '.').Trim('.');
        }

        while (value.Contains("//", StringComparison.Ordinal))
        {
            value = value.Replace("//", "/", StringComparison.Ordinal);
        }

        return value.Replace('.', '/').Trim('/');
    }
}