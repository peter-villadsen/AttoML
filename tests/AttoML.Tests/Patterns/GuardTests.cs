using System;
using Xunit;
using AttoML.Core;
using AttoML.Core.Parsing;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Patterns
{
    /// <summary>Guards: 'pattern when condition -> expression' in match and handle.</summary>
    public class GuardTests : AttoMLTestBase
    {
        private Value Run(string src)
        {
            var (_, ev, _, mods, expr, _) = CompileAndInitializeFull(src);
            ev.LoadExceptions(mods);
            return ev.Eval(expr!, ev.GlobalEnv);
        }

        private void AssertInt(int expected, string src) => Assert.Equal(expected, Assert.IsType<IntVal>(Run(src)).Value);

        [Theory]
        [InlineData(5, 1)]
        [InlineData(-5, -1)]
        [InlineData(0, 0)]
        public void Match_TakesTheFirstCaseWhoseGuardHolds(int n, int expected)
        {
            AssertInt(expected, $"match 0 + ({(n < 0 ? $"0 - {-n}" : n)}) with n when n > 0 -> 1 | n when n < 0 -> 0 - 1 | _ -> 0 end");
        }

        [Theory]
        // constructor payload, constructor without payload, tuple, cons, record
        [InlineData("match Some 3 with Some x when x > 5 -> 1 | Some x when x > 2 -> 2 | _ -> 3 end", 2)]
        [InlineData("match None with None when false -> 1 | None when true -> 2 | _ -> 3 end", 2)]
        [InlineData("match (2, 2) with (x, y) when x = y -> x | (x, y) -> 0 end", 2)]
        [InlineData("match [1, 2, 3] with x :: y :: _ when x > y -> 1 | x :: _ -> 2 | _ -> 3 end", 2)]
        [InlineData("match {a = 1, b = 2} with {a = x, b = y} when x + y = 3 -> y | _ -> 0 end", 2)]
        // both arrows, short-circuit operators, and a leading bar
        [InlineData("match 4 with | n when n > 0 andalso n < 5 => 2 | _ => 0 end", 2)]
        // a guard uses names from outside the match
        [InlineData("let limit = 10 in match 11 with n when n > limit -> 2 | _ -> 0 end", 2)]
        // a guard can itself contain a match or an if
        [InlineData("match 1 with n when match n with 1 -> true | _ -> false end -> 2 | _ -> 0 end", 2)]
        [InlineData("match 1 with n when if n = 1 then true else false -> 2 | _ -> 0 end", 2)]
        public void Match_AllowsGuardsOnAnyPattern(string src, int expected) => AssertInt(expected, src);

        [Fact]
        public void VariablesOfAnUntakenCase_AreNotVisibleLater()
        {
            AssertInt(1, "let x = 1 in match Some 9 with Some x when x > 100 -> x | _ -> x end");
        }

        [Fact]
        public void Guard_IsNotEvaluated_WhenThePatternDoesNotMatch()
        {
            AssertInt(0, "match 0 with 1 when (1 div 0) = 1 -> 1 | n -> n end");
        }

        [Fact]
        public void GuardsAfterTheTakenCase_AreNotEvaluated()
        {
            AssertInt(5, "match 5 with n when n > 0 -> n | n when (1 div 0) = 1 -> 0 | _ -> 0 end");
        }

        [Fact]
        public void Match_FailsWhenNoGuardHolds()
        {
            var ex = Assert.Throws<AttoException>(() => Run("match 5 with n when n > 10 -> n end"));
            Assert.Contains("n when ...", ex.Message);
        }

        [Fact]
        public void Handle_TakesTheFirstCaseWhoseGuardHolds()
        {
            const string raise = "exception Code of int\n(raise (Code 7)) handle ";
            AssertInt(2, raise + "Code n when n > 10 -> 1 | Code n when n > 5 -> 2 | Code n -> 3");
            AssertInt(3, raise + "Code n when n > 10 -> 1 | Code n -> 3");
        }

        [Fact]
        public void Handle_RaisesTheSameExceptionAgain_WhenNoGuardHolds()
        {
            const string inner = "exception Code of int\n((raise (Code 7)) handle Code n when n > 10 -> 0)";
            var ex = Assert.Throws<AttoException>(() => Run(inner));
            Assert.Equal("Code", Assert.IsType<AdtVal>(ex.Exn).Ctor);
            AssertInt(7, inner + " handle Code n -> n");
        }

        [Fact]
        public void ExceptionRaisedByAGuard_IsNotSwallowed()
        {
            AssertInt(9, "(match 0 with n when (1 div n) = 1 -> 1 | _ -> 2 end) handle Div -> 9");
            // It leaves the whole handle expression, replacing the exception that was being handled
            AssertInt(9, "exception Code of int\n((raise (Code 0)) handle Code n when (1 div n) = 1 -> 1 | Code n -> 2 | Div -> 3) handle Div -> 9");
        }

        [Theory]
        [InlineData("fun x -> match x with n when n -> 1 | _ -> 0 end", "bool -> int")]
        [InlineData("fun p -> fun x -> match x with y when p y -> [y] | _ -> [] end", "('a -> bool) -> 'a -> ['a]")]
        [InlineData("fun x -> fun y -> match x with z when z = y -> 1 | _ -> 0 end", "''a -> ''a -> int")]
        public void Guards_TakePartInTypeInference(string src, string expected)
        {
            var (_, _, _, type) = CompileAndInitialize(src);
            Assert.Equal(expected, AttoML.Core.Types.TypePrinter.Print(type!));
        }

        [Theory]
        [InlineData("match 1 with n when n -> 1 | _ -> 0 end")]
        [InlineData("match 1 with n when \"yes\" -> 1 | _ -> 0 end")]
        [InlineData("(1 div 0) handle Div when 1 -> 0")]
        [InlineData("match 1 with 1 when n > 0 -> 1 | n -> 0 end")] // n belongs to the other case
        public void Guards_WithTypeErrors_AreRejected(string src)
        {
            Assert.Throws<TypeException>(() => new Frontend().Compile(src));
        }

        [Theory]
        [InlineData("match 1 with n when -> 1 end")]
        [InlineData("match 1 with when n -> 1 end")]
        [InlineData("let when = 1 in 2")]
        public void MisplacedWhen_IsASyntaxError(string src)
        {
            Assert.Throws<ParseException>(() => new Frontend().Compile(src));
        }

        [Fact]
        public void StructureMemberUsedOnlyInAGuard_MayBeDefinedLater()
        {
            AssertInt(12, @"
                structure S = {
                    fun f n = match n with m when big m -> 1 | _ -> 2 end,
                    fun g n = (1 div 0) handle Div when big n -> 10 | _ -> 20,
                    fun big n = n > 100
                }
                S.f 5 + S.g 101");
        }

        [Fact]
        public void BranchOfAGuardedCase_IsATailPosition()
        {
            AssertInt(7, "let rec loop n = match n with m when m > 0 -> loop (m - 1) | _ -> 7 end in loop 200000");
        }

        [Fact]
        public void Guards_ArePrinted()
        {
            var (_, _, expr, _) = CompileAndInitialize("match true with b when b -> 1 | _ -> 0 end");
            Assert.Contains("b when b -> 1", AstPrinter.Print(expr!));
        }
    }
}
