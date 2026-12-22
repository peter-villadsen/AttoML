using AttoML.Core.Types;
using Xunit;

namespace AttoML.Tests.Modules
{
    public class ResultTests : AttoMLTestBase
    {
        [Theory]
        [InlineData("Ok 1", "(int, 'a) result", "<Ok 1>")]
        [InlineData("Error \"bad\"", "('a, string) result", "<Error \"bad\">")]
        [InlineData("[Ok 1, Error \"bad\"]", "[(int, string) result]", "[<Ok 1>, <Error \"bad\">]")]
        [InlineData("Result.map (fun x -> x ^ \"!\") (Ok \"a\")", "(string, 'a) result", "<Ok \"a!\">")]
        [InlineData("Result.mapError String.size (Error \"bad\")", "('a, int) result", "<Error 3>")]
        [InlineData("Result.bind (fun x -> if x > 0 then Ok 1.5 else Error \"negative\") (Ok 0)", "(float, string) result", "<Error \"negative\">")]
        [InlineData("Result.fold String.ofInt (fun e -> e) (Error \"bad\")", "string", "\"bad\"")]
        [InlineData("Result.toOption (Ok \"a\")", "string option", "<Some \"a\">")]
        [InlineData("Result.map2 (fun x -> fun y -> (x, y)) (Ok 1) (Ok \"a\")", "((int, string), 'a) result", "<Ok (1, \"a\")>")]
        [InlineData("Ok 1 = Error \"bad\"", "bool", "false")]
        public void WorksWithAnyTypes(string source, string type, string value)
        {
            var (_, ev, expr, actualType) = CompileAndInitialize(source);
            Assert.Equal(type, TypePrinter.Print(actualType!));
            Assert.Equal(value, ev.Eval(expr!, ev.GlobalEnv).ToString());
        }
    }
}
