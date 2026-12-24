using System;
using System.Collections.Generic;
using System.Linq;
using AttoML.Core.Parsing;

namespace AttoML.Core.Types
{
    /// <summary>
    /// Finds the values that no case of a match covers. The patterns must have passed type inference.
    /// </summary>
    /// <remarks>
    /// This is the algorithm of Maranget, "Warnings for pattern matching" (2007). It works on a table with one
    /// row per case, and looks at the first column: for each way to build a value there, it keeps the rows that
    /// accept it, replaces the column by the parts of the value, and goes on with the rest.
    /// </remarks>
    internal sealed class MissingCases
    {
        // The problem is exponential in theory. Give up on matches that are too difficult instead of hanging.
        private const int MaxSteps = 100_000;

        private readonly TypeEnv _env;
        private int _steps;

        private MissingCases(TypeEnv env) => _env = env;

        /// <summary>Patterns for the values that are not covered. Together with the given cases, they cover everything.</summary>
        public static IEnumerable<Pattern> Find(TypeEnv env, IEnumerable<Pattern> cases) =>
            new MissingCases(env).Missing(cases.Select(p => new[] { p }).ToList(), 1).Select(row => row[0]);

        private IEnumerable<Pattern[]> Missing(List<Pattern[]> rows, int width)
        {
            if (width == 0)
            {
                if (rows.Count == 0) yield return Array.Empty<Pattern>();
                yield break;
            }
            if (++_steps > MaxSteps || rows.Any(r => r.All(p => p is PWildcard or PVar))) yield break;

            var example = rows.Select(r => r[0]).FirstOrDefault(p => p is not (PWildcard or PVar));
            if (example == null || Shapes(example) is not { } shapes)
            {
                // Nothing in this column matters, or it has values without end, such as numbers. For the latter
                // there is always a value that no case mentions, so only the cases that accept all of them help.
                var others = rows.Where(r => r[0] is PWildcard or PVar).Select(r => r[1..]).ToList();
                foreach (var rest in Missing(others, width - 1)) yield return rest.Prepend(PWildcard.Instance).ToArray();
                yield break;
            }

            foreach (var shape in shapes)
            {
                var accepting = new List<Pattern[]>();
                foreach (var row in rows)
                {
                    if (Parts(row[0], shape) is { } parts) accepting.Add(parts.Concat(row[1..]).ToArray());
                }
                foreach (var found in Missing(accepting, shape.Size + width - 1))
                {
                    yield return found[shape.Size..].Prepend(shape.Build(found[..shape.Size])).ToArray();
                }
            }
        }

        // One way to build a value of a type, from a number of parts
        private sealed record Shape(string Name, int Size, Func<Pattern[], Pattern> Build);

        // All ways to build a value of the type that the pattern belongs to, or null if they cannot be listed
        private IReadOnlyList<Shape>? Shapes(Pattern pattern)
        {
            switch (pattern)
            {
                case PBool:
                    return new[] { new Shape("true", 0, _ => new PBool(true)), new Shape("false", 0, _ => new PBool(false)) };
                case PUnit:
                    return new[] { new Shape("()", 0, _ => PUnit.Instance) };
                case PTuple t:
                    return new[] { new Shape("tuple", t.Items.Count, parts => new PTuple(parts.ToList())) };
                case PRecord r:
                    var names = FieldsInOrder(r).Select(f => f.Name).ToList();
                    return new[] { new Shape("record", names.Count, parts => new PRecord(names.Zip(parts).ToList())) };
                case PList or PListCons:
                    return new[] { new Shape("[]", 0, _ => new PList(new List<Pattern>())), new Shape("::", 2, parts => Cons(parts[0], parts[1])) };
                case PCtor c when DatatypeOf(c) is { } datatype && _env.ConstructorsOf(datatype) is { } constructors:
                    return constructors.Select(ctor => new Shape(ctor.Name, ctor.HasPayload ? 1 : 0, parts => new PCtor(c.Module, ctor.Name, parts.FirstOrDefault()))).ToList();
                default: // numbers, strings and exceptions
                    return null;
            }
        }

        // The patterns for the parts of a value with the given shape, or null if the pattern does not accept that shape
        private static IEnumerable<Pattern>? Parts(Pattern pattern, Shape shape) => pattern switch
        {
            PWildcard or PVar => Enumerable.Repeat(PWildcard.Instance, shape.Size),
            PBool b => (b.Value ? "true" : "false") == shape.Name ? Array.Empty<Pattern>() : null,
            PUnit => Array.Empty<Pattern>(),
            PTuple t => t.Items,
            PRecord r => FieldsInOrder(r).Select(f => f.Pat),
            PList l when shape.Name == "[]" => l.Items.Count == 0 ? Array.Empty<Pattern>() : null,
            PList l => l.Items.Count > 0 ? new[] { l.Items[0], new PList(l.Items.Skip(1).ToList()) } : null,
            PListCons c => shape.Name == "::" ? new[] { c.Head, c.Tail } : null,
            PCtor c when c.Name == shape.Name => c.Payload == null ? Array.Empty<Pattern>() : new[] { c.Payload },
            _ => null
        };

        private static IEnumerable<(string Name, Pattern Pat)> FieldsInOrder(PRecord r) => r.Fields.OrderBy(f => f.Name, StringComparer.Ordinal);

        private static Pattern Cons(Pattern head, Pattern tail) =>
            tail is PList l ? new PList(l.Items.Prepend(head).ToList()) : new PListCons(head, tail);

        private string? DatatypeOf(PCtor c)
        {
            if (!_env.TryGet(c.FullName, out var scheme)) return null;
            return (scheme.Type is TFun f ? f.To : scheme.Type) is TAdt adt ? adt.Name : null;
        }
    }
}
