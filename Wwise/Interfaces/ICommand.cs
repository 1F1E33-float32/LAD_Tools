namespace Wwise.Interfaces;

public interface ICommand
{
    string Name { get; }

    int Execute(IReadOnlyList<string> args);
}