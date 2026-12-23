using System.Linq;
using AttoML.Core;
using AttoML.Core.Parsing;

namespace AttoML.Tests.Syntax
{
    public class FunctionSyntaxTests : AttoMLTestBase
    {
        private static string Result(string source) => RunProgram(source).Last();

        [Theory]
        [InlineData("fun f () = 1;;\nf ()", "1")]
        [InlineData("(fun () -> 1) ()", "1")]
        [InlineData("(fn () => 1) ()", "1")]
        [InlineData("fun f [x, y] = x + y;;\nf [1, 2]", "3")]
        [InlineData("fun f {x = a} b = a + b;;\nf {x = 1} 2", "3")]
        [InlineData("fun f (a, b) (c, d) = a + d;;\nf (1, 2) (3, 4)", "5")]
        [InlineData("fun f _ _ = 1;;\nf 2 3", "1")]
        [InlineData("structure M = { fun f () x = x }\nM.f () 1", "1")]
        [InlineData("let add x y = x + y in add 1 2", "3")]
        [InlineData("let rec sum n acc = if n = 0 then acc else sum (n - 1) (acc + n) in sum 4 0", "10")]
        [InlineData("let rec f () = 1 in f ()", "1")]
        [InlineData("let [a, b] = [1, 2] in a + b", "3")]
        [InlineData("match -1 with -1 -> \"minus\" | _ -> \"other\" end", "\"minus\"")]
        [InlineData("match Some (-1.5) with Some -1.5 -> 1 | _ -> 0 end", "1")]
        [InlineData("match () with () -> 1 end", "1")]
        public void Works(string source, string expected) => Assert.EndsWith(" = " + expected, Result(source));

        private const string EvenOdd = "fun even n = if n = 0 then true else odd (n - 1) and odd n = if n = 0 then false else even (n - 1)";

        [Theory]
        [InlineData("(even 10, odd 10)", "(true, false)")]
        [InlineData("even 100001", "false")] // tail calls
        public void FunctionsJoinedByAnd_CanCallEachOther(string call, string expected) =>
            Assert.EndsWith(" = " + expected, Result($"{EvenOdd};;\n{call}"));

        [Fact]
        public void FunctionsJoinedByAnd_AreListedInOrder() => Assert.Equal(
            new[] { "val even : int -> bool = <fun>", "val odd : int -> bool = <fun>", "val it : int -> bool = <fun>" }, RunProgram(EvenOdd));

        [Fact]
        public void FunctionsJoinedByAnd_ArePolymorphicForEachOther() => Assert.Equal(
            "val pair : (int, string) = (1, \"a\")",
            RunProgram("fun both u = (id 1, id \"a\") and id x = x;;\nval pair = both ()")[2]);

        [Fact]
        public void LaterRedefinition_DoesNotChangeTheGroup() =>
            Assert.EndsWith(" = true", Result($"{EvenOdd};;\nfun odd n = false;;\neven 2"));

        [Fact]
        public void EqualityAfterAnd_BelongsToTheNextFunction() => // as in Standard ML
            Assert.EndsWith(" = (true, 3)", Result("fun f x = not x and g x = x + 1;;\n(f false, g 2)"));

        [Theory]
        [InlineData("(true and false)", "andalso")]
        [InlineData("val x = true and false", "andalso")]
        [InlineData("if true and false then 1 else 2", "andalso")]
        [InlineData("fun f x = x and false", "andalso")]
        [InlineData("fun f x y = x and y", "andalso")]
        [InlineData("fun f x y z = x and y z", "andalso")]
        [InlineData("true or false", "orelse")]
        public void AndAndOr_AreNotBooleanOperators(string source, string hint) =>
            Assert.Contains($"the Boolean operator is '{hint}'", Assert.ThrowsAny<AttoMLException>(() => RunProgram(source)).Message, System.StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void TheSameNameTwiceInAGroup_IsAnError() =>
            Assert.Throws<ParseException>(() => RunProgram("fun f x = 1 and f x = 2"));

        [Fact]
        public void PrintedGroup_CanBeParsedAgain()
        {
            var printed = AstPrinter.Print(Frontend.Parse(EvenOdd).decls[0]);
            Assert.StartsWith("fun even n = ", printed);
            Assert.Equal(printed, AstPrinter.Print(Frontend.Parse(printed).decls[0]));
        }

        // What the printer writes means the same when it is parsed again
        [Theory]
        [InlineData("match f x with Some -1 when b -> 1 | y :: _ -> (match y with 2I -> \"a\\\"\\n\" | _ -> \"\" end) end")]
        [InlineData("(f (-1) (g x)) handle Fail m -> (h handle Div -> 0) | _ -> -2.5e-7")]
        [InlineData("let rec f x y = if x < y then f (x + 1) y else {a = [x, 1], b = (y, ())} in (fun z -> z) f")]
        [InlineData("(raise Div) + (if a then 1 else 2)")]
        public void PrintedExpressions_CanBeParsedAgain(string source)
        {
            var printed = AstPrinter.Print(Frontend.Parse(source).expr!);
            Assert.Equal(printed, AstPrinter.Print(Frontend.Parse(printed).expr!));
        }
    }
}
