using XPackage.Interfaces;

namespace XPackage;

public sealed class CommandDispatcher
{
    private readonly IReadOnlyDictionary<string, ICommand> _commands;

    public CommandDispatcher(IEnumerable<ICommand> commands)
    {
        _commands = commands.ToDictionary(command => command.Name, StringComparer.OrdinalIgnoreCase);
    }

    public int Dispatch(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        if (!_commands.TryGetValue(args[0], out var command))
        {
            Console.Error.WriteLine($"Unknown command: {args[0]}");
            PrintHelp();
            return 2;
        }

        try
        {
            return command.Execute(args.Skip(1).ToArray());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private void PrintHelp()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  XPackage manifest --xpackage-dir <dir> [--dump-entries N] [--find-existing N]");
        Console.WriteLine("  XPackage query --xpackage-dir <dir> --path <logical-path> [--variants]");
        Console.WriteLine("  XPackage scan-nx --xpackage-dir <dir> --path <logical-path> [--max-records N]");
        Console.WriteLine("  XPackage extract-all --xpackage-dir <dir> --out-dir <dir> [--file-id N] [--overwrite]");
        Console.WriteLine("  XPackage extract-lua --xpackage-dir <dir> --module <name> --out <file> [--std-output <file>] [--variants]");
        Console.WriteLine("  XPackage convert-lua --input <unity.luac> --output <std53.luac>");
    }
}

public sealed class CommandLineArguments
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);

    public CommandLineArguments(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var item = args[i];
            if (!item.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected positional argument: {item}");
            }

            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                _options[item] = args[++i];
            }
            else
            {
                _options[item] = null;
            }
        }
    }

    public bool Has(string name)
    {
        return _options.ContainsKey(name);
    }

    public string Required(string name)
    {
        if (!_options.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Missing required option: {name}");
        }

        return value;
    }

    public string? Optional(string name)
    {
        return _options.TryGetValue(name, out var value) ? value : null;
    }

    public int OptionalInt32(string name, int defaultValue)
    {
        var value = Optional(name);
        return string.IsNullOrWhiteSpace(value) ? defaultValue : ParseInt32(value);
    }

    public uint? OptionalUInt32(string name)
    {
        var value = Optional(name);
        return string.IsNullOrWhiteSpace(value) ? null : ParseUInt32(value);
    }

    public byte OptionalByte(string name, byte defaultValue)
    {
        var value = Optional(name);
        return string.IsNullOrWhiteSpace(value) ? defaultValue : checked((byte)ParseUInt32(value));
    }

    private static int ParseInt32(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? Convert.ToInt32(trimmed[2..], 16)
            : int.Parse(trimmed);
    }

    private static uint ParseUInt32(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? Convert.ToUInt32(trimmed[2..], 16)
            : uint.Parse(trimmed);
    }
}

public sealed class ManifestCommand : ICommand
{
    public string Name => "manifest";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var repository = CreateRepository(options);
        var manifest = repository.Manifest;

        Console.WriteLine($"manifest_file={repository.ManifestPath}");
        Console.WriteLine($"version={manifest.Version}");
        Console.WriteLine($"package_ext={manifest.PackageExt}");
        Console.WriteLine($"package_head_ext={manifest.PackageHeadExt}");
        Console.WriteLine($"manifest_file_id={manifest.ManifestFileId}");
        Console.WriteLine($"entry_count={manifest.Entries.Count}");
        Console.WriteLine($"locale_count={manifest.LocaleMap.Count}");
        Console.WriteLine($"package_xor=0x{repository.PackageXorKey:X2}");

        var dumpEntries = options.OptionalInt32("--dump-entries", 0);
        for (var i = 0; i < Math.Min(dumpEntries, manifest.Entries.Count); i++)
        {
            var entry = manifest.Entries[i];
            Console.WriteLine(
                $"entry[{i}] file_id={entry.FileId} zip=0x{entry.ZipXxHash32:X8} package=0x{entry.PackageXxHash32:X8} head=0x{entry.PackageHeadXxHash32:X8}");
        }

        var findExisting = options.OptionalInt32("--find-existing", 0);
        var found = 0;
        foreach (var entry in manifest.Entries)
        {
            if (findExisting <= 0 || found >= findExisting)
            {
                break;
            }

            var nxPath = repository.GetPackagePath(entry);
            var nxfPath = repository.GetPackageHeadPath(entry);
            if (File.Exists(nxPath) && File.Exists(nxfPath))
            {
                Console.WriteLine($"existing[{found}] file_id={entry.FileId} nx={nxPath} nxf={nxfPath}");
                found++;
            }
        }

        return 0;
    }

    internal static XPackageRepository CreateRepository(CommandLineArguments options)
    {
        return new XPackageRepository(
            options.Required("--xpackage-dir"),
            options.OptionalByte("--manifest-xor", XPackageRepository.DefaultManifestXor),
            options.OptionalUInt32("--manifest-id"));
    }
}

public sealed class QueryCommand : ICommand
{
    public string Name => "query";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var repository = ManifestCommand.CreateRepository(options);
        var logicalPath = options.Required("--path");
        var resolved = repository.Resolve(logicalPath, options.Has("--variants"));

        Console.WriteLine($"query_key={resolved.QueryKey}");
        Console.WriteLine($"query_hash=0x{resolved.QueryHash:X8}");
        Console.WriteLine($"file_id={resolved.FileId}");
        Console.WriteLine($"package_file={resolved.PackagePath}");
        Console.WriteLine($"package_head_file={resolved.PackageHeadPath}");
        Console.WriteLine($"nx_exists={File.Exists(resolved.PackagePath)}");
        Console.WriteLine($"nxf_exists={File.Exists(resolved.PackageHeadPath)}");
        Console.WriteLine($"zip_xxhash32=0x{resolved.Entry.ZipXxHash32:X8}");
        Console.WriteLine($"package_xxhash32=0x{resolved.Entry.PackageXxHash32:X8}");
        Console.WriteLine($"package_head_xxhash32=0x{resolved.Entry.PackageHeadXxHash32:X8}");

        return 0;
    }
}

public sealed class ScanNxCommand : ICommand
{
    private readonly NxRecordScanner _scanner = new();

    public string Name => "scan-nx";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var repository = ManifestCommand.CreateRepository(options);
        var logicalPath = options.Required("--path");
        var resolved = repository.Resolve(logicalPath, options.Has("--variants"));
        var maxRecords = options.OptionalInt32("--max-records", 32);
        var nxData = repository.DecryptPackageFile(resolved.PackagePath);

        Console.WriteLine($"file_id={resolved.FileId}");
        Console.WriteLine($"package_file={resolved.PackagePath}");
        foreach (var record in _scanner.Scan(nxData, maxRecords))
        {
            Console.WriteLine($"record[{record.Index}] offset={record.Offset} length={record.Length} kind={record.Kind}");
        }

        return 0;
    }
}

public sealed class ExtractAllCommand : ICommand
{
    private readonly XPackageContainerExtractor _extractor = new();

    public string Name => "extract-all";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var repository = ManifestCommand.CreateRepository(options);
        var outputDirectory = options.Required("--out-dir");
        var fileId = options.OptionalUInt32("--file-id");
        var overwrite = options.Has("--overwrite");

        var result = _extractor.Extract(repository, outputDirectory, fileId, overwrite);
        Console.WriteLine($"out_dir={result.OutputDirectory}");
        Console.WriteLine($"containers={result.ContainerCount}");
        Console.WriteLine($"luac_extracted={result.FileCount}");
        Console.WriteLine($"missing={result.MissingCount}");
        Console.WriteLine($"skipped={result.SkippedCount}");

        return 0;
    }
}

public sealed class ExtractLuaCommand : ICommand
{
    private readonly LuaChunkConverter _converter = new();

    public string Name => "extract-lua";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var repository = ManifestCommand.CreateRepository(options);
        var moduleName = options.Required("--module");
        var outputPath = options.Required("--out");
        var payload = repository.LoadPayload(moduleName, options.Has("--variants"));

        WriteFile(outputPath, payload);
        Console.WriteLine($"raw_output={outputPath}");
        Console.WriteLine($"raw_size={payload.Length}");

        var standardOutputPath = options.Optional("--std-output");
        if (!string.IsNullOrWhiteSpace(standardOutputPath))
        {
            var standard = _converter.ConvertUnityToStandard53(payload);
            WriteFile(standardOutputPath, standard);
            Console.WriteLine($"std_output={standardOutputPath}");
            Console.WriteLine($"std_size={standard.Length}");
        }

        return 0;
    }

    private static void WriteFile(string path, byte[] data)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(fullPath, data);
    }
}

public sealed class ConvertLuaCommand : ICommand
{
    private readonly LuaChunkConverter _converter = new();

    public string Name => "convert-lua";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var inputPath = options.Required("--input");
        var outputPath = options.Required("--output");
        _converter.ConvertUnityToStandard53(inputPath, outputPath);
        Console.WriteLine($"{inputPath} -> {outputPath}");
        return 0;
    }
}