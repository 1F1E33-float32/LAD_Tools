namespace XPackage;

public static class Program
{
    public static int Main(string[] args)
    {
        var dispatcher = new CommandDispatcher(
        [
            new ManifestCommand(),
            new QueryCommand(),
            new ScanNxCommand(),
            new ExtractAllCommand(),
            new ExtractLuaCommand(),
            new ConvertLuaCommand()
        ]);

        return dispatcher.Dispatch(args);
    }
}