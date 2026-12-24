using System.Text;
using AttoML.Core;
using AttoML.Core.Lexer;
using AttoML.Core.Types;
using AttoML.Interpreter.Runtime;
using Type = AttoML.Core.Types.Type;

namespace AttoML.Interpreter
{
    /// <summary>The interactive prompt. See docs/REPL.md.</summary>
    public sealed class Repl
    {
        private readonly Session _session;
        private readonly TextReader _input;
        private readonly TextWriter _output;

        public Repl(Session session, TextReader input, TextWriter output)
        {
            _session = session;
            _input = input;
            _output = output;
        }

        public void Run()
        {
            while (ReadInput() is { } source)
            {
                if (string.IsNullOrWhiteSpace(source)) continue;
                try
                {
                    _session.Run(source, Print, w => _output.WriteLine($"warning: {w.Describe(source)}"));
                }
                catch (Exception ex) when (Explain(ex, source) != null)
                {
                    _output.WriteLine($"error: {Explain(ex, source)}");
                }
            }
        }

        private void Print(string name, Type type, Value value) => _output.WriteLine(Format(name, type, value));

        internal static string Format(string name, Type type, Value value) => $"val {name} : {TypePrinter.Print(type)} = {value}";

        /// <summary>What to tell the user about an error in a program, or null if the error is in the interpreter.</summary>
        internal static string? Explain(Exception ex, string source) => ex switch
        {
            AttoMLException e => e.Describe(source),
            AttoException e => e.Message,
            InsufficientExecutionStackException => "stack overflow",
            _ => null
        };

        // Reads lines until they form complete declarations or expressions. Returns null at the end of the input.
        private string? ReadInput()
        {
            _output.Write(">> ");
            var source = new StringBuilder();
            while (_input.ReadLine() is { } line)
            {
                // ';;' on a line of its own ends the input, whether it is complete or not
                if (source.Length > 0 && line.Trim() == ";;") return source.ToString();
                var continued = line.TrimEnd().EndsWith('\\');
                source.AppendLine(continued ? line.TrimEnd()[..^1] : line);
                if (!continued && !NeedsMore(source.ToString())) return source.ToString();
                _output.Write(".. ");
            }
            return source.Length > 0 ? source.ToString() : null;
        }

        // Whether the input stops in the middle of something. Other errors are reported when it is run.
        private static bool NeedsMore(string source)
        {
            try
            {
                Frontend.Parse(source);
                return false;
            }
            catch (AttoMLException ex)
            {
                return ex.AtEnd;
            }
            catch (InsufficientExecutionStackException)
            {
                return false;
            }
        }
    }
}
