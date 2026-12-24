using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace AttoML.Tests.Runtime
{
    /// <summary>
    /// Runs the shipped examples through the real interpreter executable, from a directory outside
    /// the repository so that the deployed prelude is used.
    /// </summary>
    public class ExampleTests
    {
        private static readonly string RepoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

        // Needs internet access
        private static readonly string[] Excluded = { "api_to_file.atto" };

        // Started together because each one is a separate process
        private static readonly Lazy<Dictionary<string, Task<(int ExitCode, string Output)>>> Runs = new(() =>
            ExampleFiles().ToDictionary(f => Path.GetFileName(f), RunAsync));

        private static IEnumerable<string> ExampleFiles() =>
            new[] { "examples", "samples" }
                .SelectMany(d => Directory.GetFiles(Path.Combine(RepoRoot, d), "*.atto"))
                .Where(f => !Excluded.Contains(Path.GetFileName(f)));

        public static IEnumerable<object[]> ExampleNames() => ExampleFiles().Select(f => new object[] { Path.GetFileName(f) });

        private static async Task<(int, string)> RunAsync(string file)
        {
            var workDir = Directory.CreateTempSubdirectory("attoml-example-").FullName;
            try
            {
                var psi = new ProcessStartInfo("dotnet")
                {
                    WorkingDirectory = workDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "AttoML.Interpreter.dll"));
                psi.ArgumentList.Add(file);
                using var process = Process.Start(psi)!;
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                    return (-1, "Timed out. Output so far:\n" + await stdout);
                }
                return (process.ExitCode, (await stdout + await stderr).Replace("\r\n", "\n"));
            }
            finally
            {
                Directory.Delete(workDir, recursive: true);
            }
        }

        // Runs the interpreter on a program, or with other arguments
        private static async Task<(int ExitCode, string Output)> RunSourceAsync(string source, Func<string, string>? readResult = null)
        {
            var folder = Directory.CreateTempSubdirectory("attoml-test-").FullName;
            try
            {
                var file = Path.Combine(folder, "test.atto");
                var result = Path.Combine(folder, "result.txt").Replace('\\', '/');
                await File.WriteAllTextAsync(file, source.Replace("RESULT", result));
                var run = await RunAsync(file);
                return readResult == null ? run : (run.Item1, readResult(result));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Theory]
        [InlineData("let out = TextIO.openOut \"RESULT\" in TextIO.output out \"text\"", 0)]
        [InlineData("let out = TextIO.openOut \"RESULT\" in let _ = TextIO.output out \"text\" in raise Div", 1)]
        public async Task FilesThatAreNotClosed_LoseNothing(string source, int exitCode) =>
            Assert.Equal((exitCode, "text"), await RunSourceAsync(source, File.ReadAllText));

        [Theory]
        [InlineData("val x = 1\nval y = x + \"a\"", "test.atto: line 2, column 13: ")]
        [InlineData("1 div 0", "test.atto: uncaught exception <Div>")]
        [InlineData("fun f n = 1 + f n;;\nf 1", "test.atto: uncaught exception <Fail \"stack overflow\">")]
        public async Task Errors_AreReportedWithoutAStackTrace(string source, string expected)
        {
            var (exitCode, output) = await RunSourceAsync(source);
            Assert.Equal(1, exitCode);
            Assert.Contains(expected, output);
            Assert.DoesNotContain("   at ", output);
        }

        [Fact]
        public async Task Warnings_DoNotStopTheProgram()
        {
            var (exitCode, output) = await RunSourceAsync("val x = 1;;\nmatch [x] with y :: _ -> y end");
            Assert.Equal(0, exitCode);
            Assert.Contains("test.atto: warning: line 2, column 1: No case for []", output);
            Assert.Contains("val it : int = 1", output);
        }

        [Theory]
        [InlineData("no-such-file.atto", 1, "Cannot read no-such-file.atto")]
        [InlineData("--help", 0, "Usage:")]
        [InlineData("--nonsense", 2, "Unexpected argument '--nonsense'")]
        public async Task CommandLine(string argument, int expectedExitCode, string expected)
        {
            var (exitCode, output) = await RunAsync(argument);
            Assert.Equal(expectedExitCode, exitCode);
            Assert.Contains(expected, output);
        }

        [Fact]
        public async Task DeepRecursion_Works() =>
            Assert.Contains("= 50000", (await RunSourceAsync("fun count n = if n = 0 then 0 else 1 + count (n - 1);;\ncount 50000")).Output);

        [Theory]
        [MemberData(nameof(ExampleNames))]
        public async Task ExampleRuns(string name)
        {
            var (exitCode, output) = await Runs.Value[name];
            Assert.True(exitCode == 0, output);
            Assert.DoesNotContain("warning:", output);
        }

        [Theory]
        [InlineData("complex_demo.atto", "val m : float = 2.704")]
        [InlineData("egraph_latex_demo.atto", "3.0 \\cdot x^{2.0} + 2.0x")]
        [InlineData("math_demo.atto", "Everything is ok.")]
        [InlineData("monad_parser_demo.atto", "Parsed: count = 42")]
        [InlineData("monad_state_demo.atto", "First 10 Fibonacci numbers: [0 1 1 2 3 5 8 13 21 34 ]")]
        [InlineData("monad_writer_demo.atto", "factorial(5) = 120")]
        [InlineData("pipe_examples.atto", "val example7 : int = 20")]
        [InlineData("structure_fun_syntax_demo.atto", "val test5 : (float, float) = (0.6, 0.8)")]
        [InlineData("symcalc_demo.atto", "val s2 : string = \"3.0 * x ^ 2.0\"")]
        [InlineData("textio_demo.atto", "Demonstration Complete")]
        public async Task ExamplePrintsExpectedResult(string name, string expected)
        {
            var (_, output) = await Runs.Value[name];
            Assert.Contains(expected, output);
        }
    }
}
