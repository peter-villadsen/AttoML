using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AttoML.Core;
using AttoML.Core.Parsing;
using AttoML.Core.Types;
using AttoML.Interpreter;
using AttoML.Interpreter.Runtime;
using Xunit;
using Type = AttoML.Core.Types.Type;
using Tuple = AttoML.Core.Parsing.Tuple;

namespace AttoML.Tests.Types
{
    /// <summary>
    /// Checks type inference with random programs. The generator builds programs that all terminate
    /// and handle every case, so a program that passes the type checker may not fail in any way.
    /// </summary>
    public class TypeSoundnessTests : AttoMLTestBase
    {
        private const int Programs = 4000;

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void WellTypedPrograms_AreAccepted_WithTheirType(int seed)
        {
            var (frontend, evaluator) = Initialize();
            var gen = new Generator(new Random(seed), mistakes: 0);
            for (int i = 0; i < Programs; i++)
            {
                var type = gen.RandomType(2);
                var program = gen.Gen(type, Generator.EmptyScope, 5);
                var ti = new TypeInference();
                Type inferred;
                try
                {
                    var (subst, t) = ti.Infer(frontend.BaseTypeEnv, program);
                    inferred = subst.Apply(t);
                }
                catch (TypeException ex)
                {
                    throw new Exception($"Rejected a program of type {type}: {ex.Message}\n{Show(program)}");
                }
                Assert.Empty(ti.Warnings); // the generator handles every case
                Assert.True(ti.IsInstance(Scheme.Close(inferred), Scheme.Mono(type)), $"Inferred {inferred} instead of {type} for\n{Show(program)}");
                Run(evaluator, program, inferred);
            }
        }

        [Theory]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void ProgramsWithTypeMistakes_AreRejected_OrRunCorrectly(int seed)
        {
            var (frontend, evaluator) = Initialize();
            var gen = new Generator(new Random(seed), mistakes: 0.01);
            int accepted = 0;
            for (int i = 0; i < Programs; i++)
            {
                var program = gen.Gen(gen.RandomType(2), Generator.EmptyScope, 5);
                Type inferred;
                try
                {
                    var (subst, t) = new TypeInference().Infer(frontend.BaseTypeEnv, program);
                    inferred = subst.Apply(t);
                }
                catch (TypeException)
                {
                    continue;
                }
                accepted++;
                Run(evaluator, program, inferred);
            }
            // The test means nothing if the checker rejects, or accepts, nearly everything
            Assert.InRange(accepted, Programs / 10, Programs * 9 / 10);
        }

        private (Frontend, Evaluator) Initialize()
        {
            var (frontend, evaluator, _, _) = CompileAndInitialize("0");
            // Defined by the interpreter program, not by a module
            evaluator.GlobalEnv.Set("Fail", new ClosureVal(arg => new AdtVal("Fail", arg)));
            return (frontend, evaluator);
        }

        private static void Run(Evaluator evaluator, Expr program, Type type)
        {
            Value value;
            try
            {
                value = evaluator.Eval(program, evaluator.GlobalEnv);
            }
            catch (Exception ex)
            {
                throw new Exception($"Accepted with type {type}, but failed: {ex.Message}\n{Show(program)}");
            }
            Assert.True(HasType(value, type), $"Accepted with type {type}, but the result is {value}\n{Show(program)}");
        }

        private static bool HasType(Value value, Type type) => (value, type) switch
        {
            (IntVal, TConst { Name: "int" }) => true,
            (FloatVal, TConst { Name: "float" }) => true,
            (StringVal, TConst { Name: "string" }) => true,
            (BoolVal, TConst { Name: "bool" }) => true,
            (TupleVal v, TTuple t) => v.Items.Count == t.Items.Count && v.Items.Zip(t.Items, HasType).All(ok => ok),
            (ListVal v, TList t) => v.Items.All(x => HasType(x, t.Elem)),
            (RecordVal v, TRecord t) => v.Fields.Count == t.Fields.Count && t.Fields.All(f => v.Fields.TryGetValue(f.Key, out var x) && HasType(x, f.Value)),
            (AdtVal { Ctor: "None", Payload: null }, TAdt { Name: "option" }) => true,
            (AdtVal { Ctor: "Some", Payload: { } p }, TAdt { Name: "option" } t) => HasType(p, t.TypeArgs[0]),
            (ClosureVal, TFun) => true,
            _ => false // in particular, no value belongs to every type 'a
        };

        private sealed class Generator
        {
            /// <summary>A name in scope: a variable of one type, or one of the polymorphic functions.</summary>
            public abstract record Binding;
            private sealed record Mono(Type Type) : Binding;
            private sealed record Identity : Binding; // 'a -> 'a
            private sealed record Const : Binding;    // 'a -> 'b -> 'a

            public static readonly ImmutableDictionary<string, Binding> EmptyScope = ImmutableDictionary<string, Binding>.Empty;

            // Few names, so that programs often shadow them
            private static readonly string[] Names = { "x", "y", "z", "f", "g" };
            private readonly Random _random;
            private readonly double _mistakes;

            public Generator(Random random, double mistakes)
            {
                _random = random;
                _mistakes = mistakes;
            }

            public Type RandomType(int depth) => _random.Next(depth > 0 ? 9 : 4) switch
            {
                0 => TConst.Int,
                1 => TConst.Float,
                2 => TConst.String,
                3 => TConst.Bool,
                4 => new TTuple(new[] { RandomType(depth - 1), RandomType(depth - 1) }),
                5 => new TList(RandomType(depth - 1)),
                6 => new TAdt("option", new[] { RandomType(depth - 1) }),
                7 => new TRecord(new Dictionary<string, Type> { ["a"] = RandomType(depth - 1), ["b"] = RandomType(depth - 1) }),
                _ => new TFun(RandomType(depth - 1), RandomType(depth - 1))
            };

            public Expr Gen(Type type, ImmutableDictionary<string, Binding> scope, int depth)
            {
                // A mistake is an expression of another type, or a variable that may have another type
                if (Mistake()) type = RandomType(1);
                if (scope.Count > 0 && Mistake()) return new Var(Pick(scope.Keys.OrderBy(n => n).ToList()));

                var variables = scope.Where(b => b.Value is Mono m && m.Type.ToString() == type.ToString()).Select(b => b.Key).OrderBy(n => n).ToList();
                if (variables.Count > 0 && _random.Next(depth > 0 ? 4 : 2) == 0) return new Var(Pick(variables));
                if (depth <= 0) return Construct(type, scope, 0);

                var name = Pick(Names);
                var other = RandomType(1);
                switch (_random.Next(12))
                {
                    case 0:
                        return new App(Gen(new TFun(other, type), scope, depth - 1), Gen(other, scope, depth - 1));
                    case 1:
                        return new Let(name, null, Gen(other, scope, depth - 1), Gen(type, scope.SetItem(name, new Mono(other)), depth - 1));
                    case 2:
                        return new Let(name, null, new Fun("x", new Var("x")), Gen(type, scope.SetItem(name, new Identity()), depth - 1));
                    case 3:
                        return new Let(name, null, new Fun("x", new Fun("y", new Var("x"))), Gen(type, scope.SetItem(name, new Const()), depth - 1));
                    case 4:
                        return new IfThenElse(Gen(TConst.Bool, scope, depth - 1), Gen(type, scope, depth - 1), Gen(type, scope, depth - 1));
                    case 5:
                    {
                        // match (e1, e2) with (x, y) -> e end
                        var second = RandomType(1);
                        var inner = scope.SetItem("x", new Mono(other)).SetItem("y", new Mono(second));
                        return new Match(Gen(new TTuple(new[] { other, second }), scope, depth - 1), new()
                        {
                            (new PTuple(new() { new PVar("x"), new PVar("y") }), null, Gen(type, inner, depth - 1))
                        });
                    }
                    case 6:
                    {
                        // match e1 with Some name when e2 -> e3 | Some name -> e4 | None -> e5 end
                        var some = scope.SetItem(name, new Mono(other));
                        return new Match(Gen(new TAdt("option", new[] { other }), scope, depth - 1), new()
                        {
                            (new PCtor(null, "Some", new PVar(name)), Gen(TConst.Bool, some, depth - 1), Gen(type, some, depth - 1)),
                            (new PCtor(null, "Some", new PVar(name)), null, Gen(type, some, depth - 1)),
                            (new PCtor(null, "None", null), null, Gen(type, scope, depth - 1))
                        });
                    }
                    case 7:
                    {
                        // let rec f x = match x with [] -> e1 | y :: z -> if e2 then f z else e3 end in f list
                        var list = new TList(other);
                        var body = scope.SetItem("f", new Mono(new TFun(list, type))).SetItem("x", new Mono(list));
                        var cons = body.SetItem("y", new Mono(other)).SetItem("z", new Mono(list)).Remove("f"); // only 'f z' is sure to end
                        var func = new Match(new Var("x"), new()
                        {
                            (new PList(new()), null, Gen(type, body.Remove("f"), depth - 2)),
                            (new PListCons(new PVar("y"), new PVar("z")), null, new IfThenElse(Gen(TConst.Bool, cons, depth - 2), new App(new Var("f"), new Var("z")), Gen(type, cons, depth - 2)))
                        });
                        return new LetRec("f", "x", null, func, new App(new Var("f"), Gen(list, scope.Remove("f"), depth - 1)));
                    }
                    case 8:
                        // (if e1 then raise (Fail e2) else e3) handle Fail name -> e4
                        return new Handle(
                            new IfThenElse(Gen(TConst.Bool, scope, depth - 1), new Raise(new App(new Var("Fail"), Gen(TConst.String, scope, depth - 1))), Gen(type, scope, depth - 1)),
                            new() { (new PCtor(null, "Fail", new PVar(name)), null, Gen(type, scope.SetItem(name, new Mono(TConst.String)), depth - 1)) });
                    case 9:
                    {
                        var functions = scope.Where(b => b.Value is not Mono).OrderBy(b => b.Key).ToList();
                        if (functions.Count == 0) goto default;
                        var (function, kind) = Pick(functions);
                        var applied = new App(new Var(function), Gen(type, scope, depth - 1));
                        return kind is Identity ? applied : new App(applied, Gen(other, scope, depth - 1));
                    }
                    case 10:
                        return new RecordAccess(new RecordLit(new() { ("a", Gen(type, scope, depth - 1)), ("b", Gen(other, scope, depth - 1)) }), "a");
                    default:
                        return Construct(type, scope, depth - 1);
                }
            }

            private Expr Construct(Type type, ImmutableDictionary<string, Binding> scope, int depth)
            {
                Expr Sub(Type t) => Gen(t, scope, depth);
                Expr Call(string module, string function, Type t)
                {
                    if (Mistake()) t = RandomType(1); // both operands have the same wrong type
                    return new App(new App(new Qualify(module, function), Sub(t)), Sub(t));
                }
                switch (type)
                {
                    case TConst { Name: "int" }:
                        return depth <= 0 ? new IntLit(_random.Next(10)) : Call("Base", Pick(new[] { "add", "sub", "mul" }), type);
                    case TConst { Name: "float" }:
                        return depth <= 0 ? new FloatLit(_random.Next(10) / 2.0) : Call("Base", Pick(new[] { "add", "sub", "mul" }), type);
                    case TConst { Name: "string" }:
                        return depth <= 0 ? new StringLit("s") : Call("String", "concat", type);
                    case TConst { Name: "bool" }:
                        return depth <= 0 ? new BoolLit(_random.Next(2) == 0) : _random.Next(2) == 0
                            ? Call("Base", "lt", Pick(new[] { TConst.Int, TConst.Float }))
                            : Call("Base", "eq", ComparableType());
                    case TTuple t:
                        return new Tuple(t.Items.Select(Sub).ToList());
                    case TList l:
                        return new ListLit(Enumerable.Range(0, _random.Next(3)).Select(_ => Sub(l.Elem)).ToList());
                    case TRecord r:
                        return new RecordLit(r.Fields.Select(f => (f.Key, Sub(f.Value))).ToList());
                    case TAdt a:
                        return _random.Next(3) == 0 ? new Var("None") : new App(new Var("Some"), Sub(a.TypeArgs[0]));
                    case TFun f:
                        var name = Pick(Names);
                        return new Fun(name, Gen(f.To, scope.SetItem(name, new Mono(f.From)), depth));
                    default:
                        throw new NotSupportedException(type.ToString());
                }
            }

            private Type ComparableType()
            {
                Type type;
                do type = RandomType(1); while (type.ToString().Contains("->"));
                return type;
            }

            private bool Mistake() => _random.NextDouble() < _mistakes;

            private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];
        }

        private static string Show(Expr e) => AstPrinter.Print(e);
    }
}
