using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using Xunit;
using AttoML.Core;
using AttoML.Core.Parsing;

namespace AttoML.Tests.Features
{
    public class TopLevelExpressionTests : AttoMLTestBase
    {
        // Runs the real interpreter, since what matters is what the user sees
        private static string[] RunInterpreter(string? file, string? stdin)
        {
            var psi = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "AttoML.Interpreter.dll"));
            if (file != null) psi.ArgumentList.Add(file);
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(stdin);
            process.StandardInput.Close();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Interpreter timed out");
            }
            return stdout.Result.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l != "").Append("exit " + process.ExitCode).ToArray();
        }

        private static string[] RunFile(string source)
        {
            var file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, source);
                return RunInterpreter(file, null);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public void FileEvaluatesEveryExpressionInSourceOrder()
        {
            var output = RunFile("let x = 1 in x\nlet y = 2 in y\nval z = 3\nif z = 3 then \"yes\" else \"no\"\nval w = 4");
            Assert.Equal(new[]
            {
                "val it : int = 1", "val it : int = 2", "val z : int = 3", "val it : string = \"yes\"", "val w : int = 4", "val it : int = 4", "exit 0"
            }, output);
        }

        [Fact]
        public void SideEffectsAndResultsAreInterleaved()
        {
            var output = RunFile("TextIO.print \"a\\n\";;\nval x = 1;;\nTextIO.print \"b\\n\";;\nx");
            Assert.Equal(new[] { "a", "val it : unit = ()", "val x : int = 1", "b", "val it : unit = ()", "val it : int = 1", "exit 0" }, output);
        }

        [Fact]
        public void ItRefersToThePreviousExpression()
        {
            Assert.Equal(new[] { "val it : int = 1", "val it : bool = true", "val it : string = \"ok\"", "exit 0" },
                RunFile("1;;\nit = 1;;\nif it then \"ok\" else \"bad\""));
        }

        [Fact]
        public void TypeErrorInAnEarlierExpressionIsReportedBeforeAnythingRuns()
        {
            var output = RunFile("TextIO.print \"ran\";;\n1 + \"a\";;\n2");
            Assert.DoesNotContain(output, l => l.Contains("ran"));
            Assert.NotEqual("exit 0", output[^1]);
        }

        [Fact]
        public void EarlierResultsArePrintedWhenALaterExpressionFails()
        {
            var output = RunFile("1;;\n1 div 0;;\n2");
            Assert.Equal("val it : int = 1", output[0]);
            Assert.NotEqual("exit 0", output[^1]);
        }

        [Fact]
        public void ReplAcceptsSeveralExpressionsOnOneLine()
        {
            var output = string.Join("\n", RunInterpreter(null, "1;; 2\nit + 1\n\"a;;b\"\n(1 +\n2)\n;;\n"));
            Assert.Contains("val it : int = 1\nval it : int = 2", output);
            Assert.Contains("val it : int = 3\n>> val it : string = \"a;;b\"", output);
            Assert.DoesNotContain("error", output);
        }

        [Fact]
        public void OnlyTheFinalExpressionIsSeparated()
        {
            var (decls, _, expr, type) = new Frontend().Compile("1;;\n\"two\";;\n3.0");
            Assert.Equal(2, decls.OfType<ExprDecl>().Count());
            Assert.IsType<FloatLit>(expr);
            Assert.Equal("float", type!.ToString());
        }

        [Fact]
        public void ExpressionBeforeAValDoesNotRunAfterIt()
        {
            var (decls, _, expr, _) = new Frontend().Compile("1 + 1\nval x = 2");
            Assert.Null(expr);
            Assert.IsType<ExprDecl>(decls[0]);
            Assert.IsType<ValDecl>(decls[1]);
        }

        [Theory]
        [InlineData("val x = Base.not true;;\nx", 1)] // would otherwise parse as (Base.not true) x
        [InlineData(";;", 0)]
        [InlineData("1;;;;", 0)]
        public void SeparatorEndsDeclarations(string source, int declCount)
        {
            Assert.Equal(declCount, new Frontend().Compile(source).decls.Count);
        }

        [Fact]
        public void SeparatorInsideAnExpressionIsAnError()
        {
            Assert.Throws<ParseException>(() => new Frontend().Compile("(1 + ;; 2)"));
        }
    }
}
