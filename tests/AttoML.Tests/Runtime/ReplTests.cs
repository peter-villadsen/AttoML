using System.IO;
using AttoML.Interpreter;

namespace AttoML.Tests.Runtime
{
    /// <summary>How the prompt splits lines into inputs.</summary>
    public class ReplTests
    {
        // What the user sees, except for the text that they type
        internal static string Transcript(string input)
        {
            var output = new StringWriter { NewLine = "\n" };
            new Repl(new Session(), new StringReader(input), output).Run();
            return output.ToString();
        }

        [Theory]
        [InlineData("1 + 1\n", ">> val it : int = 2\n>> ")]
        [InlineData("match 1 with\n1 -> 2\nend\n", ">> .. .. val it : int = 2\n>> ")]
        [InlineData("fun f x =\nx + 1\nf 1\n", ">> .. val f : int -> int = <fun>\nval it : int -> int = <fun>\n>> val it : int = 2\n>> ")]
        [InlineData("\"(\"\n", ">> val it : string = \"(\"\n>> ")]
        [InlineData("1 (* a\nb *) + 1\n", ">> .. val it : int = 2\n>> ")]
        [InlineData("1 \\\n+ 1\n", ">> .. val it : int = 2\n>> ")]
        [InlineData("\n\n1\n", ">> >> >> val it : int = 1\n>> ")]
        [InlineData("(1 + 1))\n1\n", ">> error: line 1, column 8: Unexpected ')'\n>> val it : int = 1\n>> ")]
        [InlineData("(1 +\n;;\n2\n", ">> .. error: line 2, column 1: Unexpected end of input\n>> val it : int = 2\n>> ")]
        [InlineData("1 div 0\n2\n", ">> error: uncaught exception <Div>\n>> val it : int = 2\n>> ")]
        [InlineData("fun a n = b n and\nfun b n = n\na 1\n", ">> .. val a : 'a -> 'a = <fun>\nval b : 'a -> 'a = <fun>\nval it : 'a -> 'a = <fun>\n>> val it : int = 1\n>> ")]
        public void SplitsInput(string input, string expected) => Assert.Equal(expected, Transcript(input));
    }
}
