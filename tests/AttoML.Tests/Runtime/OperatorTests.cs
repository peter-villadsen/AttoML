using System.Linq;
using AttoML.Core;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Runtime
{
    /// <summary>What the operators compute, including the edge cases.</summary>
    public class OperatorTests : AttoMLTestBase
    {
        private static string Result(string source) => RunProgram(source).Last();

        private static string Raised(string source) => Assert.IsType<AdtVal>(Assert.Throws<AttoException>(() => RunProgram(source)).Exn).Ctor;

        [Theory]
        // As in Standard ML: rounds down, and the remainder has the sign of the divisor
        [InlineData("(7 div 2, 7 mod 2)", "(3, 1)")]
        [InlineData("(-7 div 2, -7 mod 2)", "(-4, 1)")]
        [InlineData("(7 div -2, 7 mod -2)", "(-4, -1)")]
        [InlineData("(-7 div -2, -7 mod -2)", "(3, -1)")]
        [InlineData("(-6 div 2, -6 mod 2)", "(-3, 0)")]
        [InlineData("(-7I div 2I, -7I mod 2I)", "(-4I, 1I)")]
        [InlineData("(7I div -2I, 7I mod -2I)", "(-4I, -1I)")]
        [InlineData("(IntInf.div (-7I) 2I, IntInf.mod (-7I) 2I)", "(-4I, 1I)")]
        [InlineData("(-7 / 2, -7I / 2I, -7.0 / 2.0)", "(-4, -4I, -3.5)")]
        [InlineData("-2147483648 mod -1", "0")]
        public void Division(string source, string expected) => Assert.EndsWith(" = " + expected, Result(source));

        [Theory]
        [InlineData("2147483647 + 1")]
        [InlineData("-2147483648 - 1")]
        [InlineData("65536 * 65536")]
        [InlineData("-2147483648 div -1")]
        [InlineData("-(-2147483648)")]
        [InlineData("IntInf.toInt 2147483648I")]
        [InlineData("let rec fac n = if n = 0 then 1 else n * fac (n - 1) in fac 13")]
        public void IntegerOverflow_Raises(string source) => Assert.Equal("Overflow", Raised(source));

        [Theory]
        [InlineData("2147483646 + 1", "2147483647")]
        [InlineData("-2147483647 - 1", "-2147483648")]
        [InlineData("46340 * 46340", "2147395600")]
        [InlineData("2147483647I + 1I", "2147483648I")]
        public void ResultsThatJustFit(string source, string expected) => Assert.EndsWith(" = " + expected, Result(source));

        [Theory]
        [InlineData("let x = 3 in -x", "-3")]
        [InlineData("let x = 1.5 in -x", "-1.5")]
        [InlineData("let x = 3I in - x", "-3I")]
        [InlineData("let x = 3 in 1 - -x", "4")]
        [InlineData("let x = 3 in - -x", "3")]
        [InlineData("let f = fun x -> x + 1 in -f 3", "-4")]
        [InlineData("let x = 3 in -x * 2", "-6")]
        [InlineData("let x = 3 in -(x + 1)", "-4")]
        [InlineData("-2147483648", "-2147483648")]
        public void UnaryMinus(string source, string expected) => Assert.EndsWith(" = " + expected, Result(source));

        [Theory]
        [InlineData("1 < 1", false)]
        [InlineData("1 <= 1", true)]
        [InlineData("1 > 1", false)]
        [InlineData("1 >= 1", true)]
        [InlineData("2I >= 3I", false)]
        [InlineData("\"a\" < \"b\"", true)]
        [InlineData("\"b\" <= \"a\"", false)]
        [InlineData("\"Z\" < \"a\"", true)] // by character code, not by alphabet
        [InlineData("let nan = 0.0 / 0.0 in nan <= nan orelse nan >= nan orelse nan < nan orelse nan > nan", false)]
        public void Comparison(string source, bool expected) => Assert.EndsWith(expected ? " = true" : " = false", Result(source));

        [Theory]
        [InlineData("<")]
        [InlineData("<=")]
        [InlineData(">")]
        [InlineData(">=")]
        [InlineData("+")]
        [InlineData("=")]
        public void Operands_AreEvaluatedOnce_FromLeftToRight(string op)
        {
            var file = System.IO.Path.GetTempFileName();
            try
            {
                var path = file.Replace("\\", "/");
                RunProgram($@"
                    fun log n = let out = TextIO.openAppend ""{path}"" in
                                let _ = TextIO.output out (String.ofInt n) in
                                let _ = TextIO.closeOut out in n;;
                    log 1 {op} log 2");
                Assert.Equal("12", System.IO.File.ReadAllText(file));
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }

        [Theory]
        [InlineData("structure List = { fun append x y = 0, fun cons x y = 0 }\n([1] @ [2], 1 :: [2])", "([1, 2], [1, 2])")]
        [InlineData("structure String = { fun concat x y = 0 }\n\"a\" ^ \"b\"", "\"ab\"")]
        [InlineData("structure Base = { fun add x y = 99, fun eq x y = 99 }\n(1 + 1, 1 = 1)", "(2, true)")]
        [InlineData("let List = {append = 1} in [1] @ [2]", "[1, 2]")]
        [InlineData("let Base = {add = 1} in 1 + 2", "3")]
        [InlineData("structure List = { fun append x y = 0 }\nList.append 1 2", "0")]
        public void Operators_DoNotUseDefinitionsOfTheProgram(string source, string expected) => Assert.EndsWith(" = " + expected, Result(source));

        [Theory]
        [InlineData("fun a -> fun b -> a <= b", "'ord -> 'ord -> bool")]
        [InlineData("fun a -> fun b -> a < b andalso b = a", "'ord -> 'ord -> bool")]
        [InlineData("fun a -> fun b -> (a < b, a + b)", "'num -> 'num -> (bool, 'num)")]
        [InlineData("fun a -> fun b -> a div b", "'integral -> 'integral -> 'integral")]
        [InlineData("fun a -> fun b -> (a div b) + a", "'integral -> 'integral -> 'integral")]
        [InlineData("fun a -> -a", "'num -> 'num")]
        [InlineData("fun a -> fun b -> (a < a, b mod b)", "'ord -> 'integral -> (bool, 'integral)")]
        public void Types(string source, string type) => Assert.Contains($" : {type} = ", Result(source));

        [Theory]
        [InlineData("1.0 div 2.0", "an integer")]
        [InlineData("-\"a\"", "a number (")]
        [InlineData("true < false", "a number or a string")]
        [InlineData("[1] < [2]", "a number or a string")]
        [InlineData("(fun a -> fun b -> (a div b, a + 1.0)) 1", "")]
        public void WrongOperands_AreTypeErrors(string source, string message) =>
            Assert.Contains(message, Assert.Throws<TypeException>(() => RunProgram(source)).Message);
    }
}
