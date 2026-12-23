using System;
using System.Collections.Generic;
using System.Linq;

namespace AttoML.Core.Types
{
    /// <summary>
    /// Pretty-prints types with conventional type variable names ('a, 'b, 'c, ...)
    /// instead of internal IDs ('a6769, 'a6770, ...).
    /// </summary>
    public static class TypePrinter
    {
        /// <summary>
        /// Print a type with pretty type variable names.
        /// Type variables are named in order of first appearance: 'a, 'b, 'c, ...
        /// </summary>
        public static string Print(Type type)
        {
            if (type == null) return "<unknown>";

            return PrintAll(type)[0];
        }

        /// <summary>
        /// Print several types that share variables, as in an error message, using the same names in each.
        /// </summary>
        public static string[] PrintAll(params Type[] types)
        {
            var nameMap = NameVars(types.SelectMany(Scheme.TypeVars));
            return types.Select(t => PrintType(t, nameMap)).ToArray();
        }

        /// <summary>
        /// Names variables 'a, 'b, ... in order of first appearance. Those that need equality are
        /// written ''a. Those that stand for a few types only are 'ord, 'num or 'integral, then 'num2, ...
        /// </summary>
        private static Dictionary<int, string> NameVars(IEnumerable<TVar> vars)
        {
            var names = new Dictionary<int, string>();
            int general = 0;
            var special = new Dictionary<TypeKind, int>();
            string Special(string name, TypeKind kind)
            {
                int count = special[kind] = special.GetValueOrDefault(kind) + 1;
                return count == 1 ? name : name + count;
            }
            foreach (var v in vars)
            {
                if (names.ContainsKey(v.Id)) continue;
                names[v.Id] = v.Kind switch
                {
                    TypeKind.Ordered => Special("'ord", v.Kind),
                    TypeKind.Numeric => Special("'num", v.Kind),
                    TypeKind.Integral => Special("'integral", v.Kind),
                    TypeKind.Equality => "'" + GenerateName(general++),
                    _ => GenerateName(general++)
                };
            }
            return names;
        }

        /// <summary>
        /// Print a type scheme with pretty quantified variable names.
        /// </summary>
        public static string Print(Scheme scheme)
        {
            if (scheme.Quantified.Count == 0)
                return Print(scheme.Type);

            // Quantified variables first, so they get 'a, 'b, 'c, ...
            var nameMap = NameVars(scheme.Quantified.Concat(Scheme.TypeVars(scheme.Type)));

            var quantNames = string.Join(" ", scheme.Quantified.Select(v => nameMap[v.Id]));
            return $"forall {quantNames}. {PrintType(scheme.Type, nameMap)}";
        }

        /// <summary>
        /// Generate a pretty type variable name from an index.
        /// 0 -> 'a, 1 -> 'b, ..., 25 -> 'z, 26 -> 'aa, 27 -> 'ab, ...
        /// </summary>
        public static string GenerateName(int index)
        {
            if (index < 0) return "'?";

            if (index < 26)
                return $"'{(char)('a' + index)}";

            // For index >= 26: 'aa, 'ab, 'ac, ..., 'az, 'ba, 'bb, ...
            int first = (index / 26) - 1;
            int second = index % 26;
            return $"'{(char)('a' + first)}{(char)('a' + second)}";
        }

        /// <summary>
        /// Print a type using the given name map for type variables.
        /// </summary>
        public static string PrintType(Type t, Dictionary<int, string> nameMap)
        {
            return t switch
            {
                TVar v => nameMap.TryGetValue(v.Id, out var name) ? name : $"'a{v.Id}",
                TConst c => c.Name,
                TFun f => FormatFun(f, nameMap),
                TTuple tt => $"({string.Join(", ", tt.Items.Select(i => PrintType(i, nameMap)))})",
                TList tl => $"[{PrintType(tl.Elem, nameMap)}]",
                TSet ts => $"{PrintType(ts.Elem, nameMap)} set",
                TMap tm => $"({PrintType(tm.Key, nameMap)}, {PrintType(tm.Value, nameMap)}) map",
                TRecord tr => "{" + string.Join(", ", tr.Fields.Select(kv => $"{kv.Key}: {PrintType(kv.Value, nameMap)}")) + "}",
                TAdt ta => FormatAdt(ta, nameMap),
                _ => t.ToString()
            };
        }

        private static string FormatFun(TFun f, Dictionary<int, string> nameMap)
        {
            // Add parentheses around function arguments if they are also functions
            var fromStr = f.From is TFun ? $"({PrintType(f.From, nameMap)})" : PrintType(f.From, nameMap);
            return $"{fromStr} -> {PrintType(f.To, nameMap)}";
        }

        private static string FormatAdt(TAdt ta, Dictionary<int, string> nameMap)
        {
            if (ta.TypeArgs.Count == 0)
                return ta.Name;

            // For single type arg, no parens needed: 'a option
            // For multiple type args, use parens: ('a, 'b) either
            if (ta.TypeArgs.Count == 1)
                return $"{PrintType(ta.TypeArgs[0], nameMap)} {ta.Name}";

            var args = string.Join(", ", ta.TypeArgs.Select(a => PrintType(a, nameMap)));
            return $"({args}) {ta.Name}";
        }
    }
}
