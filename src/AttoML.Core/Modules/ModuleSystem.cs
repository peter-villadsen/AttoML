using AttoML.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using AttoML.Core.Parsing;
using AttoML.Core.Types;
using TypeT = AttoML.Core.Types.Type;

namespace AttoML.Core.Modules
{
    public sealed class SignatureInfo
    {
        public string Name { get; }
        public IReadOnlyDictionary<string, Scheme?> Members { get; }
        public SignatureInfo(string name, IReadOnlyDictionary<string, Scheme?> members){ Name=name; Members=members; }
    }

    public sealed class StructureInfo
    {
        public string Name { get; }
        // Preserve declared order of bindings for intra-structure references
        public IReadOnlyList<(string Name, Expr Expr, Parsing.TypeExpr? TypeAnn)> OrderedBindings { get; }
        // Fast lookup by name for signature checks
        public IReadOnlyDictionary<string, (Expr Expr, Parsing.TypeExpr? TypeAnn)> BindingsByName { get; }
        public string? SigName { get; }
        public StructureInfo(string name, IReadOnlyList<(string, Expr, Parsing.TypeExpr?)> orderedBindings, string? sigName)
        {
            Name = name;
            OrderedBindings = orderedBindings;
            BindingsByName = orderedBindings.ToDictionary(x => x.Item1, x => (x.Item2, x.Item3));
            SigName = sigName;
        }
    }

    public sealed class ModuleSystem
    {
        public Dictionary<string, SignatureInfo> Signatures { get; } = new();
        public Dictionary<string, StructureInfo> Structures { get; } = new();
        public Dictionary<string, (string TypeName, List<TVar> TypeParams, List<(string Ctor, TypeT? Payload)> Ctors)> Adts { get; } = new();
        public Dictionary<string, TypeT?> Exceptions { get; } = new(); // name -> payload type (null for none)

        public void LoadDecls(IEnumerable<ModuleDecl> decls)
        {
            foreach (var d in decls)
            {
                switch (d)
                {
                    case SignatureDecl sd:
                        var mem = new Dictionary<string, Scheme?>();
                        foreach (var v in sd.Vals)
                        {
                            mem[v.Name] = v.Type == null ? null : SchemeFromTypeExpr(v.Type);
                        }
                        Signatures[sd.Name] = new SignatureInfo(sd.Name, mem);
                        break;
                    case StructureDecl st:
                        CheckDistinct(st.Bindings.Select(b => b.Name), $"Structure {st.Name}");
                        var ord = st.Bindings.Select(x => (x.Name, x.Expr, x.TypeAnn)).ToList();
                        Structures[st.Name] = new StructureInfo(st.Name, ord, st.SigName);
                        break;
                    case AttoML.Core.Parsing.TypeDecl td:
                        CheckDistinct(td.Ctors.Select(c => c.Name), $"Datatype {td.Name}");
                        // Create type parameter mapping for this ADT
                        var typeParams = new List<TVar>();
                        var typeParamMap = new Dictionary<string, TVar>();
                        foreach (var tpName in td.TypeParams)
                        {
                            var tvar = new TVar();
                            typeParams.Add(tvar);
                            typeParamMap[tpName] = tvar;
                        }

                        var ctors = new List<(string, TypeT?)>();
                        foreach (var c in td.Ctors)
                        {
                            if (c.PayloadType != null)
                            {
                                var payloadT = TypeFromTypeExpr(c.PayloadType, typeParamMap);
                                ctors.Add((c.Name, payloadT));
                            }
                            else
                            {
                                ctors.Add((c.Name, null));
                            }
                        }
                        Adts[td.Name] = (td.Name, typeParams, ctors);
                        break;
                    case ExceptionDecl ed:
                        Exceptions[ed.Name] = ed.PayloadType == null ? null : TypeFromTypeExpr(ed.PayloadType);
                        break;
                    case OpenDecl:
                        // open is processed in the frontend by injecting qualified names
                        break;
                }
            }
        }

        private static void CheckDistinct(IEnumerable<string> names, string owner)
        {
            var duplicate = names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null) throw new ModuleException($"{owner} defines '{duplicate.Key}' twice");
        }

        /// <summary>
        /// Infers the types of all declarations in this compilation, and returns the environment
        /// extended with them and with the members of opened modules.
        /// </summary>
        public TypeEnv InjectStructuresInto(TypeEnv env, TypeInference ti, IEnumerable<ModuleDecl>? declsForOpen = null)
        {
            var e = env.Clone();
            // Constructors first, so that structures can use them
            foreach (var (name, scheme) in ConstructorSchemes()) e.Add(name, scheme);
            FindEqualityTypes(e);
            foreach (var adt in Adts.Values) e.SetConstructors(adt.TypeName, adt.Ctors.Select(c => (c.Ctor, c.Payload != null)).ToList());
            foreach (var s in Structures.Values) InferStructure(s, e, ti);
            // Structures are evaluated before anything is opened, so opening comes last here too
            if (declsForOpen != null) ApplyOpens(e, declsForOpen);
            return e;
        }

        /// <summary>The types of ADT constructors, both as Ctor and Type.Ctor, and of exception constructors.</summary>
        public IEnumerable<(string Name, Scheme Scheme)> ConstructorSchemes()
        {
            foreach (var c in Adts.Values.SelectMany(ConstructorSchemes)) yield return c;
            foreach (var (name, payload) in Exceptions)
            {
                yield return (name, Scheme.Mono(payload == null ? TConst.Exn : new TFun(payload, TConst.Exn)));
            }
        }

        /// <summary>The types of the constructors of one ADT.</summary>
        public IEnumerable<(string Name, Scheme Scheme)> ConstructorSchemes((string TypeName, List<TVar> TypeParams, List<(string Ctor, TypeT? Payload)> Ctors) adt)
        {
            var adtType = new TAdt(adt.TypeName, adt.TypeParams);
            foreach (var (ctor, payload) in adt.Ctors)
            {
                // Some : forall 'a. 'a -> 'a option, None : forall 'a. 'a option
                var scheme = new Scheme(adt.TypeParams, payload == null ? adtType : new TFun(payload, adtType));
                yield return (ctor, scheme);
                yield return ($"{adt.TypeName}.{ctor}", scheme);
            }
        }

        // A datatype supports '=' unless a constructor can hold something that does not. Type
        // parameters are checked where the type is used: 'int box' can support it when 'exn box' does not.
        private void FindEqualityTypes(TypeEnv env)
        {
            bool Supports(TypeT type) => type switch
            {
                TFun => false,
                TConst c => c.Name != TConst.Exn.Name && c.Name != TConst.InStream.Name && c.Name != TConst.OutStream.Name,
                TAdt a => env.HasEquality(a.Name) && a.TypeArgs.All(Supports),
                TTuple t => t.Items.All(Supports),
                TList l => Supports(l.Elem),
                TSet s => Supports(s.Elem),
                TMap m => Supports(m.Key) && Supports(m.Value),
                TRecord r => r.Fields.Values.All(Supports),
                _ => true
            };

            // Datatypes can refer to each other, so start optimistically and repeat until nothing changes
            foreach (var adt in Adts.Values) env.SetEquality(adt.TypeName, true);
            bool changed;
            do
            {
                changed = false;
                foreach (var adt in Adts.Values)
                {
                    if (!env.HasEquality(adt.TypeName) || adt.Ctors.All(c => c.Payload == null || Supports(c.Payload))) continue;
                    env.SetEquality(adt.TypeName, false);
                    changed = true;
                }
            } while (changed);
        }

        /// <summary>Adds the members of opened modules under their unqualified names.</summary>
        public static void ApplyOpens(TypeEnv env, IEnumerable<ModuleDecl> decls)
        {
            foreach (var open in decls.OfType<OpenDecl>())
            {
                var prefix = open.Name + ".";
                foreach (var qualified in env.Names.Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                {
                    if (env.TryGet(qualified, out var scheme)) env.Add(qualified.Substring(prefix.Length), scheme);
                }
            }
        }

        private void InferStructure(StructureInfo s, TypeEnv env, TypeInference ti)
        {
            // Members see each other unqualified. Each group of mutually recursive members is
            // inferred together, after the groups it depends on, so that it sees their full types.
            var local = env.Clone();
            foreach (var group in BindingGroups.Order(s.OrderedBindings))
            {
                var schemes = ti.InferBindings(local, group, recursive: true, owner: s.Name);
                for (int i = 0; i < group.Count; i++)
                {
                    local.Add(group[i].Name, schemes[i]);
                    env.Add($"{s.Name}.{group[i].Name}", schemes[i]);
                }
            }

            if (s.SigName == null) return;
            if (!Signatures.TryGetValue(s.SigName, out var sig))
                throw new ModuleException($"Structure {s.Name}: unknown signature {s.SigName}");
            foreach (var (name, required) in sig.Members)
            {
                if (!local.TryGet(name, out var actual) || !s.BindingsByName.ContainsKey(name))
                    throw new ModuleException($"Structure {s.Name} missing member {name} required by signature {sig.Name}");
                if (required == null) continue;
                if (!ti.IsInstance(actual, required, local))
                    throw new ModuleException($"Structure {s.Name}: member {name} has type {TypePrinter.Print(actual.Type)}, but signature {sig.Name} requires {TypePrinter.Print(required.Type)}");
                env.Add($"{s.Name}.{name}", required);
            }
        }

        /// <summary>
        /// The type written in an annotation. Its type variables are universally quantified:
        /// 'a -> 'a promises to work for every 'a.
        /// </summary>
        public static Scheme SchemeFromTypeExpr(TypeExpr te)
        {
            var vars = new Dictionary<string, TVar>();
            void Collect(TypeExpr t)
            {
                switch (t)
                {
                    case TypeVar v: vars.TryAdd(v.Name, new TVar(v.Name.StartsWith('\'') ? TypeKind.Equality : TypeKind.Any)); break;
                    case TypeArrow a: Collect(a.From); Collect(a.To); break;
                    case TypeTuple tt: tt.Items.ForEach(Collect); break;
                    case TypeApp app: app.Args.ForEach(Collect); break;
                }
            }
            Collect(te);
            return new Scheme(vars.Values.ToList(), TypeFromTypeExpr(te, vars));
        }

        public static TypeT TypeFromTypeExpr(TypeExpr te, Dictionary<string, TVar>? typeParamMap = null)
        {
            return te switch
            {
                TypeName tn => tn.Name switch
                {
                    "int" => TConst.Int,
                    "bool" => TConst.Bool,
                    "float" => TConst.Float,
                    "string" => TConst.String,
                    "intinf" => TConst.IntInf,
                    "unit" => TConst.Unit,
                    "exn" => TConst.Exn,
                    "instream" => TConst.InStream,
                    "outstream" => TConst.OutStream,
                    // Treat any other name as an ADT reference (supports recursive payloads like Expr)
                    _ => new TAdt(tn.Name)
                },
                TypeVar tv => typeParamMap != null && typeParamMap.TryGetValue(tv.Name, out var tvar)
                    ? tvar
                    : throw new ModuleException($"Unbound type variable '{tv.Name}"),
                TypeArrow ta => new TFun(TypeFromTypeExpr(ta.From, typeParamMap), TypeFromTypeExpr(ta.To, typeParamMap)),
                TypeTuple tt => new TTuple(tt.Items.Select(t => TypeFromTypeExpr(t, typeParamMap)).ToList()),
                TypeApp tapp => (tapp.Constructor, tapp.Args.Select(t => TypeFromTypeExpr(t, typeParamMap)).ToList()) switch
                {
                    // Builtin types. "(t1, t2) list" is a list of tuples, since list takes one argument.
                    ("list", var args) => new TList(args.Count == 1 ? args[0] : new TTuple(args)),
                    ("set", var args) => new TSet(args.Count == 1 ? args[0] : new TTuple(args)),
                    ("map", { Count: 2 } args) => new TMap(args[0], args[1]),
                    // All others are ADTs, such as option, result and user-defined types
                    (var ctor, var args) => new TAdt(ctor, args)
                },
                _ => throw new ModuleException("Unknown type expr")
            };
        }
    }
}
