using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AttoML.Core;
using AttoML.Interpreter;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Runtime
{
    /// <summary>Inputs that follow each other, and what is left after an error.</summary>
    public class SessionTests : AttoMLTestBase
    {
        private readonly Session _session = new();

        private string Run(string source) => RunProgram(source, _session).Last();

        [Fact]
        public void FailedVal_KeepsTheOldValueAndType()
        {
            Run("val x = 1");
            Assert.Throws<AttoException>(() => Run("val x = \"a\" ^ raise Div".Replace("raise Div", "(raise Div)")));
            Assert.Equal("val it : int = 2", Run("x + 1"));
        }

        [Fact]
        public void FailedStructure_KeepsTheOldOne()
        {
            Run("structure M = { val x = 1 }\nM.x");
            Assert.Throws<AttoException>(() => Run("structure M = { val x = \"a\" ^ (raise Div) }\nM.x"));
            Assert.Equal("val it : int = 2", Run("M.x + 1"));
        }

        [Fact]
        public void TypeErrorInAVal_DefinesNothingFromThatInput()
        {
            Assert.Throws<TypeException>(() => Run("structure M = { val x = 1 }\ndatatype t = A\nval y = 1 + \"a\""));
            Assert.Throws<TypeException>(() => Run("M.x"));
            Assert.Throws<TypeException>(() => Run("A"));
        }

        [Fact]
        public void ValuesBeforeAnException_Remain()
        {
            var seen = new List<string>();
            Assert.Throws<AttoException>(() => _session.Run("val a = 1\nval b = 1 div 0\nval c = 3", (name, _, _) => seen.Add(name)));
            Assert.Equal(new[] { "a" }, seen);
            Assert.Equal("val it : int = 1", Run("a"));
            Assert.Throws<TypeException>(() => Run("b"));
        }

        [Theory]
        [InlineData("val x = 1\nval y = = 2", 2, 9)]
        [InlineData("val x = 1\nval y = x + \"a\"", 2, 13)]
        [InlineData("val x : string = 1", 1, 18)]
        [InlineData("foo", 1, 1)]
        [InlineData("1 +\n  \"abc", 2, 3)]
        [InlineData("match 1 with\n  1 -> 2\n| \"a\" -> 3\nend", 3, 3)]
        [InlineData("structure M = {\n  fun f x = x + 1,\n  val y = f true\n}", 3, 13)]
        [InlineData("99999999999", 1, 1)]
        public void Errors_SayWhereTheyAre(string source, int line, int column)
        {
            var ex = Assert.ThrowsAny<AttoMLException>(() => Run(source));
            Assert.StartsWith($"line {line}, column {column}: ", ex.Describe(source));
        }

        [Theory]
        [InlineData("match (1, 2) with (x, x) -> x end")]
        [InlineData("{a = 1, a = 2}")]
        [InlineData("match {a = 1} with {a = x, a = y} -> x end")]
        [InlineData("fun f x x = x")]
        [InlineData("fun f x (y, x) = x")]
        [InlineData("datatype t = A | A of int")]
        [InlineData("structure M = { val x = 1, val x = 2 }")]
        [InlineData("\"abc")]
        [InlineData("(* abc")]
        public void MistakesThatWereAccepted_AreErrors(string source) => Assert.ThrowsAny<AttoMLException>(() => Run(source));

        [Fact]
        public void DecimalPoint_DoesNotDependOnTheCulture()
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("da-DK");
                Assert.Equal("val it : (float, float) = (1.5, -2.5)", Run("(1.5, -2.5)"));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        [Theory]
        [InlineData("1.5e3", "1500")]
        [InlineData("1e2", "100")]
        [InlineData("25E-1", "2.5")]
        [InlineData("1e+2", "100")]
        public void Exponents(string source, string expected) => Assert.Equal($"val it : float = {expected}", Run(source));
    }
}
