using Wwise.Interfaces;

namespace Wwise;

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

    private static void PrintHelp()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  Wwise inspect --xpackage-dir <dir> [--lang zh-CN]");
        Console.WriteLine("  Wwise decrypt --xpackage-dir <dir> --audio-dir <dir> --out-dir <dir> [--lang zh-CN] [--overwrite]");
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

    public string Optional(string name, string defaultValue)
    {
        return _options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : defaultValue;
    }
}

public sealed class InspectCommand : ICommand
{
    public string Name => "inspect";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var index = new WwiseIndexLoader().Load(
            options.Required("--xpackage-dir"),
            options.Optional("--lang", "zh-CN"));

        Console.WriteLine($"language={index.Language}");
        Console.WriteLine($"seed={index.Seed.Value}");
        Console.WriteLine($"banks={index.BanksById.Count}");
        Console.WriteLine($"bank_codes={index.CodesByBankFileStem.Count}");
        Console.WriteLine($"wem_codes={index.WemCodesByItemId.Count}");
        return 0;
    }
}

public sealed class DecryptCommand : ICommand
{
    public string Name => "decrypt";

    public int Execute(IReadOnlyList<string> args)
    {
        var options = new CommandLineArguments(args);
        var index = new WwiseIndexLoader().Load(
            options.Required("--xpackage-dir"),
            options.Optional("--lang", "zh-CN"));

        var result = new WwiseAudioDecryptor().DecryptDirectory(
            index,
            options.Required("--audio-dir"),
            options.Required("--out-dir"),
            options.Has("--overwrite"));

        Console.WriteLine($"language={index.Language}");
        Console.WriteLine($"seed={index.Seed.Value}");
        Console.WriteLine($"banks={result.BankCount}");
        Console.WriteLine($"wems={result.WemCount}");
        Console.WriteLine($"missing_codes={result.MissingCodeCount}");
        Console.WriteLine($"skipped={result.SkippedCount}");
        return 0;
    }
}