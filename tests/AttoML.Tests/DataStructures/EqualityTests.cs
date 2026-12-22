using AttoML.Interpreter.Runtime;
using Xunit;

namespace AttoML.Tests.DataStructures
{
    public class EqualityTests : AttoMLTestBase
    {
        [Theory]
        [InlineData("[1, 2] = [1, 2]", true)]
        [InlineData("[1, 2] = [2, 1]", false)]
        [InlineData("[1, 2] = [1]", false)]
        [InlineData("[] = []", true)]
        [InlineData("[1, 2] <> [1, 2]", false)]
        [InlineData("(1, \"a\") = (1, \"a\")", true)]
        [InlineData("(1, \"a\") = (1, \"b\")", false)]
        [InlineData("{x = 1, y = [2]} = {y = [2], x = 1}", true)]
        [InlineData("{x = 1, y = [2]} = {x = 1, y = [3]}", false)]
        [InlineData("Some [(1, None)] = Some [(1, None)]", true)]
        [InlineData("Some [(1, None)] = Some [(1, Some 2)]", false)]
        [InlineData("[10I] = [10I]", true)]
        [InlineData("() = ()", true)]
        [InlineData("Set.fromList [1, 2] = Set.fromList [2, 1]", true)]
        [InlineData("Set.fromList [1, 2] = Set.fromList [1, 3]", false)]
        [InlineData("Some (Set.fromList [1]) = Some (Set.fromList [1])", true)]
        [InlineData("Map.fromList [(1, [2]), (3, [4])] = Map.fromList [(3, [4]), (1, [2])]", true)]
        [InlineData("Map.fromList [(1, [2])] = Map.fromList [(1, [3])]", false)]
        // Equal sets, maps and records are the same element of a set, whatever their order
        [InlineData("Set.size (Set.fromList [Set.fromList [1, 2, 3], Set.fromList [3, 2, 1]]) = 1", true)]
        [InlineData("Set.size (Set.fromList [Map.fromList [(1, 2), (3, 4)], Map.fromList [(3, 4), (1, 2)]]) = 1", true)]
        [InlineData("Set.size (Set.fromList [{x = 1, y = 2}, {y = 2, x = 1}]) = 1", true)]
        [InlineData("Set.size (Set.fromList [(1, 2), (2, 1)]) = 2", true)]
        public void ComparesStructure(string source, bool expected)
        {
            var (_, ev, expr, _) = CompileAndInitialize(source);
            foreach (var module in new[] { ("Set", AttoML.Interpreter.Builtins.SetModule.Build()), ("MapImplementation", AttoML.Interpreter.Builtins.MapImplementationModule.Build()) })
            {
                foreach (var (name, value) in module.Item2.Members)
                {
                    ev.GlobalEnv.Set($"{module.Item1}.{name}", value);
                    if (module.Item1 == "MapImplementation") ev.GlobalEnv.Set($"Map.{name}", value);
                }
            }
            Assert.Equal(expected, Assert.IsType<BoolVal>(ev.Eval(expr!, ev.GlobalEnv)).Value);
        }
    }
}
