namespace ZoatStudio.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        // M1 replaces this with System.CommandLine commands: analyze, generate, test.
        Console.WriteLine("zoatstudio: commands are added from milestone M1 (analyze, generate, test).");
        return args.Length == 0 ? 0 : 1;
    }
}
