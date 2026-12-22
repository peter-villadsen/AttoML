using Xunit;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Runtime
{
    /// <summary>
    /// Iteration counts here are far beyond what the host stack could hold, so losing
    /// tail-call elimination crashes the test host instead of failing an assertion.
    /// </summary>
    public class TailCallTests : AttoMLTestBase
    {
        private Value Run(string src)
        {
            var (_, ev, expr, _) = CompileAndInitialize(src);
            return ev.Eval(expr!, ev.GlobalEnv);
        }

        [Theory]
        // if, with a curried accumulator
        [InlineData("let rec loop n = fun acc -> if n = 0 then acc else loop (n - 1) (acc + 1) in loop 200000 0", 200000)]
        // match branch
        [InlineData("let rec loop n = match n with 0 -> 7 | _ -> loop (n - 1) end in loop 200000", 7)]
        // tuple pattern
        [InlineData("let rec loop p = match p with (0, acc) -> acc | (n, acc) -> loop (n - 1, acc + 1) end in loop (200000, 0)", 200000)]
        // let body
        [InlineData("let rec loop n = if n = 0 then 7 else let m = n - 1 in loop m in loop 200000", 7)]
        // let rec body
        [InlineData("let rec loop n = if n = 0 then 7 else let rec dec x = x - 1 in loop (dec n) in loop 200000", 7)]
        // unknown function called through a parameter
        [InlineData("let apply = fun f -> fun x -> f x in let rec loop n = if n = 0 then 7 else apply loop (n - 1) in loop 200000", 7)]
        public void TailCallsUseConstantStack(string src, int expected)
        {
            Assert.Equal(expected, Assert.IsType<IntVal>(Run(src)).Value);
        }

        [Fact]
        public void HandlerBranchIsATailPosition()
        {
            var v = Run("let rec loop n = if n = 0 then 7 else ((1 div 0) handle Div -> loop (n - 1)) in loop 5000");
            Assert.Equal(7, Assert.IsType<IntVal>(v).Value);
        }

        [Fact]
        public void ShortCircuitOperatorsAreTailPositions()
        {
            var v = Run("let rec loop n = (n = 0) orelse (loop (n - 1)) in loop 200000");
            Assert.True(Assert.IsType<BoolVal>(v).Value);
        }

        [Fact]
        public void MutualTailCallsUseConstantStack()
        {
            var v = Run(@"
structure Parity = {
    fun isEven n = if n = 0 then true else isOdd (n - 1),
    fun isOdd n = if n = 0 then false else isEven (n - 1)
}
Parity.isEven 200001");
            Assert.False(Assert.IsType<BoolVal>(v).Value);
        }

        [Fact]
        public void NonTailRecursionStillReturnsCorrectResult()
        {
            var v = Run("let rec sum n = if n = 0 then 0 else n + sum (n - 1) in sum 500");
            Assert.Equal(125250, Assert.IsType<IntVal>(v).Value);
        }

        [Fact]
        public void HandlerOnlyCoversItsOwnExpression()
        {
            // The handler body runs outside the handler, so its own exception must escape to the outer one
            var v = Run("((1 div 0) handle Div -> (2 div 0)) handle Div -> 9");
            Assert.Equal(9, Assert.IsType<IntVal>(v).Value);
        }
    }

    public class EnvTests : AttoMLTestBase
    {
        private static int Get(Env env, string name)
        {
            Assert.True(env.TryGet(name, out var v));
            return Assert.IsType<IntVal>(v).Value;
        }

        [Fact]
        public void CloneIsIsolatedInBothDirections()
        {
            var original = new Env();
            original.Set("x", new IntVal(1));
            var clone = original.Clone();
            original.Set("x", new IntVal(2));
            clone.Set("y", new IntVal(3));

            Assert.Equal(2, Get(original, "x"));
            Assert.Equal(1, Get(clone, "x"));
            Assert.False(original.TryGet("y", out _));
        }

        [Fact]
        public void ExtendShadowsWithoutChangingParent()
        {
            var parent = new Env();
            parent.Set("x", new IntVal(1));
            var child = parent.Extend("x", new IntVal(2));

            Assert.Equal(2, Get(child, "x"));
            Assert.Equal(1, Get(parent, "x"));
        }

        [Fact]
        public void SetReplacesALocalBinding()
        {
            var env = new Env().Extend("x", new IntVal(1));
            env.Set("x", new IntVal(2));
            Assert.Equal(2, Get(env, "x"));
        }

        [Theory]
        [InlineData("let x = 1 in let f = fun y -> x + y in let x = 100 in f 1", 2)]
        [InlineData("let x = 1 in (match (5, 6) with (x, 7) -> x | (_, y) -> x + y end)", 7)]
        [InlineData("let rec f f = f + 1 in f 1", 2)]
        public void ScopingIsLexical(string src, int expected)
        {
            var (_, ev, expr, _) = CompileAndInitialize(src);
            Assert.Equal(expected, Assert.IsType<IntVal>(ev.Eval(expr!, ev.GlobalEnv)).Value);
        }
    }
}
