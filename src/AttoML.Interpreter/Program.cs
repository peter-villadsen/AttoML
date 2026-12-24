using AttoML.Interpreter.Builtins;

namespace AttoML.Interpreter
{
    internal static class Program
    {
        private const string Usage = """
            Usage: AttoML.Interpreter [options] [file]

            Runs an AttoML file, or starts an interactive prompt if there is none.

              -r, --repl     start the prompt, even if a file is given
              -v, --verbose  show what is loaded and compiled
              -h, --help     show this help
            """;

        // Calls that are not tail calls use the stack, so make it larger than the usual 1 MB. This allows
        // about 200,000 nested calls. With more, .NET takes very long to unwind them for an exception.
        private const int StackSize = 32 * 1024 * 1024;

        private static int Main(string[] args)
        {
            bool verbose = false, repl = false;
            string? path = null;
            foreach (var arg in args)
            {
                switch (arg.ToLowerInvariant())
                {
                    case "-v" or "--verbose": verbose = true; break;
                    case "-r" or "--repl": repl = true; break;
                    case "-h" or "--help":
                        Console.WriteLine(Usage);
                        return 0;
                    case var option when option.StartsWith('-') || path != null:
                        Console.Error.WriteLine($"Unexpected argument '{arg}'\n\n{Usage}");
                        return 2;
                    default: path = arg; break;
                }
            }

            int exitCode = 0;
            Console.CancelKeyPress += (_, _) => TextIOImplementationModule.CloseAll();
            var thread = new Thread(() =>
            {
                try
                {
                    var session = new Session(verbose ? Console.WriteLine : null);
                    exitCode = repl || path == null ? RunRepl(session) : RunFile(session, path);
                }
                finally
                {
                    TextIOImplementationModule.CloseAll();
                }
            }, StackSize);
            thread.Start();
            thread.Join();
            return exitCode;
        }

        private static int RunRepl(Session session)
        {
            Console.WriteLine("AttoML REPL. Enter expressions or definitions. Ctrl+C to exit.");
            new Repl(session, Console.In, Console.Out).Run();
            return 0;
        }

        private static int RunFile(Session session, string path)
        {
            string source;
            try
            {
                source = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Cannot read {path}: {ex.Message}");
                return 1;
            }

            try
            {
                session.Run(source,
                    (name, type, value) => Console.WriteLine(Repl.Format(name, type, value)),
                    warning => Console.Error.WriteLine($"{path}: warning: {warning.Describe(source)}"));
                return 0;
            }
            catch (Exception ex) when (Repl.Explain(ex, source) != null)
            {
                Console.Out.Flush();
                Console.Error.WriteLine($"{path}: {Repl.Explain(ex, source)}");
                return 1;
            }
        }
    }
}
