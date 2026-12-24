using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AttoML.Core;
using AttoML.Interpreter;

namespace AttoML.Tests.Runtime
{
    /// <summary>
    /// Runs the code samples in the README and in docs. Blocks marked "ml" are programs, "ml norun" are
    /// programs that are only compiled because they use files or the network, and "repl" are sessions at
    /// the prompt, of which the output must be exactly as shown.
    /// </summary>
    public class DocumentationTests
    {
        private static readonly string RepoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

        private static readonly string[] OtherLanguages = { "bash", "text" };

        public static IEnumerable<object[]> Samples()
        {
            var files = Directory.GetFiles(Path.Combine(RepoRoot, "docs"), "*.md").Append(Path.Combine(RepoRoot, "README.md"));
            foreach (var file in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                var text = File.ReadAllText(file).Replace("\r\n", "\n");
                foreach (Match block in Regex.Matches(text, @"^ *```(.*)\n((?:.*\n)*?) *```$", RegexOptions.Multiline))
                {
                    var kind = block.Groups[1].Value.Trim();
                    if (OtherLanguages.Contains(kind)) continue;
                    int line = text[..block.Index].Count(c => c == '\n') + 1;
                    yield return new object[] { $"{Path.GetFileName(file)}:{line}", kind, block.Groups[2].Value };
                }
            }
        }

        [Theory]
        [MemberData(nameof(Samples))]
        public void SampleWorks(string place, string kind, string code)
        {
            Assert.NotEmpty(place);
            switch (kind)
            {
                case "ml":
                    new Session().Run(code, (_, _, _) => { }, warning => Assert.Fail(warning.Describe(code)));
                    break;
                case "ml norun":
                    var frontend = new Session().Frontend;
                    frontend.InferTopLevel(frontend.Compile(code).decls);
                    break;
                case "repl":
                    var lines = code.Split('\n').Where(l => l != "").ToList();
                    var input = lines.Where(l => Regex.IsMatch(l, @"^(>>|\.\.) ")).Select(l => l[3..]);
                    var output = new StringWriter { NewLine = "\n" };
                    new Repl(new Session(), new EchoingReader(input, output), output).Run();
                    Assert.Equal(lines.Append(">> "), output.ToString().Split('\n'));
                    break;
                default:
                    Assert.Fail($"Unknown kind of code block: '{kind}'");
                    break;
            }
        }

        // Shows the input in the output, as a terminal does
        private sealed class EchoingReader : TextReader
        {
            private readonly Queue<string> _lines;
            private readonly TextWriter _echo;

            public EchoingReader(IEnumerable<string> lines, TextWriter echo) => (_lines, _echo) = (new Queue<string>(lines), echo);

            public override string? ReadLine()
            {
                if (!_lines.TryDequeue(out var line)) return null;
                _echo.WriteLine(line);
                return line;
            }
        }
    }
}
