using System.Linq;

namespace AttoML.Tests.Modules
{
    public class IntInfModuleTests : AttoMLTestBase
    {
        [Theory]
        [InlineData("IntInf.fromInt (-5)", "-5I")]
        [InlineData("IntInf.toInt (-2147483648I)", "-2147483648")]
        [InlineData("IntInf.toString 123456789012345678901234567890I", "\"123456789012345678901234567890\"")]
        [InlineData("IntInf.fromString \"-12345678901234567890\"", "<Some -12345678901234567890I>")]
        [InlineData("IntInf.fromString \"12x\"", "<None>")]
        [InlineData("IntInf.add 9999999999I 1I", "10000000000I")]
        [InlineData("IntInf.sub 1I 9999999999I", "-9999999998I")]
        [InlineData("IntInf.mul 99999999999I 99999999999I", "9999999999800000000001I")]
        [InlineData("IntInf.div 100I 7I", "14I")]
        [InlineData("IntInf.mod 100I 7I", "2I")]
        [InlineData("IntInf.neg 3I", "-3I")]
        [InlineData("IntInf.abs (-3I)", "3I")]
        [InlineData("IntInf.min 3I (-4I)", "-4I")]
        [InlineData("IntInf.max 3I (-4I)", "3I")]
        [InlineData("IntInf.pow 2I 100", "1267650600228229401496703205376I")]
        [InlineData("IntInf.pow 2I 0", "1I")]
        [InlineData("(IntInf.sign (-9I), IntInf.sign 0I, IntInf.sign 9I)", "(-1, 0, 1)")]
        [InlineData("(10I + 20I * 3I, 7I - 9I, 7I / 2I, 2I = 2I)", "(70I, -2I, 3I, true)")]
        public void Works(string source, string expected) => Assert.EndsWith(" = " + expected, RunProgram(source).Last());
    }
}
