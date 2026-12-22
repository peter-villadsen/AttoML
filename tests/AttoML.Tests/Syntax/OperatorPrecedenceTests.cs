using Xunit;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Syntax
{
    public class OperatorPrecedenceTests : AttoMLTestBase
    {
        private string Run(string src)
        {
            var (_, ev, expr, _) = CompileAndInitialize(src);
            return ev.Eval(expr!, ev.GlobalEnv).ToString()!;
        }

        [Theory]
        [InlineData("2 * 3 + 1", "7")]
        [InlineData("1 + 2 * 3", "7")]
        [InlineData("10 - 3 - 2", "5")]
        [InlineData("100 div 10 div 2", "5")]
        [InlineData("7 mod 4 + 1", "4")]
        [InlineData("1 + 2 < 4 andalso 5 >= 5", "true")]
        [InlineData("1 = 2 orelse 3 = 3", "true")]
        [InlineData("true orelse false andalso false", "true")]
        [InlineData("1 + 1 :: [2] @ [3]", "[2, 2, 3]")]
        [InlineData("1 + 2 |> (fun x -> x * 2)", "6")]
        [InlineData("5 |> (fun x -> x + 1) = 6", "true")]
        [InlineData("1 + 1 div 0 handle Div -> 42", "42")]
        [InlineData("2 - -3", "5")]
        [InlineData("-2 * 3", "-6")]
        [InlineData("(fun x -> x) (-1)", "-1")]
        [InlineData("4 -1", "3")]
        public void OperatorsFollowStandardPrecedence(string src, string expected)
        {
            Assert.Equal(expected, Run(src));
        }

        [Fact]
        public void DeclarationCanFollowAnOperatorExpression()
        {
            var (_, _, decls, _, _, _) = CompileAndInitializeFull("val a = 1 |> (fun x -> x)\nval b = 1 + 2\nexception E");
            Assert.Equal(3, decls.Count);
        }

        [Fact]
        public void FinalExpressionCanUseValDeclarations()
        {
            var (_, ev, decls, _, expr, type) = CompileAndInitializeFull("val a = 20\nval b = a + 1\nlet c = b in a + c");
            ev.ApplyValDecls(decls);
            Assert.Equal("int", type!.ToString());
            Assert.Equal("41", ev.Eval(expr!, ev.GlobalEnv).ToString());
        }

        [Fact]
        public void StructureMembersArePolymorphic()
        {
            Assert.Equal("(1, x)", Run("structure M = { fun id x = x }\n(M.id 1, M.id \"x\")").Replace("\"", ""));
        }
    }
}
