using System.Linq;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Runtime
{
    /// <summary>Everything that can go wrong in a well-typed program is an exception that the program can handle.</summary>
    public class BuiltInExceptionTests : AttoMLTestBase
    {
        [Theory]
        [InlineData("List.head []", "Fail _")]
        [InlineData("List.tail []; ", "Fail _")]
        [InlineData("String.toInt \"x\"", "Fail _")]
        [InlineData("String.toInt \"99999999999\"", "Fail _")]
        [InlineData("String.toFloat \"x\"", "Fail _")]
        [InlineData("String.implode [\"ab\"]", "Fail _")]
        [InlineData("String.sub \"abc\" 3", "Subscript")]
        [InlineData("String.sub \"abc\" (-1)", "Subscript")]
        [InlineData("String.substring \"abc\" 1 3", "Subscript")]
        [InlineData("String.substring \"abc\" 1 2147483647", "Subscript")]
        [InlineData("match 1 with 2 -> 2 end", "Match _")]
        [InlineData("IntInf.toInt 99999999999I", "Overflow")]
        [InlineData("IntInf.pow 2I (-1)", "Domain")]
        [InlineData("1I div 0I", "Div")]
        [InlineData("IntInf.mod 1I 0I", "Div")]
        [InlineData("Math.sqrt (-1.0)", "Domain")]
        [InlineData("TextIO.openIn \"no/such/file\"", "Io _")]
        [InlineData("TextIO.openOut \"no/such/folder/file\"", "Io _")]
        [InlineData("Http.get \"not a url\"", "Http _")]
        [InlineData("let rec f n = 1 + f n in f 0", "Fail _")]
        public void CanBeHandledByName(string expression, string pattern)
        {
            var source = $"(let _ = ({expression.TrimEnd(' ', ';')}) in \"no exception\") handle {pattern} -> \"handled\"";
            Assert.Equal("val it : string = \"handled\"", RunProgram(source).Last());
        }

        [Theory]
        [InlineData("IntInf.compare 1I 2I", "LESS")]
        [InlineData("IntInf.compare 2I 2I", "EQUAL")]
        [InlineData("IntInf.compare 3I 2I", "GREATER")]
        public void ComparisonResult_CanBeMatched(string source, string constructor) =>
            Assert.EndsWith(" = 1", RunProgram($"match {source} with {constructor} -> 1 | _ -> 0 end").Last());

        [Fact]
        public void DeclaringABuiltInExceptionAgain_IsHarmless() =>
            Assert.EndsWith(" = 1", RunProgram("exception Io of string\n(let _ = TextIO.openIn \"no/such/file\" in 0) handle Io _ -> 1").Last());

        [Fact]
        public void MatchException_DescribesTheValueAndTheCases()
        {
            var ex = Assert.Throws<AttoException>(() => RunProgram("match Some 1 with None -> 0 | Some -5 -> 1 end"));
            Assert.Contains("no case for <Some 1> in None | Some -5", ex.Message);
        }
    }
}
