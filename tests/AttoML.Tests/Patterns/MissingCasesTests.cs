using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AttoML.Core;
using AttoML.Core.Parsing;
using AttoML.Interpreter;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests.Patterns
{
    /// <summary>Warnings about values that no case of a match covers.</summary>
    public class MissingCasesTests : AttoMLTestBase
    {
        private const string Declarations = "datatype color = Red | Green | Mix of bool\ndatatype msg = Reading of float | Average of color option | Stop\n";

        private static List<string> Warnings(string source, Session? session = null)
        {
            var warnings = new List<string>();
            (session ?? new Session()).Run(source, (_, _, _) => { }, w => warnings.Add(w.Describe(source)));
            return warnings;
        }

        private static List<string> WarningsFor(string cases) => Warnings($"{Declarations}fun f x = match x with {cases} end");

        [Theory]
        [InlineData("Reading _ -> 1 | Average _ -> 2 | Stop -> 3")]
        [InlineData("Average (Some Red) -> 1 | Average (Some _) -> 2 | Average None -> 3 | Reading _ -> 4 | Stop -> 5")]
        [InlineData("Stop -> 1 | other -> 2")]
        [InlineData("true -> 1 | false -> 2")]
        [InlineData("() -> 1")]
        [InlineData("[] -> 1 | [x] -> 2 | x :: y :: rest -> 3")]
        [InlineData("(true, _) -> 1 | (_, true) -> 2 | (false, false) -> 3")]
        [InlineData("{a = true, b = _} -> 1 | {b = (), a = false} -> 2")]
        [InlineData("1 -> 1 | n -> 2")]
        [InlineData("n when n > 0 -> 1 | n when n < 0 -> 2 | _ -> 3")]
        [InlineData("color.Red -> 1 | color.Green -> 2 | Mix _ -> 3")]
        public void CompleteMatch_HasNoWarning(string cases) => Assert.Empty(WarningsFor(cases));

        [Theory]
        [InlineData("Reading _ -> 1", "Average _, Stop")]
        [InlineData("Reading _ -> 1 | Average None -> 2 | Average (Some (Mix true)) -> 3 | Stop -> 4", "Average (Some Red), Average (Some Green), Average (Some (Mix false))")]
        [InlineData("true -> 1", "false")]
        [InlineData("[] -> 1 | [x] -> 2", "_ :: _ :: _")]
        [InlineData("x :: rest -> 1", "[]")]
        [InlineData("[] -> 1 | [x, y] -> 2", "[_], _ :: _ :: _ :: _")]
        [InlineData("(true, true) -> 1 | (false, _) -> 2", "(true, false)")]
        [InlineData("{b = true, a = 1} -> 1", "{a=_, b=_}")]
        [InlineData("1 -> 1 | 2 -> 2", "other values (_)")]
        [InlineData("\"a\" -> 1", "other values (_)")]
        [InlineData("Some 1 -> 1 | None -> 2", "Some _")]
        [InlineData("(Red, Red) -> 1", "(Red, Green), (Red, Mix _), (Green, _), (Mix _, _)")]
        [InlineData("(Red, Red, Red) -> 1", "(Red, Red, Green), (Red, Red, Mix _), (Red, Green, _), (Red, Mix _, _), ...")]
        [InlineData("color.Red -> 1 | color.Green -> 2", "color.Mix _")]
        [InlineData("Div -> 1", "other values (_)")]
        [InlineData("Reading r when r > 0.0 -> 1 | Average _ -> 2 | Stop -> 3", "Reading _. Cases with 'when' do not count, because the condition can be false")]
        [InlineData("Reading r when r > 0.0 -> 1 | Reading _ -> 2 | Stop -> 3", "Average _")]
        public void MissingCases_AreListed(string cases, string missing) =>
            Assert.Equal($"line 3, column 11: No case for {missing}", Assert.Single(WarningsFor(cases)));

        [Theory]
        [InlineData("fun f (Some x) = x", "line 1, column 7: No case for None")]
        [InlineData("fun x -> fun [a, b] -> a", "line 1, column 14: No case for [], [_], _ :: _ :: _ :: _")]
        [InlineData("let [a] = [1] in a", "line 1, column 5: No case for [], _ :: _ :: _")]
        [InlineData("structure M = {\n  fun f x = match x with None -> 1 end\n}", "line 2, column 13: No case for Some _")]
        [InlineData("fun f x = g x and g x = match x with None -> 1 end", "line 1, column 25: No case for Some _")]
        [InlineData("match None with None -> 1 end", "line 1, column 1: No case for Some _")]
        public void EveryKindOfDefinition_IsChecked_Once(string source, string warning) => Assert.Equal(new[] { warning }, Warnings(source));

        [Theory]
        [InlineData("fun f (a, b) = a")]
        [InlineData("let (a, {b = c}) = (1, {b = 2}) in a + c")]
        [InlineData("fun f () = 1")]
        [InlineData("1 handle Div -> 2")] // an exception that is not handled goes on
        public void OtherPatterns_HaveNoWarning(string source) => Assert.Empty(Warnings(source));

        [Fact]
        public void Warnings_ComeInTheOrderOfTheText() =>
            Assert.Equal(new[] { 1, 2, 3 }, Warnings("fun f [] = 1\nval g = fun [] -> 2\nlet [] = [] in 3").Select(w => int.Parse(w.Substring(5, 1))));

        [Fact]
        public void RedefinedDatatype_IsCheckedWithItsNewConstructors()
        {
            var session = new Session();
            Warnings("datatype t = A | B\nval old = A", session);
            Warnings("datatype t = A | C", session);
            Assert.EndsWith("No case for C", Assert.Single(Warnings("fun f x = match x with A -> 1 end", session)));
            Assert.EndsWith("No case for A", Assert.Single(Warnings("fun f x = match x with B -> 1 end", session)));
        }

        [Fact]
        public void Repl_PrintsTheWarning_AndRunsTheInput() =>
            Assert.Equal(">> warning: line 1, column 1: No case for []\nval it : int = 1\n>> ", Runtime.ReplTests.Transcript("match [1] with x :: _ -> x end\n"));

        [Fact]
        public void Prelude_HasNoMissingCases()
        {
            var session = new Session();
            session.Run("open LaTeX", (_, _, _) => { }); // the files depend on each other
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Prelude"), "*.atto"))
            {
                var warnings = Warnings(File.ReadAllText(file), session);
                Assert.True(warnings.Count == 0, $"{Path.GetFileName(file)}: {string.Join("; ", warnings)}");
            }
        }

        [Fact]
        public void DifficultMatch_DoesNotHang()
        {
            var random = new Random(1);
            var cases = Enumerable.Range(0, 60).Select(_ =>
                "(" + string.Join(", ", Enumerable.Range(0, 40).Select(_ => random.Next(8) switch { 0 => "true", 1 => "false", _ => "_" })) + ") -> 1");
            WarningsFor(string.Join(" | ", cases));
        }

        /// <summary>
        /// Matches every value of a type against random cases. There must be a warning exactly if one of them has no
        /// case. The cases that the warning lists must all be needed, and be enough.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void Warnings_AgreeWithWhatHappens(int seed)
        {
            var random = new Random(seed);
            var session = new Session();
            session.Run(Declarations, (_, _, _) => { });
            int complete = 0, incomplete = 0;
            for (int i = 0; i < 400; i++)
            {
                var type = Types[random.Next(Types.Length)];
                var cases = Enumerable.Range(0, random.Next(1, 7)).Select(_ => type.Pattern(random)).ToList();
                var values = $"[{string.Join(", ", type.Values)}]";

                (bool Result, List<Warning> Warnings) Run(string source)
                {
                    var warnings = new List<Warning>();
                    Value? result = null;
                    session.Run(source, (_, _, value) => result = value, warnings.Add);
                    return (((BoolVal)result!).Value, warnings);
                }
                (bool, List<Warning>) Covers(IEnumerable<string> patterns) =>
                    Run($"List.all (fun v -> (match v with {string.Join(" | ", patterns.Select(p => p + " -> true"))} end) handle Match _ -> false) {values}");

                var (covered, found) = Covers(cases);
                Assert.True(covered == (found.Count == 0), $"{string.Join(" | ", cases)}: {string.Join(", ", found)}");
                if (covered)
                {
                    complete++;
                    continue;
                }
                incomplete++;

                var list = found.Single().Message.Replace("No case for ", "").Replace("other values (_)", "_");
                bool isWhole = !list.EndsWith(", ...");
                var missing = ParsePatterns(isWhole ? list : list[..^5]);
                foreach (var pattern in missing)
                {
                    var before = string.Join(" | ", cases.Select(c => c + " -> false"));
                    var (needed, _) = Run($"List.exists (fun v -> match v with {before} | {pattern} -> true | _ -> false end) {values}");
                    Assert.True(needed, $"{pattern} is not missing in {before}");
                }
                if (!isWhole) continue;
                var (all, remaining) = Covers(cases.Concat(missing));
                Assert.True(all && remaining.Count == 0, $"{string.Join(" | ", cases)} is not completed by {list}");
            }
            // The test means nothing if nearly all are of one kind
            Assert.True(complete > 60 && incomplete > 60, $"{complete} complete, {incomplete} incomplete");
        }

        // 'p1, p2' is read as a tuple
        private static List<string> ParsePatterns(string list)
        {
            List<Pattern> Parse(string text) => ((PTuple)((Match)Frontend.Parse($"match 0 with ({text}) -> 0 end").expr!).Cases[0].Pat).Items;
            return Parse(list + ", _").SkipLast(1).Select(AstPrinter.Print).ToList();
        }

        // A type with enough values to tell apart all patterns that are generated for it
        private sealed record TestType(List<string> Values, Func<Random, string> SomePattern)
        {
            public string Pattern(Random random) => random.Next(3) == 0 ? "_" : SomePattern(random);
        }

        private static readonly TestType[] Types = CreateTypes();

        private static TestType[] CreateTypes()
        {
            static TestType Literals(int patterns, params string[] values) => new(values.ToList(), r => values[r.Next(patterns)]);
            static TestType Option(TestType t) => new(
                t.Values.Select(v => $"Some ({v})").Append("None").ToList(),
                r => r.Next(3) == 0 ? "None" : $"Some ({t.Pattern(r)})");
            static TestType Pair(TestType a, TestType b) => new(
                (from x in a.Values from y in b.Values select $"({x}, {y})").ToList(),
                r => $"({a.Pattern(r)}, {b.Pattern(r)})");
            static TestType Record(TestType a, TestType b) => new(
                (from x in a.Values from y in b.Values select $"{{a = {x}, b = {y}}}").ToList(),
                r => r.Next(2) == 0 ? $"{{a = {a.Pattern(r)}, b = {b.Pattern(r)}}}" : $"{{b = {b.Pattern(r)}, a = {a.Pattern(r)}}}");
            static TestType List(TestType t) // the patterns mention at most two elements
            {
                var values = new List<string> { "" };
                for (int start = 0, length = 0; length < 3; length++)
                {
                    int end = values.Count;
                    for (; start < end; start++)
                    {
                        foreach (var v in t.Values) values.Add(values[start] == "" ? v : $"{values[start]}, {v}");
                    }
                }
                return new(values.Select(v => $"[{v}]").ToList(), r => r.Next(5) switch
                {
                    0 => "[]",
                    1 => $"[{t.Pattern(r)}]",
                    2 => $"[{t.Pattern(r)}, {t.Pattern(r)}]",
                    3 => $"({t.Pattern(r)} :: _)",
                    _ => $"({t.Pattern(r)} :: {t.Pattern(r)} :: _)"
                });
            }

            var boolean = Literals(2, "true", "false");
            var number = Literals(2, "0", "1", "2"); // 2 stands for all numbers that are not mentioned
            var color = new TestType(
                new() { "Red", "Green", "Mix true", "Mix false" },
                r => r.Next(3) switch { 0 => "Red", 1 => "Green", _ => $"Mix {boolean.Pattern(r)}" });
            return new[]
            {
                boolean, number, color, Option(color), Option(number), List(boolean), List(number), Pair(color, Option(boolean)),
                Pair(boolean, List(boolean)), Record(boolean, color), Pair(Pair(boolean, number), boolean), Option(List(boolean))
            };
        }
    }
}
