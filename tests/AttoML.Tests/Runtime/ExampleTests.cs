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

        [Theory]
        [MemberData(nameof(ExampleNames))]
        public async Task ExampleRuns(string name)
        {
            var (exitCode, output) = await Runs.Value[name];
            Assert.True(exitCode == 0, output);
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
