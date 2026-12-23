using System;
using System.Collections.Generic;
using System.Linq;

namespace AttoML.Core.Types
{
    public abstract class Type
    {
        public abstract override string ToString();
    }

    public static class TypeExtensions
    {
        /// <summary>Applies a function to the types that a type directly consists of.</summary>
        public static Type MapChildren(this Type type, Func<Type, Type> map) => type switch
        {
            TFun f => new TFun(map(f.From), map(f.To)),
            TTuple tt => new TTuple(tt.Items.Select(map).ToList()),
            TList tl => new TList(map(tl.Elem)),
            TSet ts => new TSet(map(ts.Elem)),
            TMap tm => new TMap(map(tm.Key), map(tm.Value)),
            TRecord tr => new TRecord(tr.Fields.ToDictionary(kv => kv.Key, kv => map(kv.Value))),
            TAdt ta when ta.TypeArgs.Count > 0 => new TAdt(ta.Name, ta.TypeArgs.Select(map).ToList()),
            _ => type
        };
    }

    /// <summary>The types that a type variable can stand for. Each kind includes the ones after it.</summary>
    public enum TypeKind
    {
        /// <summary>'a: all types.</summary>
        Any,
        /// <summary>''a: types with values that can be compared with '=', so without functions.</summary>
        Equality,
        /// <summary>'ord: types that can be compared with '&lt;', which are the numbers and string.</summary>
        Ordered,
        /// <summary>'num: int, float and intinf.</summary>
        Numeric,
        /// <summary>'integral: int and intinf.</summary>
        Integral
    }

    public sealed class TVar : Type
    {
        private static int _nextId = 0;
        public int Id { get; }
        public TypeKind Kind { get; }
        public TVar(TypeKind kind = TypeKind.Any)
        {
            Id = System.Threading.Interlocked.Increment(ref _nextId);
            Kind = kind;
        }
        public override string ToString() => Kind switch
        {
            TypeKind.Ordered => $"'ord{Id}",
            TypeKind.Numeric => $"'num{Id}",
            TypeKind.Integral => $"'integral{Id}",
            TypeKind.Equality => $"''a{Id}",
            _ => $"'a{Id}"
        };
    }

    public sealed class TConst : Type
    {
        public string Name { get; }
        public TConst(string name){ Name = name; }
        public override string ToString() => Name;
        public static readonly TConst Int = new("int");
        public static readonly TConst Bool = new("bool");
        public static readonly TConst Float = new("float");
        public static readonly TConst String = new("string");
        public static readonly TConst Unit = new("unit");
        public static readonly TConst Exn = new("exn");
        public static readonly TConst IntInf = new("intinf");
        public static readonly TConst InStream = new("instream");
        public static readonly TConst OutStream = new("outstream");
    }

    public sealed class TSet : Type
    {
        public Type Elem { get; }
        public TSet(Type elem){ Elem=elem; }
        public override string ToString() => Elem.ToString() + " set";
    }

    public sealed class TMap : Type
    {
        public Type Key { get; }
        public Type Value { get; }
        public TMap(Type key, Type value){ Key=key; Value=value; }
        public override string ToString() => $"({Key}, {Value}) map";
    }

    public sealed class TFun : Type
    {
        public Type From { get; }
        public Type To { get; }
        public TFun(Type from, Type to){ From=from; To=to; }
        public override string ToString()
        {
            // Add parentheses around the From type if it's a function type
            // to correctly represent (A -> B) -> C vs A -> (B -> C)
            var fromStr = From is TFun ? $"({From})" : From.ToString();
            return $"{fromStr} -> {To}";
        }
    }

    public sealed class TTuple : Type
    {
        public IReadOnlyList<Type> Items { get; }
        public TTuple(IReadOnlyList<Type> items){ Items=items; }
        public override string ToString() => $"(" + string.Join(", ", Items.Select(x=>x.ToString())) + ")";
    }

    public sealed class TList : Type
    {
        public Type Elem { get; }
        public TList(Type elem){ Elem=elem; }
        public override string ToString() => $"[" + Elem.ToString() + "]";
    }

    public sealed class TRecord : Type
    {
        public IReadOnlyDictionary<string, Type> Fields { get; }
        public TRecord(IReadOnlyDictionary<string, Type> fields){ Fields=fields; }
        public override string ToString() => "{" + string.Join(", ", Fields.Select(kv => kv.Key+": "+kv.Value)) + "}";
    }

    public sealed class TAdt : Type
    {
        public string Name { get; }
        public IReadOnlyList<Type> TypeArgs { get; }
        public TAdt(string name, IReadOnlyList<Type>? args = null){ Name=name; TypeArgs=args ?? Array.Empty<Type>(); }
        public override string ToString() => TypeArgs.Count==0 ? Name : Name + "<" + string.Join(", ", TypeArgs.Select(a=>a.ToString())) + ">";
    }

    public sealed class Scheme
    {
        public IReadOnlyList<TVar> Quantified { get; }
        public Type Type { get; }
        /// <summary>The variables of the type that are not quantified, and so belong to an enclosing scope.</summary>
        public IReadOnlyList<TVar> Free { get; }

        public Scheme(IReadOnlyList<TVar> qs, Type t)
        {
            Quantified = qs;
            Type = t;
            Free = TypeVars(t).Where(v => qs.All(q => q.Id != v.Id)).ToList();
        }

        /// <summary>A scheme that always has the same type.</summary>
        public static Scheme Mono(Type t) => new(Array.Empty<TVar>(), t);

        /// <summary>A scheme quantified over all variables of the type. For types that depend on no enclosing scope.</summary>
        public static Scheme Close(Type t) => new(TypeVars(t), t);

        public override string ToString() => TypePrinter.Print(this);

        /// <summary>The distinct variables of a type, in order of appearance.</summary>
        public static List<TVar> TypeVars(Type type)
        {
            var seen = new HashSet<int>();
            var result = new List<TVar>();
            void Visit(Type t)
            {
                switch (t)
                {
                    case TVar v: if (seen.Add(v.Id)) result.Add(v); break;
                    case TFun f: Visit(f.From); Visit(f.To); break;
                    case TTuple tt: foreach (var i in tt.Items) Visit(i); break;
                    case TList tl: Visit(tl.Elem); break;
                    case TSet ts: Visit(ts.Elem); break;
                    case TMap tm: Visit(tm.Key); Visit(tm.Value); break;
                    case TRecord tr: foreach (var i in tr.Fields.Values) Visit(i); break;
                    case TAdt ta: foreach (var i in ta.TypeArgs) Visit(i); break;
                }
            }
            Visit(type);
            return result;
        }
    }

    /// <summary>
    /// What unification has learned about type variables. Each variable is bound at most once, and
    /// never to a type that contains it, so applying the substitution always terminates.
    /// </summary>
    public sealed class Subst
    {
        private readonly Dictionary<int, Type> _map = new();
        private readonly TypeEnv? _env;

        /// <param name="env">Tells which datatypes can be compared with '='.</param>
        public Subst(TypeEnv? env = null) { _env = env; }

        internal bool HasEquality(string datatype) => _env == null || _env.HasEquality(datatype);

        internal void Bind(TVar v, Type t) => _map.Add(v.Id, t);

        /// <summary>Follows variable bindings until reaching an unbound variable or a type constructor.</summary>
        public Type Resolve(Type t)
        {
            while (t is TVar v && _map.TryGetValue(v.Id, out var bound)) t = bound;
            return t;
        }

        /// <summary>Replaces all bound variables in the type.</summary>
        public Type Apply(Type type)
        {
            return Resolve(type).MapChildren(Apply);
        }
    }
}
