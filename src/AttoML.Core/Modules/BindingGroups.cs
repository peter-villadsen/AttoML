using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AttoML.Core.Parsing;

namespace AttoML.Core.Modules
{
    /// <summary>Orders the bindings of a structure by dependency, for type inference.</summary>
    internal static class BindingGroups
    {
        /// <summary>
        /// Splits bindings into groups of mutually recursive ones, each after the groups it refers
        /// to. These are the strongly connected components found by Tarjan's algorithm.
        /// </summary>
        public static List<List<(string Name, Expr Expr, TypeExpr? TypeAnn)>> Order(IReadOnlyList<(string Name, Expr Expr, TypeExpr? TypeAnn)> bindings)
        {
            var byName = bindings.ToDictionary(b => b.Name);
            var index = new Dictionary<string, int>();
            var low = new Dictionary<string, int>();
            var stack = new Stack<string>();
            var groups = new List<List<(string, Expr, TypeExpr?)>>();

            void Visit(string name)
            {
                index[name] = low[name] = index.Count;
                stack.Push(name);
                foreach (var used in FreeNames(byName[name].Expr))
                {
                    if (!byName.ContainsKey(used)) continue;
                    if (!index.ContainsKey(used))
                    {
                        Visit(used);
                        low[name] = Math.Min(low[name], low[used]);
                    }
                    else if (stack.Contains(used))
                    {
                        low[name] = Math.Min(low[name], index[used]);
                    }
                }
                if (low[name] != index[name]) return;
                var group = new List<(string, Expr, TypeExpr?)>();
                string member;
                do
                {
                    member = stack.Pop();
                    group.Add(byName[member]);
                } while (member != name);
                groups.Add(group);
            }

            foreach (var b in bindings)
            {
                if (!index.ContainsKey(b.Name)) Visit(b.Name);
            }
            return groups;
        }

        /// <summary>The names an expression uses but does not bind itself.</summary>
        private static HashSet<string> FreeNames(Expr expr)
        {
            var free = new HashSet<string>();
            void Use(string name, ImmutableHashSet<string> bound)
            {
                if (!bound.Contains(name)) free.Add(name);
            }
            void VisitCases(List<(Pattern Pat, Expr? Guard, Expr Expr)> cases, ImmutableHashSet<string> bound)
            {
                foreach (var (pat, guard, body) in cases)
                {
                    var scope = bound.Union(Bound(pat));
                    if (guard != null) Visit(guard, scope);
                    Visit(body, scope);
                }
            }
            void Visit(Expr e, ImmutableHashSet<string> bound)
            {
                switch (e)
                {
                    case Var v: Use(v.Name, bound); break;
                    case Qualify q: Use(q.Module, bound); break; // may be a field of a record member
                    case Fun f: Visit(f.Body, bound.Add(f.Param)); break;
                    case App a: Visit(a.Func, bound); Visit(a.Arg, bound); break;
                    case Let l: Visit(l.Expr, bound); Visit(l.Body, bound.Add(l.Name)); break;
                    case LetRec lr:
                        Visit(lr.FuncBody, bound.Add(lr.Name).Add(lr.Param));
                        Visit(lr.InBody, bound.Add(lr.Name));
                        break;
                    case IfThenElse ite: Visit(ite.Cond, bound); Visit(ite.Then, bound); Visit(ite.Else, bound); break;
                    case Parsing.Tuple t: t.Items.ForEach(x => Visit(x, bound)); break;
                    case ListLit l: l.Items.ForEach(x => Visit(x, bound)); break;
                    case RecordLit r: r.Fields.ForEach(x => Visit(x.Expr, bound)); break;
                    case RecordAccess ra: Visit(ra.Record, bound); break;
                    case Raise r: Visit(r.Expr, bound); break;
                    case Match m:
                        Visit(m.Scrutinee, bound);
                        VisitCases(m.Cases, bound);
                        break;
                    case Handle h:
                        Visit(h.Expr, bound);
                        VisitCases(h.Cases, bound);
                        break;
                }
            }
            Visit(expr, ImmutableHashSet<string>.Empty);
            return free;
        }

        private static IEnumerable<string> Bound(Pattern pattern) => pattern switch
        {
            PVar v => new[] { v.Name },
            PTuple t => t.Items.SelectMany(Bound),
            PList l => l.Items.SelectMany(Bound),
            PListCons c => Bound(c.Head).Concat(Bound(c.Tail)),
            PRecord r => r.Fields.SelectMany(f => Bound(f.Pat)),
            PCtor { Payload: { } payload } => Bound(payload),
            _ => Enumerable.Empty<string>()
        };
    }
}
