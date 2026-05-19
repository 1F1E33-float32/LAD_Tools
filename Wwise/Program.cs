namespace Wwise;

public static class Program
{
    public static int Main(string[] args)
    {
        var dispatcher = new CommandDispatcher(
        [
            new InspectCommand(),
            new DecryptCommand()
        ]);

        return dispatcher.Dispatch(args);
    }
}