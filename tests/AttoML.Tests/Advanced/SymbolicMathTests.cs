using System.IO;
using System.Linq;
using Xunit;
using AttoML.Core.Parsing;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Advanced
{
    /// <summary>Precedence, simplification and optimization of symbolic expressions. See also examples/math_demo.atto.</summary>
    public class SymbolicMathTests : AttoMLTestBase
    {
        private static readonly string Prelude = string.Join("\n",
            new[] { "SymCalc", "EGraph", "LaTeXRewrite", "LaTeX" }.Select(f =>
                File.ReadAllText(Path.Combine(System.AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AttoML.Interpreter", "Prelude", f + ".atto"))));

        private string Run(string src)
        {
            var (_, ev, expr, _) = CompileAndInitialize(Prelude + "\n" + src);
            return Assert.IsType<StringVal>(ev.Eval(expr!, ev.GlobalEnv)).Value;
        }

        [Theory]
        [InlineData("a - (b - c)", "a - (b - c)")]
        [InlineData("a - (b + c)", "a - (b + c)")]
        [InlineData("a - b - c", "a - b - c")]
        [InlineData("a / (b * c)", "a / (b * c)")]
        [InlineData("a / b / c", "a / b / c")]
        [InlineData("(a ^ b) ^ c", "(a ^ b) ^ c")]
        [InlineData("a ^ b ^ c", "a ^ b ^ c")]
        [InlineData("sin(a + b)", "sin(a + b)")]
        // the sign applies to the power, but an argument without parentheses is just the next operand
        [InlineData("-a ^ b", "-1.0 * a ^ b")]
        [InlineData("(-a) ^ b", "(-1.0 * a) ^ b")]
        [InlineData("a ^ -b", "a ^ (-1.0 * b)")]
        [InlineData("sin a ^ b", "sin(a) ^ b")]
        public void ToString_KeepsTheMeaning(string text, string expected)
        {
            Assert.Equal(expected, Run($"SymCalc.toString (SymCalc.parse \"{text}\")"));
        }

        [Theory]
        [InlineData("2 ^ 3", "8.0")]
        [InlineData("(0 - 2) ^ 3", "-8.0")]
        [InlineData("(0 - 2) ^ 0.5", "(-2.0) ^ 0.5")] // no real result
        [InlineData("x ^ 0", "1.0")]
        [InlineData("sin(x) - sin(x)", "0.0")]
        [InlineData("x - y", "x - y")]
        [InlineData("0.00001 * 1", "1E-05")]
        public void Simplify(string text, string expected)
        {
            Assert.Equal(expected, Run($"SymCalc.parseSimplifyToString \"{text}\""));
        }

        [Theory]
        [InlineData("x ^ 2 * x ^ 3", "x^{5.0}")]
        [InlineData("(x ^ 2) ^ 3", "x^{6.0}")]
        [InlineData("2 * x + 3 * x", "5.0x")]
        [InlineData("1 / x ^ 2", "\\frac{1.0}{x^{2.0}}")] // not x^{-2.0}
        [InlineData("y * 2 + -y", "y")] // has endless rewrites, so this needs the size limit
        public void OptimizeForLatex(string text, string expected)
        {
            Assert.Equal(expected, Run($"LaTeX.formatOptimized (\"{text}\", 10)"));
        }

        [Theory]
        [InlineData("match [Some 1, None] with Some x :: rest -> (x, List.length rest) | _ -> (0, 0) end")]
        [InlineData("match Some [1, 2] with Some (x :: rest) -> (x, List.length rest) | _ -> (0, 0) end")]
        public void ConstructorPattern_BindsTighterThanCons(string src)
        {
            var (_, ev, expr, _) = CompileAndInitialize(src);
            Assert.Equal("(1, 1)", ev.Eval(expr!, ev.GlobalEnv).ToString());
            // Printing keeps the difference
            Assert.Contains(src.Contains("Some (") ? "Some (x :: rest)" : "Some x :: rest", AstPrinter.Print(expr!));
        }
    }
}
