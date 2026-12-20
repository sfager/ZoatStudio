using System.CommandLine;
using ZoatStudio.Cli.Commands;

namespace ZoatStudio.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        var root = new RootCommand("Zoat Studio: map XML structures and generate XSLT.")
        {
            AnalyzeCommand.Create(),
            GenerateCommand.Create(),
            TestCommand.Create(),
        };
        return root.Parse(args).Invoke();
    }
}
