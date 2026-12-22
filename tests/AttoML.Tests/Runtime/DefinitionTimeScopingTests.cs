using Xunit;
using AttoML.Core;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Runtime
{
    /// <summary>Functions use the names that were in scope where they were defined.</summary>
    public class DefinitionTimeScopingTests : AttoMLTestBase
    {
        // Compiles and runs each input in turn against the same state, as the REPL does
        private string RunSession(params string[] inputs)
        {
            var (fe, ev, _, _) = CompileAndInitialize("0");
            Value? result = null;
            foreach (var input in inputs)
            {
                var (decls, mods, expr, _) = fe.Compile(input);
                ev.LoadModules(mods);
                ev.ApplyOpen(decls);
                fe.InferTopVals(mods, decls);
                result = ev.ApplyValDecls(decls);
                if (expr != null) result = ev.Eval(expr, ev.GlobalEnv);
            }
            return result!.ToString()!;
        }

        [Theory]
        // val holding a function
        [InlineData("2", "val x = 1", "val f = fun y -> x + y", "val x = 100", "f 1")]
        // fun
        [InlineData("2", "val x = 1", "fun f y = x + y", "val x = 100", "f 1")]
        // second parameter of a curried function
        [InlineData("3", "val x = 1", "fun f y z = x + y + z", "val g = f 1", "val x = 100", "g 1")]
        // function nested in a let
        [InlineData("2", "val x = 1", "val f = let k = 0 in fun y -> x + y + k", "val x = 100", "f 1")]
        // a different type, which used to break type safety
        [InlineData("2", "val x = 1", "val f = fun y -> x + y", "val x = \"s\"", "f 1")]
        // a function used by another function
        [InlineData("11", "fun g x = x + 1", "fun f x = g x", "fun g x = x * 1000", "f 10")]
        // new definitions see the new value
        [InlineData("101", "val x = 1", "val x = 100", "fun f y = x + y", "f 1")]
        // all in one input
        [InlineData("2", "val x = 1;; val f = fun y -> x + y;; val x = 100;; f 1")]
        // a member brought in by open
        [InlineData("2", "structure M = { val x = 1 }\nopen M\nfun f y = x + y;; val x = 100;; f 1")]
        public void RedefiningANameKeepsEarlierFunctions(string expected, params string[] inputs)
        {
            Assert.Equal(expected, RunSession(inputs));
        }

        [Theory]
        [InlineData("120", "fun fact n = if n = 0 then 1 else n * fact (n - 1)", "fact 5")]
        [InlineData("10", "fun sum xs acc = match xs with [] -> acc | h::t -> sum t (acc + h) end", "sum [1, 2, 3, 4] 0")]
        [InlineData("6", "fun gcd (a, b) = if b = 0 then a else gcd (b, a mod b)", "gcd (54, 24)")]
        // calls itself, not the previous definition
        [InlineData("100", "fun f n = n", "fun f n = if n = 0 then 100 else f (n - 1)", "f 3")]
        // keeps calling itself after the name is reused
        [InlineData("120", "fun fact n = if n = 0 then 1 else n * fact (n - 1)", "val old = fact", "fun fact n = 0", "old 5")]
        [InlineData("7", "fun loop n = if n = 0 then 7 else loop (n - 1)", "loop 200000")]
        public void TopLevelFunIsRecursive(string expected, params string[] inputs)
        {
            Assert.Equal(expected, RunSession(inputs));
        }

        [Fact]
        public void ValIsNotRecursiveAndSeesThePreviousDefinition()
        {
            Assert.Equal("11", RunSession("val f = fun x -> x", "val f = fun x -> f x + 1", "f 10"));
        }

        [Fact]
        public void RecursiveCallMustMatchTheDefinition()
        {
            Assert.Throws<TypeException>(() => RunSession("fun f x = if x = 0 then 0 else f \"a\""));
        }

        [Fact]
        public void StructureMembersStillReachLaterMembers()
        {
            Assert.Equal("12", RunSession("structure M = { fun f x = g x, val h = fun x -> g x, fun g x = x + 1 }\nM.f 5 + M.h 5"));
        }

        [Fact]
        public void StructureCanRaiseAnExceptionFromTheSameSource()
        {
            Assert.Equal("7", RunSession("exception E of int\nstructure M = { fun f x = raise (E x) }\n(M.f 7) handle E n -> n"));
        }

        [Fact]
        public void CapturedEnvironmentIgnoresLaterWrites()
        {
            var env = new Env();
            env.Set("x", new IntVal(1));
            var captured = env.Capture();
            env.Set("x", new IntVal(2));
            Assert.True(captured.TryGet("x", out var v));
            Assert.Equal("1", v.ToString());
        }
    }
}
