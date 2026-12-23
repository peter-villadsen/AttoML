using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using AttoML.Core;
using AttoML.Core.Modules;
using AttoML.Core.Parsing;
using AttoML.Interpreter.Builtins;
using AttoML.Interpreter.Runtime;

namespace AttoML.Interpreter
{
    public sealed class Evaluator
    {
        public Env GlobalEnv { get; private set; } = new Env();
        public Dictionary<string, ModuleVal> Modules { get; private set; } = new();

        // What operators mean does not depend on what the program defines
        private static readonly Dictionary<string, Value> Operators = BuildOperators();

        private static Dictionary<string, Value> BuildOperators()
        {
            var operators = BaseModule.Build().Members.ToDictionary(m => $"Base.{m.Key}", m => m.Value);
            operators["List.append"] = ListModule.Build().Members["append"];
            operators["List.cons"] = ListModule.Build().Members["cons"];
            operators["String.concat"] = StringModule.Build().Members["concat"];
            return operators;
        }

        /// <summary>Remembers all definitions made so far. Calling the result goes back to them, for example after an error.</summary>
        public Action Snapshot()
        {
            var (env, modules) = (GlobalEnv.Clone(), new Dictionary<string, ModuleVal>(Modules));
            return () => (GlobalEnv, Modules) = (env, modules);
        }

        // Uses public Runtime.AttoException for cross-module throwing/handling

        public void LoadModules(ModuleSystem ms)
        {
            // Build runtime module values from structures
            // Ensure ADT and exception constructors are available before evaluating structure
            // bindings, so closures capture an environment that includes them.
            LoadAdts(ms);
            LoadExceptions(ms);
            foreach (var s in ms.Structures.Values)
            {
                var members = new Dictionary<string, Value>();
                // Evaluate bindings in a fresh env scoped to module
                var localEnv = GlobalEnv.Clone();
                
                // Pre-declare all bindings to support mutual recursion
                // Create placeholder values that will be updated
                var placeholders = new Dictionary<string, PlaceholderVal>();
                foreach (var (bn, _, _) in s.OrderedBindings)
                {
                    var placeholder = new PlaceholderVal();
                    placeholders[bn] = placeholder;
                    localEnv.Set(bn, placeholder);
                }
                
                // Now evaluate all bindings - they can reference each other
                foreach (var (bn, bexpr, _) in s.OrderedBindings)
                {
                    var v = Eval(bexpr, localEnv);
                    members[bn] = v;
                    // Update the placeholder so any closures that captured it will see the real value
                    placeholders[bn].ActualValue = v;
                    // Also update localEnv for subsequent bindings
                    localEnv.Set(bn, v);
                }
                
                var modVal = new ModuleVal(members);
                Modules[s.Name] = modVal;
                // Inject qualified names
                foreach (var kv in members)
                {
                    GlobalEnv.Set($"{s.Name}.{kv.Key}", kv.Value);
                }
            }
        }

        public void ApplyOpen(IEnumerable<ModuleDecl> decls)
        {
            foreach (var d in decls)
            {
                if (d is OpenDecl od)
                {
                    if (!Modules.TryGetValue(od.Name, out var mv))
                    {
                        throw new ModuleException($"Unknown module {od.Name}");
                    }
                    foreach (var kv in mv.Members)
                    {
                        GlobalEnv.Set(kv.Key, kv.Value);
                    }
                }
            }
        }

        /// <summary>
        /// Evaluates top-level val declarations and expressions in source order, one per step of the
        /// enumeration, yielding each value. The value of an expression is bound to "it".
        /// </summary>
        public IEnumerable<Value> EvalTopLevel(IEnumerable<ModuleDecl> decls)
        {
            foreach (var d in decls)
            {
                if (d is FunGroupDecl group)
                {
                    // All closures share one scope, in which they find each other
                    var scope = GlobalEnv.Clone();
                    var closures = group.Functions.Select(b => (b.Name, Value: new ClosureVal(this, ((Fun)b.Expr).Param, ((Fun)b.Expr).Body, scope))).ToList();
                    foreach (var (fun, closure) in closures) scope.Bind(fun, closure);
                    foreach (var (fun, closure) in closures) GlobalEnv.Set(fun, closure);
                    foreach (var (_, closure) in closures) yield return closure;
                    continue;
                }
                var (name, expr) = d switch
                {
                    ValDecl vd => (vd.Name, vd.Expr),
                    ExprDecl ed => ("it", ed.Expr),
                    _ => (null, null)
                };
                if (name == null) continue;
                var v = Eval(expr!, GlobalEnv);
                GlobalEnv.Set(name, v);
                yield return v;
            }
        }

        public Value? ApplyValDecls(IEnumerable<ModuleDecl> decls)
        {
            Value? last = EvalTopLevel(decls).LastOrDefault();
            if (last != null)
            {
                GlobalEnv.Set("it", last);
            }
            return last;
        }

        /// <summary>
        /// Evaluates an expression. Expressions in tail position are evaluated by updating
        /// <paramref name="expr"/> and <paramref name="env"/> and looping, so a tail call between
        /// AttoML functions uses no host stack. Everything else recurses.
        /// </summary>
        /// <remarks>
        /// Keep lambdas out of this method: capturing the parameters would allocate on every call
        /// and would observe them changing. Rare or bulky cases live in helpers to keep the stack
        /// frame small, since non-tail recursion still nests calls to this method.
        /// </remarks>
        public Value Eval(Expr expr, Env env)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new AttoException("Fail", "stack overflow");
            while (true)
            {
                switch (expr)
                {
                    case Var v:
                        return LookupVar(v, env);
                    case App app:
                        {
                            if (Eval(app.Func, env) is not ClosureVal closure) throw new Exception("Attempting to apply non-function");
                            var arg = Eval(app.Arg, env);
                            if (!closure.TryEnter(arg, out var body, out var bodyEnv)) return closure.Invoke(arg);
                            expr = body;
                            env = bodyEnv;
                            continue;
                        }
                    case Fun fun:
                        return new ClosureVal(this, fun.Param, fun.Body, env.Capture());
                    case Let let:
                        env = env.Extend(let.Name, Eval(let.Expr, env));
                        expr = let.Body;
                        continue;
                    case LetRec lr:
                        env = BindRecursive(lr, env);
                        expr = lr.InBody;
                        continue;
                    case IfThenElse ite:
                        {
                            if (Eval(ite.Cond, env) is not BoolVal cond) throw new Exception("Condition is not a bool");
                            expr = cond.Value ? ite.Then : ite.Else;
                            continue;
                        }
                    case Match m:
                        {
                            var scrut = Eval(m.Scrutinee, env);
                            if (!TrySelectCase(scrut, m.Cases, ref env, out var branch)) throw NonExhaustiveMatch(scrut, m);
                            expr = branch;
                            continue;
                        }
                    case Handle h:
                        {
                            // The protected expression is not in tail position; the chosen handler is.
                            if (!TryEvalHandled(h, ref env, out var result, out var handler)) return result;
                            expr = handler;
                            continue;
                        }
                    default:
                        return EvalNonTail(expr, env);
                }
            }
        }

        /// <summary>Evaluates the expression forms that have no tail position.</summary>
        private Value EvalNonTail(Expr expr, Env env)
        {
            switch (expr)
            {
                case IntLit i: return new IntVal(i.Value);
                case FloatLit f: return new FloatVal(f.Value);
                case IntInfLit ii: return new IntInfVal(ii.Value);
                case StringLit s: return new StringVal(s.Value);
                case BoolLit b: return new BoolVal(b.Value);
                case UnitLit: return UnitVal.Instance;
                case AttoML.Core.Parsing.Tuple tup: return new TupleVal(EvalAll(tup.Items, env));
                case ListLit ll: return new ListVal(EvalAll(ll.Items, env));
                case RecordLit rl:
                    {
                        var dict = new Dictionary<string, Value>();
                        foreach (var (name, e) in rl.Fields)
                        {
                            dict[name] = Eval(e, env);
                        }
                        return new RecordVal(dict);
                    }
                case RecordAccess ra:
                    {
                        var recVal = Eval(ra.Record, env);
                        if (recVal is not RecordVal rv)
                            throw new Exception($"Cannot access field '{ra.Field}' of non-record value");
                        if (!rv.Fields.TryGetValue(ra.Field, out var fieldVal))
                            throw new Exception($"Record does not have field '{ra.Field}'");
                        return fieldVal;
                    }
                case Qualify q: return LookupQualified(q, env);
                case Raise r:
                    // Expect an ADT-like value as exception; we won't enforce here
                    throw new AttoException(Eval(r.Expr, env));
                default:
                    throw new NotSupportedException($"Cannot evaluate {expr.GetType().Name}");
            }
        }

        private List<Value> EvalAll(List<Expr> exprs, Env env)
        {
            var values = new List<Value>(exprs.Count);
            foreach (var e in exprs)
            {
                values.Add(Eval(e, env));
            }
            return values;
        }

        private static Value LookupVar(Var v, Env env)
        {
            if (!env.TryGet(v.Name, out var value)) throw new Exception($"Unbound variable {v.Name}");
            return ResolvePlaceholder(value, v.Name);
        }

        // Structure members captured before they were evaluated are reached through a placeholder
        private static Value ResolvePlaceholder(Value value, string name)
        {
            if (value is not PlaceholderVal ph) return value;
            return ph.ActualValue ?? throw new AttoException("Fail", $"{name} is used before it is initialized");
        }

        private static Value LookupQualified(Qualify q, Env env)
        {
            if (q.IsOperator) return Operators[q.FullName];
            // Check if this is record field access
            if (env.TryGet(q.Module, out var recVal) && recVal is RecordVal rv)
            {
                // This is record access, not module qualification
                if (!rv.Fields.TryGetValue(q.Name, out var fieldVal))
                    throw new Exception($"Record does not have field '{q.Name}'");
                return fieldVal;
            }
            // Otherwise treat as qualified module name
            if (!env.TryGet(q.FullName, out var value))
            {
                // Fallback: allow unqualified lookup if qualified binding not present (e.g., constructors)
                if (!env.TryGet(q.Name, out value)) throw new Exception($"Unbound qualified name {q.FullName}");
            }
            return ResolvePlaceholder(value, q.Name);
        }

        /// <summary>Returns a scope in which the function is bound to a closure over that same scope.</summary>
        private Env BindRecursive(LetRec lr, Env env)
        {
            var scope = env.Clone();
            scope.Bind(lr.Name, new ClosureVal(this, lr.Param, lr.FuncBody, scope));
            return scope;
        }

        /// <summary>
        /// Returns true with the selected handler, and <paramref name="env"/> extended with its
        /// bindings, if the expression raised; otherwise returns false with its result.
        /// </summary>
        private bool TryEvalHandled(Handle h, ref Env env, [NotNullWhen(false)] out Value? result, [NotNullWhen(true)] out Expr? handler)
        {
            try
            {
                result = Eval(h.Expr, env);
                handler = null;
                return false;
            }
            catch (AttoException ax)
            {
                result = null;
                if (TrySelectCase(ax.Exn, h.Cases, ref env, out handler)) return true;
                throw; // rethrow if not handled
            }
        }

        /// <summary>
        /// Finds the first case that matches the value and whose guard, if any, is true, and extends <paramref name="env"/> with its
        /// bindings. Leaves <paramref name="env"/> unchanged if none match.
        /// </summary>
        private bool TrySelectCase(Value v, List<(Pattern Pat, Expr? Guard, Expr Expr)> cases, ref Env env, [NotNullWhen(true)] out Expr? branch)
        {
            foreach (var (pat, guard, body) in cases)
            {
                // A failed match may leave partial bindings behind, so each case gets its own scope
                var scope = env.Clone();
                if (TryMatch(v, pat, scope) && (guard == null || GuardHolds(guard, scope)))
                {
                    env = scope;
                    branch = body;
                    return true;
                }
            }
            branch = null;
            return false;
        }

        private bool GuardHolds(Expr guard, Env scope)
        {
            if (Eval(guard, scope) is not BoolVal holds) throw new Exception("Guard is not a bool");
            return holds.Value;
        }

        private static Exception NonExhaustiveMatch(Value scrut, Match m)
        {
            var casesDesc = string.Join(" | ", m.Cases.Select(c => AstPrinter.Print(c.Pat) + (c.Guard != null ? " when ..." : "")));
            return new AttoException("Match", $"no case for {scrut} in {casesDesc}");
        }

        /// <summary>
        /// Matches a value against a pattern, adding the pattern's variables to
        /// <paramref name="scope"/>. On failure the scope may hold partial bindings; discard it.
        /// </summary>
        private static bool TryMatch(Value v, Pattern pat, Env scope)
        {
            switch (pat)
            {
                case PWildcard: return true;
                case PVar pv:
                    scope.Bind(pv.Name, v);
                    return true;
                case PInt pi: return v is IntVal iv && iv.Value == pi.Value;
                case PFloat pf: return v is FloatVal fv && fv.Value == pf.Value;
                case PIntInf pii: return v is IntInfVal iiv && iiv.Value == pii.Value;
                case PString ps: return v is StringVal sv && sv.Value == ps.Value;
                case PBool pb: return v is BoolVal bv && bv.Value == pb.Value;
                case PUnit: return v is UnitVal;
                case PTuple pt: return v is TupleVal tv && TryMatchAll(tv.Items, pt.Items, scope);
                case PList pl: return v is ListVal lv && TryMatchAll(lv.Items, pl.Items, scope);
                case PCtor pc:
                    // Compare by constructor name only; module qualifier ignored at runtime
                    if (v is not AdtVal av || av.Ctor != pc.Name) return false;
                    if (pc.Payload == null || av.Payload == null) return pc.Payload == null && av.Payload == null;
                    return TryMatch(av.Payload, pc.Payload, scope);
                case PListCons plc:
                    return v is ListVal cons && cons.Items.Count > 0
                        && TryMatch(cons.Items[0], plc.Head, scope)
                        // 'x :: _' needs no copy of the tail
                        && (plc.Tail is PWildcard || TryMatch(new ListVal(cons.Items.Skip(1).ToList()), plc.Tail, scope));
                case PRecord pr:
                    if (v is not RecordVal rv) return false;
                    foreach (var (fieldName, fieldPat) in pr.Fields)
                    {
                        if (!rv.Fields.TryGetValue(fieldName, out var fieldVal) || !TryMatch(fieldVal, fieldPat, scope)) return false;
                    }
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryMatchAll(IReadOnlyList<Value> values, List<Pattern> pats, Env scope)
        {
            if (values.Count != pats.Count) return false;
            for (int i = 0; i < pats.Count; i++)
            {
                if (!TryMatch(values[i], pats[i], scope)) return false;
            }
            return true;
        }

        public void LoadAdts(AttoML.Core.Modules.ModuleSystem ms)
        {
            foreach (var adt in ms.Adts.Values)
            {
                var typeName = adt.TypeName;
                foreach (var (ctor, payload) in adt.Ctors)
                {
                    if (payload == null)
                    {
                        var val = new AdtVal(ctor, null);
                        GlobalEnv.Set(ctor, val);
                        GlobalEnv.Set($"{typeName}.{ctor}", val);
                    }
                    else
                    {
                        var clo = new ClosureVal(arg => new AdtVal(ctor, arg));
                        GlobalEnv.Set(ctor, clo);
                        GlobalEnv.Set($"{typeName}.{ctor}", clo);
                    }
                }
            }
        }

        public void LoadExceptions(AttoML.Core.Modules.ModuleSystem ms)
        {
            foreach (var kv in ms.Exceptions)
            {
                var name = kv.Key;
                var payload = kv.Value;
                if (payload == null)
                {
                    GlobalEnv.Set(name, new AdtVal(name, null));
                }
                else
                {
                    GlobalEnv.Set(name, new ClosureVal(arg => new AdtVal(name, arg)));
                }
            }
        }
    }
}
