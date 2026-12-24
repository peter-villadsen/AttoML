using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AttoML.Core.Modules;
using AttoML.Core.Parsing;

namespace AttoML.Core.Types
{
    /// <summary>
    /// Hindley-Milner type inference (algorithm J). See docs/HindleyMilner.md.
    /// </summary>
    /// <remarks>
    /// All knowledge gained while inferring one expression goes into a single <see cref="Subst"/>.
    /// Types passed around may contain variables it has since bound, so use Resolve before
    /// inspecting the shape of a type, and Apply before letting a type escape.
    /// </remarks>
    public sealed class TypeInference
    {
        // How many missing cases a warning lists
        private const int MaxMissingCases = 4;

        /// <summary>What was found in everything inferred so far. An expression that is inferred twice has its warnings twice.</summary>
        public List<Warning> Warnings { get; } = new();

        public (Subst, Type) Infer(TypeEnv env, Expr expr)
        {
            var subst = new Subst(env);
            var type = InferExpr(env, expr, subst);
            return (subst, type);
        }

        /// <summary>
        /// Infers bindings together and returns their polymorphic types. If recursive, they can
        /// refer to themselves and each other. Errors name the owning structure, if given.
        /// </summary>
        public List<Scheme> InferBindings(TypeEnv env, IReadOnlyList<(string Name, Expr Expr, TypeExpr? TypeAnn)> bindings, bool recursive, string? owner = null)
        {
            var subst = new Subst(env);
            var annotations = bindings.Select(b => b.TypeAnn == null ? null : ModuleSystem.SchemeFromTypeExpr(b.TypeAnn)).ToList();
            var types = annotations.Select(a => a?.Type ?? new TVar()).ToList();
            var inner = env.Clone();
            if (recursive)
            {
                for (int i = 0; i < bindings.Count; i++)
                {
                    inner.Add(bindings[i].Name, annotations[i] ?? Scheme.Mono(types[i]));
                }
            }

            int current = 0;
            try
            {
                for (current = 0; current < bindings.Count; current++)
                {
                    CheckExpr(inner, bindings[current].Expr, types[current], subst);
                }
                var schemes = new List<Scheme>();
                for (current = 0; current < bindings.Count; current++)
                {
                    schemes.Add(FinishBinding(env, types[current], annotations[current], subst));
                }
                return schemes;
            }
            catch (TypeException ex) when (owner != null)
            {
                throw new TypeException($"Error inferring binding {owner}.{bindings[current].Name}: {ex.Message}") { Position = ex.Position };
            }
        }

        /// <summary>Whether a value of the actual type can be used wherever the required type is promised.</summary>
        public bool IsInstance(Scheme actual, Scheme required, TypeEnv? env = null)
        {
            var subst = new Subst(env);
            try
            {
                Unify(Instantiate(actual), required.Type, subst);
                CheckAnnotationVars(new TypeEnv(), required, subst);
                return true;
            }
            catch (TypeException)
            {
                return false;
            }
        }

        // Generalizes the type of a binding, or checks that it is as general as its annotation
        private static Scheme FinishBinding(TypeEnv env, Type type, Scheme? annotation, Subst subst)
        {
            if (annotation == null) return Generalize(env, type, subst);
            CheckAnnotationVars(env, annotation, subst);
            return annotation;
        }

        // The type variables of an annotation must still be distinct variables, of the kind written
        private static void CheckAnnotationVars(TypeEnv env, Scheme annotation, Subst subst)
        {
            if (annotation.Quantified.Count == 0) return;
            var taken = FreeVarIds(env, subst);
            foreach (var v in annotation.Quantified)
            {
                var actual = subst.Resolve(v);
                if (actual is not TVar var || var.Kind != v.Kind || !taken.Add(var.Id))
                {
                    var found = TypePrinter.Print(subst.Apply(annotation.Type));
                    throw new TypeException($"Type annotation {TypePrinter.Print(annotation.Type)} is more general than the actual type {found}");
                }
            }
        }

        private static HashSet<int> FreeVarIds(TypeEnv env, Subst subst) =>
            env.FreeVars.SelectMany(v => Scheme.TypeVars(subst.Apply(v))).Select(v => v.Id).ToHashSet();

        // Quantifies the variables that the enclosing scope does not depend on. This is safe for
        // any expression, not just for values, because the language has no mutable references.
        private static Scheme Generalize(TypeEnv env, Type type, Subst subst)
        {
            var applied = subst.Apply(type);
            var fixedVars = FreeVarIds(env, subst);
            return new Scheme(Scheme.TypeVars(applied).Where(v => !fixedVars.Contains(v.Id)).ToList(), applied);
        }

        // Replaces the quantified variables by fresh ones
        private static Type Instantiate(Scheme s)
        {
            if (s.Quantified.Count == 0) return s.Type;
            var fresh = new Subst();
            foreach (var q in s.Quantified) fresh.Bind(q, new TVar(q.Kind));
            return fresh.Apply(s.Type);
        }

        // Checks an expression against a type that is already partly known. Passing the type of a
        // function inwards means the body can rely on the types of its parameters.
        private void CheckExpr(TypeEnv env, Expr expr, Type expected, Subst subst)
        {
            if (expr is Fun f && subst.Resolve(expected) is TFun tf)
            {
                CheckExpr(WithMono(env, f.Param, tf.From), f.Body, tf.To, subst);
                return;
            }
            var actual = InferExpr(env, expr, subst);
            try
            {
                Unify(expected, actual, subst);
            }
            catch (TypeException ex) when (Locate(ex, expr))
            {
                throw;
            }
        }

        // For exception filters, which run from the inside out: gives the error the position of the
        // innermost expression, and does not catch it
        private static bool Locate(TypeException ex, Expr expr)
        {
            if (ex.Position < 0) ex.Position = expr.Position;
            return false;
        }

        private static TypeEnv WithMono(TypeEnv env, string name, Type type)
        {
            var extended = env.Clone();
            extended.Add(name, Scheme.Mono(type));
            return extended;
        }

        private Type InferExpr(TypeEnv env, Expr expr, Subst subst)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            try
            {
                return InferUnlocated(env, expr, subst);
            }
            catch (TypeException ex) when (Locate(ex, expr))
            {
                throw;
            }
        }

        private Type InferUnlocated(TypeEnv env, Expr expr, Subst subst)
        {
            return expr switch
            {
                IntLit => TConst.Int,
                FloatLit => TConst.Float,
                IntInfLit => TConst.IntInf,
                StringLit => TConst.String,
                BoolLit => TConst.Bool,
                UnitLit => TConst.Unit,
                Var v => env.TryGet(v.Name, out var sch) ? Instantiate(sch) : throw new TypeException($"Unbound variable '{v.Name}'" + (v.Name == "or" ? ". The Boolean operator is 'orelse'" : "")),
                Fun f => InferFun(env, f, subst),
                App a => InferApp(env, a, subst),
                Let l => InferLet(env, l, subst),
                LetRec lr => InferLetRec(env, lr, subst),
                IfThenElse ite => InferIfThenElse(env, ite, subst),
                Parsing.Tuple tup => new TTuple(tup.Items.Select(x => InferExpr(env, x, subst)).ToList()),
                ListLit ll => InferList(env, ll, subst),
                RecordLit rl => InferRecord(env, rl, subst),
                RecordAccess ra => FieldType(InferExpr(env, ra.Record, subst), ra.Field, subst),
                Qualify q => InferQualify(env, q, subst),
                Match m => InferMatch(env, m, subst),
                Raise r => InferRaise(env, r, subst),
                Handle h => InferHandle(env, h, subst),
                _ => throw new NotSupportedException($"Cannot infer type for {expr.GetType().Name}")
            };
        }

        private Type InferFun(TypeEnv env, Fun f, Subst subst)
        {
            var param = new TVar();
            return new TFun(param, InferExpr(WithMono(env, f.Param, param), f.Body, subst));
        }

        private Type InferApp(TypeEnv env, App a, Subst subst)
        {
            var func = subst.Resolve(InferExpr(env, a.Func, subst));
            var arg = InferExpr(env, a.Arg, subst);
            func = subst.Resolve(func); // the argument may have determined it
            if (func is not TFun tf)
            {
                if (func is not TVar)
                    throw new TypeException($"Cannot apply a value of type {TypePrinter.Print(subst.Apply(func))}: it is not a function");
                tf = new TFun(arg, new TVar());
                Unify(func, tf, subst);
                return tf.To;
            }
            try
            {
                Unify(tf.From, arg, subst);
            }
            catch (TypeException ex)
            {
                var names = TypePrinter.PrintAll(subst.Apply(tf), subst.Apply(arg));
                throw new TypeException($"Application type mismatch: func {names[0]} applied to arg {names[1]}. {ex.Message}") { Position = a.Arg.Position };
            }
            return tf.To;
        }

        private Type InferLet(TypeEnv env, Let l, Subst subst)
        {
            var annotation = l.TypeAnn == null ? null : ModuleSystem.SchemeFromTypeExpr(l.TypeAnn);
            var type = annotation?.Type ?? new TVar();
            CheckExpr(env, l.Expr, type, subst);
            var body = env.Clone();
            body.Add(l.Name, FinishBinding(env, type, annotation, subst));
            return InferExpr(body, l.Body, subst);
        }

        private Type InferLetRec(TypeEnv env, LetRec lr, Subst subst)
        {
            var annotation = lr.TypeAnn == null ? null : ModuleSystem.SchemeFromTypeExpr(lr.TypeAnn);
            var type = annotation?.Type ?? new TFun(new TVar(), new TVar());
            var inner = env.Clone();
            inner.Add(lr.Name, annotation ?? Scheme.Mono(type));
            CheckExpr(inner, new Fun(lr.Param, lr.FuncBody), type, subst);
            var body = env.Clone();
            body.Add(lr.Name, FinishBinding(env, type, annotation, subst));
            return InferExpr(body, lr.InBody, subst);
        }

        private Type InferIfThenElse(TypeEnv env, IfThenElse ite, Subst subst)
        {
            Unify(TConst.Bool, InferExpr(env, ite.Cond, subst), subst);
            var type = InferExpr(env, ite.Then, subst);
            Unify(type, InferExpr(env, ite.Else, subst), subst);
            return type;
        }

        private Type InferList(TypeEnv env, ListLit ll, Subst subst)
        {
            var elem = new TVar();
            foreach (var item in ll.Items) Unify(elem, InferExpr(env, item, subst), subst);
            return new TList(elem);
        }

        private Type InferRecord(TypeEnv env, RecordLit rl, Subst subst)
        {
            var fields = new Dictionary<string, Type>();
            foreach (var (name, e) in rl.Fields)
            {
                if (!fields.TryAdd(name, InferExpr(env, e, subst))) throw new TypeException($"Record has two fields named '{name}'");
            }
            return new TRecord(fields);
        }

        private static Type FieldType(Type record, string field, Subst subst)
        {
            switch (subst.Resolve(record))
            {
                case TRecord r when r.Fields.TryGetValue(field, out var type): return type;
                case TRecord: throw new TypeException($"Record does not have field '{field}'");
                case TVar: throw new TypeException($"Cannot access field '{field}': the record type is not known here. Use a record pattern instead");
                case var other: throw new TypeException($"Cannot access field '{field}' of non-record type {TypePrinter.Print(subst.Apply(other))}");
            }
        }

        /// <summary>The name under which the type of a built-in function is kept for operators. No program can write or redefine it.</summary>
        internal static string OperatorName(string function) => "operator " + function;

        // M.x is either a member of module M or a field of a record variable M
        private static Type InferQualify(TypeEnv env, Qualify q, Subst subst)
        {
            if (q.IsOperator && env.TryGet(OperatorName(q.FullName), out var op)) return Instantiate(op);
            var isVariable = env.TryGet(q.Module, out var variable);
            var type = isVariable ? subst.Resolve(Instantiate(variable)) : null;
            // Evaluation prefers the field if the variable holds a record, so if that is not known
            // yet, FieldType must report an error even if there is a module with this name
            if (type is TRecord or TVar) return FieldType(type, q.Name, subst);
            if (env.TryGet(q.FullName, out var member)) return Instantiate(member);
            if (type != null) return FieldType(type, q.Name, subst); // reports the error
            throw new TypeException($"Unbound qualified name '{q.Module}.{q.Name}'");
        }

        private Type InferMatch(TypeEnv env, Match m, Subst subst)
        {
            if (m.Cases.Count == 0) throw new TypeException("match must have at least one case");
            var scrutinee = InferExpr(env, m.Scrutinee, subst);
            var result = new TVar();
            InferCases(env, m.Cases, scrutinee, result, subst);
            WarnAboutMissingCases(env, m);
            return result;
        }

        private void WarnAboutMissingCases(TypeEnv env, Match m)
        {
            string Missing(IEnumerable<Pattern> cases)
            {
                var missing = MissingCases.Find(env, cases).Take(MaxMissingCases + 1).ToList();
                if (missing is [PWildcard]) return "other values (_)";
                return string.Join(", ", missing.Take(MaxMissingCases).Select(AstPrinter.Print)) + (missing.Count > MaxMissingCases ? ", ..." : "");
            }

            // A guard can be false, so a case that has one covers nothing for certain
            var list = Missing(m.Cases.Where(c => c.Guard == null).Select(c => c.Pat));
            if (list == "") return;
            var hint = list != Missing(m.Cases.Select(c => c.Pat)) ? ". Cases with 'when' do not count, because the condition can be false" : "";
            Warnings.Add(new Warning(m.Position, $"No case for {list}{hint}"));
        }

        private Type InferRaise(TypeEnv env, Raise r, Subst subst)
        {
            Unify(TConst.Exn, InferExpr(env, r.Expr, subst), subst);
            return new TVar(); // never returns, so it fits anywhere
        }

        private Type InferHandle(TypeEnv env, Handle h, Subst subst)
        {
            var type = InferExpr(env, h.Expr, subst);
            InferCases(env, h.Cases, TConst.Exn, type, subst);
            return type;
        }

        private void InferCases(TypeEnv env, List<(Pattern Pat, Expr? Guard, Expr Expr)> cases, Type scrutinee, Type result, Subst subst)
        {
            foreach (var (pat, guard, branch) in cases)
            {
                var scope = env.Clone();
                var duplicate = pat.Names().GroupBy(n => n).FirstOrDefault(g => g.Count() > 1);
                if (duplicate != null) throw new TypeException($"Variable '{duplicate.Key}' occurs twice in a pattern") { Position = pat.Position };
                InferPattern(env, scope, scrutinee, pat, subst);
                if (guard != null) Unify(TConst.Bool, InferExpr(scope, guard, subst), subst);
                Unify(result, InferExpr(scope, branch, subst), subst);
            }
        }

        // Checks that a pattern fits the type, adding its variables to 'scope'
        private static void InferPattern(TypeEnv env, TypeEnv scope, Type type, Pattern pat, Subst subst)
        {
            try
            {
                InferUnlocatedPattern(env, scope, type, pat, subst);
            }
            catch (TypeException ex) when (ex.Position < 0 && pat.Position >= 0)
            {
                ex.Position = pat.Position;
                throw;
            }
        }

        private static void InferUnlocatedPattern(TypeEnv env, TypeEnv scope, Type type, Pattern pat, Subst subst)
        {
            switch (pat)
            {
                case PWildcard: return;
                case PVar pv: scope.Add(pv.Name, Scheme.Mono(type)); return;
                case PInt: Unify(type, TConst.Int, subst); return;
                case PFloat: Unify(type, TConst.Float, subst); return;
                case PIntInf: Unify(type, TConst.IntInf, subst); return;
                case PString: Unify(type, TConst.String, subst); return;
                case PBool: Unify(type, TConst.Bool, subst); return;
                case PUnit: Unify(type, TConst.Unit, subst); return;
                case PTuple pt:
                    var items = pt.Items.Select(_ => (Type)new TVar()).ToList();
                    Unify(type, new TTuple(items), subst);
                    for (int i = 0; i < items.Count; i++) InferPattern(env, scope, items[i], pt.Items[i], subst);
                    return;
                case PList pl:
                    var elem = new TVar();
                    Unify(type, new TList(elem), subst);
                    foreach (var item in pl.Items) InferPattern(env, scope, elem, item, subst);
                    return;
                case PListCons plc:
                    var head = new TVar();
                    Unify(type, new TList(head), subst);
                    InferPattern(env, scope, head, plc.Head, subst);
                    InferPattern(env, scope, type, plc.Tail, subst);
                    return;
                case PRecord pr:
                    var fields = new Dictionary<string, Type>();
                    foreach (var (name, _) in pr.Fields)
                    {
                        if (!fields.TryAdd(name, new TVar())) throw new TypeException($"Record pattern has two fields named '{name}'");
                    }
                    Unify(type, new TRecord(fields), subst);
                    foreach (var (name, fieldPat) in pr.Fields) InferPattern(env, scope, fields[name], fieldPat, subst);
                    return;
                case PCtor pc:
                    InferConstructorPattern(env, scope, type, pc, subst);
                    return;
                default:
                    throw new NotSupportedException($"Unsupported pattern {pat.GetType().Name}");
            }
        }

        private static void InferConstructorPattern(TypeEnv env, TypeEnv scope, Type type, PCtor pc, Subst subst)
        {
            var name = pc.FullName;
            if (!env.TryGet(name, out var scheme)) throw new TypeException($"Unknown constructor '{name}' in pattern");
            static bool IsData(Type t) => t is TAdt || t is TConst c && c.Name == TConst.Exn.Name;

            var ctor = Instantiate(scheme);
            if (IsData(ctor))
            {
                if (pc.Payload != null) throw new TypeException($"Constructor '{name}' does not take a payload");
                Unify(type, ctor, subst);
            }
            else if (ctor is TFun tf && IsData(tf.To))
            {
                if (pc.Payload == null)
                    throw new TypeException($"Constructor '{name}' needs a payload pattern, for example '{name} _'");
                Unify(type, tf.To, subst);
                InferPattern(env, scope, tf.From, pc.Payload, subst);
            }
            else
            {
                throw new TypeException($"'{name}' is not a constructor");
            }
        }

        // Makes two types equal by binding variables, or throws if that is impossible
        private static void Unify(Type expected, Type actual, Subst subst)
        {
            var a = subst.Resolve(expected);
            var b = subst.Resolve(actual);
            if (ReferenceEquals(a, b)) return;
            switch (a, b)
            {
                case (TVar va, TVar vb):
                    if (va.Id == vb.Id) return;
                    // Keep the more constrained variable
                    if (va.Kind > vb.Kind) subst.Bind(vb, va); else subst.Bind(va, vb);
                    return;
                case (TVar va, _): BindVar(va, b, subst); return;
                case (_, TVar vb): BindVar(vb, a, subst); return;
                case (TConst ca, TConst cb) when ca.Name == cb.Name: return;
                case (TFun fa, TFun fb):
                    Unify(fa.From, fb.From, subst);
                    Unify(fa.To, fb.To, subst);
                    return;
                case (TTuple ta, TTuple tb):
                    if (ta.Items.Count != tb.Items.Count) throw new TypeException($"Tuple lengths differ: {ta.Items.Count} vs {tb.Items.Count}");
                    UnifyAll(ta.Items, tb.Items, subst);
                    return;
                case (TList la, TList lb): Unify(la.Elem, lb.Elem, subst); return;
                case (TSet sa, TSet sb): Unify(sa.Elem, sb.Elem, subst); return;
                case (TMap ma, TMap mb):
                    Unify(ma.Key, mb.Key, subst);
                    Unify(ma.Value, mb.Value, subst);
                    return;
                case (TRecord ra, TRecord rb):
                    if (ra.Fields.Count != rb.Fields.Count) throw new TypeException("Record field counts differ");
                    foreach (var (name, type) in ra.Fields)
                    {
                        if (!rb.Fields.TryGetValue(name, out var other)) throw new TypeException($"Record missing field {name}");
                        Unify(type, other, subst);
                    }
                    return;
                case (TAdt aa, TAdt ab) when aa.Name == ab.Name:
                    if (aa.TypeArgs.Count != ab.TypeArgs.Count)
                        throw new TypeException($"Type '{aa.Name}' is used with {aa.TypeArgs.Count} and with {ab.TypeArgs.Count} type arguments");
                    UnifyAll(aa.TypeArgs, ab.TypeArgs, subst);
                    return;
                default:
                    var names = TypePrinter.PrintAll(subst.Apply(a), subst.Apply(b));
                    throw new TypeException($"Type mismatch: {names[0]} vs {names[1]}");
            }
        }

        private static void UnifyAll(IReadOnlyList<Type> a, IReadOnlyList<Type> b, Subst subst)
        {
            for (int i = 0; i < a.Count; i++) Unify(a[i], b[i], subst);
        }

        private static void BindVar(TVar v, Type t, Subst subst)
        {
            var applied = subst.Apply(t);
            if (Scheme.TypeVars(applied).Any(x => x.Id == v.Id))
            {
                var names = TypePrinter.PrintAll(v, applied);
                throw new TypeException($"Occurs check failed: {names[0]} would have to equal {names[1]}, an infinite type");
            }
            if (v.Kind >= TypeKind.Ordered)
            {
                // The most demanding kind that the type has
                var kind = t switch
                {
                    TConst c when c.Name == TConst.Int.Name || c.Name == TConst.IntInf.Name => TypeKind.Integral,
                    TConst c when c.Name == TConst.Float.Name => TypeKind.Numeric,
                    TConst c when c.Name == TConst.String.Name => TypeKind.Ordered,
                    _ => TypeKind.Any
                };
                if (kind < v.Kind)
                {
                    var wanted = v.Kind switch
                    {
                        TypeKind.Integral => "an integer (int or intinf)",
                        TypeKind.Numeric => "a number (int, float or intinf)",
                        _ => "a number or a string"
                    };
                    throw new TypeException($"Expected {wanted} but got {TypePrinter.Print(applied)}");
                }
            }
            if (v.Kind == TypeKind.Equality) RequireEquality(applied, applied, subst);
            subst.Bind(v, t);
        }

        // Checks that values of a type can be compared with '=', which excludes functions. The
        // variables in the type then need equality too. 'whole' is the type for the error message.
        private static void RequireEquality(Type type, Type whole, Subst subst)
        {
            type = subst.Resolve(type);
            string? reason = type switch
            {
                TFun => "functions cannot be compared",
                TConst c when c.Name == TConst.Exn.Name || c.Name == TConst.InStream.Name || c.Name == TConst.OutStream.Name => $"values of type {c.Name} cannot be compared",
                TAdt a when !subst.HasEquality(a.Name) => $"values of type {a.Name} can contain functions",
                _ => null
            };
            if (reason != null) throw new TypeException($"Type {TypePrinter.Print(subst.Apply(whole))} does not support equality: {reason}");
            if (type is TVar { Kind: TypeKind.Any } v) subst.Bind(v, new TVar(TypeKind.Equality));
            type.MapChildren(child =>
            {
                RequireEquality(child, whole, subst);
                return child;
            });
        }
    }
}
