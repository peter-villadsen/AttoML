using System;
using System.Linq;
using AttoML.Core.Lexer;
using AttoML.Core.Modules;
using AttoML.Core.Parsing;
using AttoML.Core.Types;

namespace AttoML.Core
{
    public sealed class Frontend
    {
        public TypeEnv BaseTypeEnv { get; private set; } = new TypeEnv();

        // Signatures declared so far, so that later inputs can use them
        private System.Collections.Generic.Dictionary<string, SignatureInfo> _signatures = new();

        // The constructors of the datatypes declared so far, with their types
        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<(string Name, Scheme Scheme)>> _datatypes = new();
        private int _replacedTypes;

        private readonly System.Collections.Generic.List<Warning> _warnings = new();

        /// <summary>The warnings about the source text compiled last, in the order of the text.</summary>
        public System.Collections.Generic.IReadOnlyList<Warning> Warnings => _warnings.Distinct().OrderBy(w => w.Position).ToList();

        public Frontend()
        {
            // Preload base types for builtins (qualified names)
            var intT = Types.TConst.Int;
            var boolT = Types.TConst.Bool;
            var floatT = Types.TConst.Float;
            var strT = Types.TConst.String;
            var intInfT = Types.TConst.IntInf;
            var unitT = Types.TConst.Unit;
            var exnT = Types.TConst.Exn;

            Types.Type Fun2(Types.Type a, Types.Type b, Types.Type c) => new Types.TFun(a, new Types.TFun(b, c));
            Types.Type Fun3(Types.Type a, Types.Type b, Types.Type c, Types.Type d) => new Types.TFun(a, new Types.TFun(b, new Types.TFun(c, d)));
            // Base (numeric operators work on int, float and intinf)
            var n1 = new Types.TVar(Types.TypeKind.Numeric);
            BaseTypeEnv.Add("Base.add", new Types.Scheme(new[] { n1 }, Fun2(n1, n1, n1)));
            var n2 = new Types.TVar(Types.TypeKind.Numeric);
            BaseTypeEnv.Add("Base.sub", new Types.Scheme(new[] { n2 }, Fun2(n2, n2, n2)));
            var n3 = new Types.TVar(Types.TypeKind.Numeric);
            BaseTypeEnv.Add("Base.mul", new Types.Scheme(new[] { n3 }, Fun2(n3, n3, n3)));
            var n4 = new Types.TVar(Types.TypeKind.Numeric);
            BaseTypeEnv.Add("Base.div", new Types.Scheme(new[] { n4 }, Fun2(n4, n4, n4)));
            var n5 = new Types.TVar(Types.TypeKind.Numeric);
            BaseTypeEnv.Add("Base.neg", new Types.Scheme(new[] { n5 }, new Types.TFun(n5, n5)));
            // Integer division and modulus, on int and intinf
            foreach (var name in new[] { "Base.idiv", "Base.mod" })
            {
                var integral = new Types.TVar(Types.TypeKind.Integral);
                BaseTypeEnv.Add(name, new Types.Scheme(new[] { integral }, Fun2(integral, integral, integral)));
            }
            var eqa = new Types.TVar(Types.TypeKind.Equality);
            BaseTypeEnv.Add("Base.eq",  new Types.Scheme(new[] { eqa }, Fun2(eqa, eqa, boolT)));
            foreach (var name in new[] { "Base.lt", "Base.le", "Base.gt", "Base.ge" })
            {
                var ordered = new Types.TVar(Types.TypeKind.Ordered);
                BaseTypeEnv.Add(name, new Types.Scheme(new[] { ordered }, Fun2(ordered, ordered, boolT)));
            }
            BaseTypeEnv.Add("Base.not", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(boolT, boolT)));
            // Math
            // Math constants
            BaseTypeEnv.Add("Math.pi", new Types.Scheme(Array.Empty<Types.TVar>(), floatT));

            // Exponential and logarithmic
            BaseTypeEnv.Add("Math.exp", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.log", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));

            // Trigonometric functions
            BaseTypeEnv.Add("Math.sin", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.cos", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.atan", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.atan2", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(floatT, floatT, floatT)));

            // Inverse trigonometric functions
            BaseTypeEnv.Add("Math.asin", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.acos", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));

            // Hyperbolic functions
            BaseTypeEnv.Add("Math.sinh", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.cosh", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.tanh", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));

            // Other functions
            BaseTypeEnv.Add("Math.sqrt", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, floatT)));
            BaseTypeEnv.Add("Math.pow", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(floatT, floatT, floatT)));

            // List module polymorphic functions
            var a = new Types.TVar();
            var b = new Types.TVar();
            BaseTypeEnv.Add("List.append", new Types.Scheme(new[] { a }, Fun2(new Types.TList(a), new Types.TList(a), new Types.TList(a))));
            BaseTypeEnv.Add("List.map", new Types.Scheme(new[] { a, b }, Fun2(new Types.TFun(a, b), new Types.TList(a), new Types.TList(b))));
            BaseTypeEnv.Add("List.null", new Types.Scheme(new[] { a }, new Types.TFun(new Types.TList(a), boolT)));
            BaseTypeEnv.Add("List.exists", new Types.Scheme(new[] { a }, Fun2(new Types.TFun(a, boolT), new Types.TList(a), boolT)));
            BaseTypeEnv.Add("List.all", new Types.Scheme(new[] { a }, Fun2(new Types.TFun(a, boolT), new Types.TList(a), boolT)));
            BaseTypeEnv.Add("List.foldl", new Types.Scheme(new[] { a, b }, Fun3(new Types.TFun(b, new Types.TFun(a, b)), b, new Types.TList(a), b)));
            BaseTypeEnv.Add("List.foldr", new Types.Scheme(new[] { a, b }, Fun3(new Types.TFun(a, new Types.TFun(b, b)), b, new Types.TList(a), b)));
            BaseTypeEnv.Add("List.length", new Types.Scheme(new[] { a }, new Types.TFun(new Types.TList(a), intT)));
            BaseTypeEnv.Add("List.filter", new Types.Scheme(new[] { a }, Fun2(new Types.TFun(a, boolT), new Types.TList(a), new Types.TList(a))));
            BaseTypeEnv.Add("List.head", new Types.Scheme(new[] { a }, new Types.TFun(new Types.TList(a), a)));
            BaseTypeEnv.Add("List.tail", new Types.Scheme(new[] { a }, new Types.TFun(new Types.TList(a), new Types.TList(a))));
            BaseTypeEnv.Add("List.hd", new Types.Scheme(new[] { a }, new Types.TFun(new Types.TList(a), a)));
            BaseTypeEnv.Add("List.tl", new Types.Scheme(new[] { a }, new Types.TFun(new Types.TList(a), new Types.TList(a))));
            BaseTypeEnv.Add("List.cons", new Types.Scheme(new[] { a }, Fun2(a, new Types.TList(a), new Types.TList(a))));

            // String module
            BaseTypeEnv.Add("String.concat", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(strT, strT))));
            BaseTypeEnv.Add("String.size", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, intT)));
            BaseTypeEnv.Add("String.length", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, intT)));
            BaseTypeEnv.Add("String.sub", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(intT, strT))));
            BaseTypeEnv.Add("String.substring", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(intT, new Types.TFun(intT, strT)))));
            BaseTypeEnv.Add("String.explode", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TList(strT))));
            BaseTypeEnv.Add("String.implode", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(new Types.TList(strT), strT)));
            BaseTypeEnv.Add("String.concatList", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(new Types.TList(strT), strT)));
            BaseTypeEnv.Add("String.isPrefix", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(strT, boolT))));
            BaseTypeEnv.Add("String.isSuffix", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(strT, boolT))));
            BaseTypeEnv.Add("String.contains", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(strT, boolT))));
            BaseTypeEnv.Add("String.translate", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(new Types.TFun(strT, strT), new Types.TFun(strT, strT))));
            BaseTypeEnv.Add("String.compare", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(strT, intT))));
            BaseTypeEnv.Add("String.equalsIgnoreCase", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, new Types.TFun(strT, boolT))));
            BaseTypeEnv.Add("String.ofInt", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intT, strT)));
            BaseTypeEnv.Add("String.ofFloat", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(floatT, strT)));
            BaseTypeEnv.Add("String.toInt", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, intT)));
            BaseTypeEnv.Add("String.toFloat", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, floatT)));

            // IntInf module (arbitrary precision integers)
            BaseTypeEnv.Add("IntInf.fromInt", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intT, intInfT)));
            BaseTypeEnv.Add("IntInf.toInt", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intInfT, intT)));
            BaseTypeEnv.Add("IntInf.toString", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intInfT, strT)));
            // fromString : string -> intinf option
            var optionIntInf = new Types.TAdt("option", new[] { intInfT });
            BaseTypeEnv.Add("IntInf.fromString", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, optionIntInf)));
            BaseTypeEnv.Add("IntInf.add", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.sub", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.mul", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.div", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.mod", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.neg", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.abs", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intInfT, intInfT)));
            // compare : intinf -> intinf -> order (order is an ADT: LESS | EQUAL | GREATER)
            var orderT = new Types.TAdt("order");
            BaseTypeEnv.Add("IntInf.compare", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, orderT)));
            BaseTypeEnv.Add("IntInf.min", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.max", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intInfT, intInfT)));
            BaseTypeEnv.Add("IntInf.pow", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(intInfT, intT, intInfT)));
            BaseTypeEnv.Add("IntInf.sign", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(intInfT, intT)));

            // Tuple module
            var t1 = new Types.TVar();
            var t2 = new Types.TVar();
            var t3 = new Types.TVar();
            var t4 = new Types.TVar();
            var t5 = new Types.TVar();
            var t6 = new Types.TVar();
            // fst : ('a * 'b) -> 'a
            BaseTypeEnv.Add("Tuple.fst", new Types.Scheme(new[] { t1, t2 }, new Types.TFun(new Types.TTuple(new[] { t1, t2 }), t1)));
            // snd : ('a * 'b) -> 'b
            BaseTypeEnv.Add("Tuple.snd", new Types.Scheme(new[] { t1, t2 }, new Types.TFun(new Types.TTuple(new[] { t1, t2 }), t2)));
            // swap : ('a * 'b) -> ('b * 'a)
            BaseTypeEnv.Add("Tuple.swap", new Types.Scheme(new[] { t1, t2 }, new Types.TFun(new Types.TTuple(new[] { t1, t2 }), new Types.TTuple(new[] { t2, t1 }))));
            // curry : (('a * 'b) -> 'c) -> 'a -> 'b -> 'c
            BaseTypeEnv.Add("Tuple.curry", new Types.Scheme(new[] { t1, t2, t3 }, new Types.TFun(new Types.TFun(new Types.TTuple(new[] { t1, t2 }), t3), new Types.TFun(t1, new Types.TFun(t2, t3)))));
            // uncurry : ('a -> 'b -> 'c) -> ('a * 'b) -> 'c
            BaseTypeEnv.Add("Tuple.uncurry", new Types.Scheme(new[] { t1, t2, t3 }, new Types.TFun(new Types.TFun(t1, new Types.TFun(t2, t3)), new Types.TFun(new Types.TTuple(new[] { t1, t2 }), t3))));
            // fst3 : ('a * 'b * 'c) -> 'a
            BaseTypeEnv.Add("Tuple.fst3", new Types.Scheme(new[] { t4, t5, t6 }, new Types.TFun(new Types.TTuple(new[] { t4, t5, t6 }), t4)));
            // snd3 : ('a * 'b * 'c) -> 'b
            BaseTypeEnv.Add("Tuple.snd3", new Types.Scheme(new[] { t4, t5, t6 }, new Types.TFun(new Types.TTuple(new[] { t4, t5, t6 }), t5)));
            // thd3 : ('a * 'b * 'c) -> 'c
            BaseTypeEnv.Add("Tuple.thd3", new Types.Scheme(new[] { t4, t5, t6 }, new Types.TFun(new Types.TTuple(new[] { t4, t5, t6 }), t6)));

            // Set module (operates on generic 'a sets)
            var tSetElem = new Types.TVar();
            var setT = new Types.TSet(tSetElem);
            BaseTypeEnv.Add("Set.empty", new Types.Scheme(new[] { tSetElem }, setT));
            BaseTypeEnv.Add("Set.singleton", new Types.Scheme(new[] { tSetElem }, new Types.TFun(tSetElem, setT)));
            BaseTypeEnv.Add("Set.add", new Types.Scheme(new[] { tSetElem }, Fun2(tSetElem, setT, setT)));
            BaseTypeEnv.Add("Set.remove", new Types.Scheme(new[] { tSetElem }, Fun2(tSetElem, setT, setT)));
            BaseTypeEnv.Add("Set.contains", new Types.Scheme(new[] { tSetElem }, Fun2(tSetElem, setT, boolT)));
            BaseTypeEnv.Add("Set.size", new Types.Scheme(new[] { tSetElem }, new Types.TFun(setT, intT)));
            BaseTypeEnv.Add("Set.isEmpty", new Types.Scheme(new[] { tSetElem }, new Types.TFun(setT, boolT)));
            BaseTypeEnv.Add("Set.union", new Types.Scheme(new[] { tSetElem }, Fun2(setT, setT, setT)));
            BaseTypeEnv.Add("Set.intersect", new Types.Scheme(new[] { tSetElem }, Fun2(setT, setT, setT)));
            BaseTypeEnv.Add("Set.diff", new Types.Scheme(new[] { tSetElem }, Fun2(setT, setT, setT)));
            BaseTypeEnv.Add("Set.isSubset", new Types.Scheme(new[] { tSetElem }, Fun2(setT, setT, boolT)));
            BaseTypeEnv.Add("Set.toList", new Types.Scheme(new[] { tSetElem }, new Types.TFun(setT, new Types.TList(tSetElem))));
            BaseTypeEnv.Add("Set.fromList", new Types.Scheme(new[] { tSetElem }, new Types.TFun(new Types.TList(tSetElem), setT)));

            // MapImplementation module (low-level, internal)
            var tMapKey = new Types.TVar();
            var tMapVal = new Types.TVar();
            var mapT = new Types.TMap(tMapKey, tMapVal);
            BaseTypeEnv.Add("MapImplementation.empty", new Types.Scheme(new[] { tMapKey, tMapVal }, mapT));
            BaseTypeEnv.Add("MapImplementation.singleton", new Types.Scheme(new[] { tMapKey, tMapVal }, Fun2(tMapKey, tMapVal, mapT)));
            BaseTypeEnv.Add("MapImplementation.add", new Types.Scheme(new[] { tMapKey, tMapVal }, Fun3(tMapKey, tMapVal, mapT, mapT)));
            BaseTypeEnv.Add("MapImplementation.remove", new Types.Scheme(new[] { tMapKey, tMapVal }, Fun2(tMapKey, mapT, mapT)));
            // MapImplementation.get returns 'v list: [] = not found, [value] = found
            BaseTypeEnv.Add("MapImplementation.get", new Types.Scheme(new[] { tMapKey, tMapVal }, Fun2(tMapKey, mapT, new Types.TList(tMapVal))));
            BaseTypeEnv.Add("MapImplementation.contains", new Types.Scheme(new[] { tMapKey, tMapVal }, Fun2(tMapKey, mapT, boolT)));
            BaseTypeEnv.Add("MapImplementation.size", new Types.Scheme(new[] { tMapKey, tMapVal }, new Types.TFun(mapT, intT)));
            BaseTypeEnv.Add("MapImplementation.isEmpty", new Types.Scheme(new[] { tMapKey, tMapVal }, new Types.TFun(mapT, boolT)));
            BaseTypeEnv.Add("MapImplementation.keys", new Types.Scheme(new[] { tMapKey, tMapVal }, new Types.TFun(mapT, new Types.TList(tMapKey))));
            BaseTypeEnv.Add("MapImplementation.values", new Types.Scheme(new[] { tMapKey, tMapVal }, new Types.TFun(mapT, new Types.TList(tMapVal))));
            var kvPairT = new Types.TTuple(new[] { tMapKey, tMapVal });
            BaseTypeEnv.Add("MapImplementation.toList", new Types.Scheme(new[] { tMapKey, tMapVal }, new Types.TFun(mapT, new Types.TList(kvPairT))));
            BaseTypeEnv.Add("MapImplementation.fromList", new Types.Scheme(new[] { tMapKey, tMapVal }, new Types.TFun(new Types.TList(kvPairT), mapT)));
            var tMapVal2 = new Types.TVar();
            var mapT2 = new Types.TMap(tMapKey, tMapVal2);
            BaseTypeEnv.Add("MapImplementation.mapValues", new Types.Scheme(new[] { tMapKey, tMapVal, tMapVal2 }, Fun2(new Types.TFun(tMapVal, tMapVal2), mapT, mapT2)));
            var t7 = new Types.TVar();
            BaseTypeEnv.Add("MapImplementation.fold", new Types.Scheme(new[] { tMapKey, tMapVal, t7 }, Fun3(new Types.TFun(tMapKey, new Types.TFun(tMapVal, new Types.TFun(t7, t7))), t7, mapT, t7)));

            // Map module (high-level wrapper, defined in Prelude/Map.atto)
            // This will be populated when the Prelude loads, but we add signature for
            // Map.get which returns proper option type
            var tGetOption = new Types.TAdt("option", new[] { tMapVal });
            BaseTypeEnv.Add("Map.get", new Types.Scheme(new[] { tMapKey, tMapVal }, Fun2(tMapKey, mapT, tGetOption)));

            // TextIOImplementation module (low-level, internal)
            // Stream types are opaque (represented as special values at runtime)
            var instreamT = Types.TConst.InStream;
            var outstreamT = Types.TConst.OutStream;
            BaseTypeEnv.Add("TextIOImplementation.stdIn", new Types.Scheme(Array.Empty<Types.TVar>(), instreamT));
            BaseTypeEnv.Add("TextIOImplementation.stdOut", new Types.Scheme(Array.Empty<Types.TVar>(), outstreamT));
            BaseTypeEnv.Add("TextIOImplementation.stdErr", new Types.Scheme(Array.Empty<Types.TVar>(), outstreamT));
            BaseTypeEnv.Add("TextIOImplementation.print", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, unitT)));
            BaseTypeEnv.Add("TextIOImplementation.openIn", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, instreamT)));
            BaseTypeEnv.Add("TextIOImplementation.openOut", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, outstreamT)));
            BaseTypeEnv.Add("TextIOImplementation.openAppend", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, outstreamT)));
            BaseTypeEnv.Add("TextIOImplementation.closeIn", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(instreamT, unitT)));
            BaseTypeEnv.Add("TextIOImplementation.closeOut", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(outstreamT, unitT)));
            // inputLine returns string list: [] = EOF, [line] = data
            BaseTypeEnv.Add("TextIOImplementation.inputLine", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(instreamT, new Types.TList(strT))));
            BaseTypeEnv.Add("TextIOImplementation.input", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(instreamT, strT)));
            BaseTypeEnv.Add("TextIOImplementation.output", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(outstreamT, strT, unitT)));
            BaseTypeEnv.Add("TextIOImplementation.flushOut", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(outstreamT, unitT)));

            // TextIO module (high-level wrapper, defined in Prelude/TextIO.atto)
            // This will be populated when the Prelude loads, but we add signatures for the
            // functions that differ from the implementation (e.g., inputLine returns option)
            var strOptionT = new Types.TAdt("option", new[] { strT });
            BaseTypeEnv.Add("TextIO.inputLine", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(instreamT, strOptionT)));

            // HTTP module
            BaseTypeEnv.Add("Http.get", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(strT, strT)));
            BaseTypeEnv.Add("Http.post", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(strT, strT, strT)));
            BaseTypeEnv.Add("Http.postJson", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(strT, strT, strT)));
            // getWithHeaders takes (string * string) list as headers
            var strPairT = new Types.TTuple(new[] { strT, strT });
            BaseTypeEnv.Add("Http.getWithHeaders", new Types.Scheme(Array.Empty<Types.TVar>(), Fun2(strT, new Types.TList(strPairT), strT)));

            // Do not pre-register module-specific functions like SymCalc.* in the base env.
            // Their types are inferred from the prelude modules during compilation.

            // The built-in exceptions are declared in Prelude/Basis.atto.

            BaseTypeEnv.Add("not", new Types.Scheme(Array.Empty<Types.TVar>(), new Types.TFun(boolT, boolT)));

            // Unqualified list functions available as well
            var a2 = new Types.TVar();
            var b2 = new Types.TVar();
            BaseTypeEnv.Add("append", new Types.Scheme(new[] { a2 }, Fun2(new Types.TList(a2), new Types.TList(a2), new Types.TList(a2))));
            BaseTypeEnv.Add("map", new Types.Scheme(new[] { a2, b2 }, Fun2(new Types.TFun(a2, b2), new Types.TList(a2), new Types.TList(b2))));
            BaseTypeEnv.Add("null", new Types.Scheme(new[] { a2 }, new Types.TFun(new Types.TList(a2), boolT)));
            BaseTypeEnv.Add("exists", new Types.Scheme(new[] { a2 }, Fun2(new Types.TFun(a2, boolT), new Types.TList(a2), boolT)));
            BaseTypeEnv.Add("all", new Types.Scheme(new[] { a2 }, Fun2(new Types.TFun(a2, boolT), new Types.TList(a2), boolT)));
            BaseTypeEnv.Add("foldl", new Types.Scheme(new[] { a2, b2 }, Fun3(new Types.TFun(b2, new Types.TFun(a2, b2)), b2, new Types.TList(a2), b2)));
            BaseTypeEnv.Add("foldr", new Types.Scheme(new[] { a2, b2 }, Fun3(new Types.TFun(a2, new Types.TFun(b2, b2)), b2, new Types.TList(a2), b2)));
            BaseTypeEnv.Add("length", new Types.Scheme(new[] { a2 }, new Types.TFun(new Types.TList(a2), intT)));
            BaseTypeEnv.Add("filter", new Types.Scheme(new[] { a2 }, Fun2(new Types.TFun(a2, boolT), new Types.TList(a2), new Types.TList(a2))));
            BaseTypeEnv.Add("head", new Types.Scheme(new[] { a2 }, new Types.TFun(new Types.TList(a2), a2)));
            BaseTypeEnv.Add("tail", new Types.Scheme(new[] { a2 }, new Types.TFun(new Types.TList(a2), new Types.TList(a2))));
            BaseTypeEnv.Add("hd", new Types.Scheme(new[] { a2 }, new Types.TFun(new Types.TList(a2), a2)));
            BaseTypeEnv.Add("tl", new Types.Scheme(new[] { a2 }, new Types.TFun(new Types.TList(a2), new Types.TList(a2))));

            // What operators mean does not change if a program defines, for example, its own List.append
            foreach (var name in BaseTypeEnv.Names.Where(n => n.StartsWith("Base.") || n is "List.append" or "List.cons" or "String.concat").ToList())
            {
                if (BaseTypeEnv.TryGet(name, out var scheme)) BaseTypeEnv.Add(TypeInference.OperatorName(name), scheme);
            }
        }

        /// <summary>Parses a whole source text into declarations and an optional final expression.</summary>
        public static (System.Collections.Generic.List<Parsing.ModuleDecl> decls, Expr? expr) Parse(string source) =>
            new Parser(new Lexer.Lexer(source).Lex()).ParseCompilationUnit();

        /// <summary>Remembers all declarations made so far. Calling the result goes back to them, for example after an error.</summary>
        public Action Snapshot()
        {
            var (types, signatures, datatypes) = (BaseTypeEnv.Clone(), new System.Collections.Generic.Dictionary<string, SignatureInfo>(_signatures), new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<(string, Scheme)>>(_datatypes));
            return () => (BaseTypeEnv, _signatures, _datatypes) = (types, signatures, datatypes);
        }

        public (System.Collections.Generic.List<Parsing.ModuleDecl> decls, ModuleSystem modules, Expr? expr, Types.Type? exprType) Compile(string source)
        {
            try
            {
                return CompileUnguarded(source);
            }
            catch (InsufficientExecutionStackException)
            {
                throw new ParseException("The program is nested too deeply");
            }
        }

        private (System.Collections.Generic.List<Parsing.ModuleDecl> decls, ModuleSystem modules, Expr? expr, Types.Type? exprType) CompileUnguarded(string source)
        {
            _warnings.Clear();
            var (decls, expr) = Parse(source);
            var ti = new TypeInference();
            var modules = new ModuleSystem();
            foreach (var sig in _signatures.Values) modules.Signatures[sig.Name] = sig;
            modules.LoadDecls(decls);
            CheckExceptionRedefinitions(modules);
            var renames = FindReplacedTypes(modules);
            var visible = BaseTypeEnv.Clone();
            RenameTypes(visible, renames);
            var tenv = modules.InjectStructuresInto(visible, ti, decls);

            Types.Type? et = null;
            if (expr != null)
            {
                // The expression can refer to the declarations before it
                InferValDecls(ti, tenv, decls);
                var (subst, t) = ti.Infer(tenv, expr);
                et = subst.Apply(t);
            }
            Persist(modules, tenv, renames);
            _warnings.AddRange(ti.Warnings);
            return (decls, modules, expr, et);
        }

        // Makes the declarations of a successful compilation available to later ones (REPL inputs)
        private void Persist(ModuleSystem modules, TypeEnv tenv, System.Collections.Generic.Dictionary<string, string> renames)
        {
            RenameTypes(BaseTypeEnv, renames);
            foreach (var name in _datatypes.Keys.ToList())
            {
                _datatypes[name] = _datatypes[name].Select(c => (c.Name, Rename(c.Scheme, renames))).ToList();
            }
            foreach (var adt in modules.Adts.Values)
            {
                _datatypes[adt.TypeName] = modules.ConstructorSchemes(adt).ToList();
                BaseTypeEnv.SetEquality(adt.TypeName, tenv.HasEquality(adt.TypeName));
                if (tenv.ConstructorsOf(adt.TypeName) is { } constructors) BaseTypeEnv.SetConstructors(adt.TypeName, constructors);
            }
            foreach (var sig in modules.Signatures.Values)
            {
                // A signature from an earlier input keeps referring to the types of that time
                var renamed = _signatures.TryGetValue(sig.Name, out var old) && ReferenceEquals(old, sig)
                    ? new SignatureInfo(sig.Name, sig.Members.ToDictionary(m => m.Key, m => m.Value == null ? null : Rename(m.Value, renames)))
                    : sig;
                _signatures[sig.Name] = renamed;
            }
            foreach (var (name, scheme) in modules.ConstructorSchemes()) BaseTypeEnv.Add(name, scheme);
            foreach (var s in modules.Structures.Values)
            {
                foreach (var (member, _, _) in s.OrderedBindings)
                {
                    var name = $"{s.Name}.{member}";
                    if (tenv.TryGet(name, out var scheme)) BaseTypeEnv.Add(name, scheme);
                }
            }
        }

        // Values of a datatype that a later input declares differently must not pass for values of the
        // new type. So the old type gets another name: t becomes t/1, which cannot be written in a program.
        private System.Collections.Generic.Dictionary<string, string> FindReplacedTypes(ModuleSystem modules)
        {
            var renames = new System.Collections.Generic.Dictionary<string, string>();
            bool changed;
            do
            {
                changed = false;
                foreach (var adt in modules.Adts.Values)
                {
                    if (renames.ContainsKey(adt.TypeName) || !_datatypes.TryGetValue(adt.TypeName, out var old)) continue;
                    // Compared after renaming: a type also changes if one that it refers to does
                    var before = old.Select(c => (c.Name, Rename(c.Scheme, renames).ToString()));
                    var after = modules.ConstructorSchemes(adt).Select(c => (c.Name, c.Scheme.ToString()));
                    if (before.SequenceEqual(after)) continue;
                    renames[adt.TypeName] = $"{adt.TypeName}/{++_replacedTypes}";
                    changed = true;
                }
            } while (changed);
            return renames;
        }

        // All exceptions share the type exn, so an old one could not be told apart from a new one with the same name
        private void CheckExceptionRedefinitions(ModuleSystem modules)
        {
            foreach (var (name, payload) in modules.Exceptions)
            {
                if (!BaseTypeEnv.TryGet(name, out var old)) continue;
                var wasException = old.Type == Types.TConst.Exn || old.Type is Types.TFun f && f.To == Types.TConst.Exn;
                var declared = payload == null ? Types.TConst.Exn : (Types.Type)new Types.TFun(payload, Types.TConst.Exn);
                if (wasException && TypePrinter.Print(old.Type) != TypePrinter.Print(declared))
                    throw new TypeException($"Exception {name} is already declared with type {TypePrinter.Print(old.Type)}, and cannot be redeclared with type {TypePrinter.Print(declared)}");
            }
        }

        private static void RenameTypes(TypeEnv env, System.Collections.Generic.Dictionary<string, string> renames)
        {
            if (renames.Count == 0) return;
            foreach (var name in env.Names.ToList())
            {
                if (env.TryGet(name, out var scheme)) env.Add(name, Rename(scheme, renames));
            }
            foreach (var (name, newName) in renames)
            {
                env.SetEquality(newName, env.HasEquality(name));
                if (env.ConstructorsOf(name) is { } constructors) env.SetConstructors(newName, constructors);
            }
        }

        private static Scheme Rename(Scheme scheme, System.Collections.Generic.Dictionary<string, string> renames)
        {
            if (renames.Count == 0) return scheme;
            Types.Type Visit(Types.Type t) => t.MapChildren(Visit) switch
            {
                Types.TAdt a when renames.TryGetValue(a.Name, out var name) => new Types.TAdt(name, a.TypeArgs),
                var other => other
            };
            return new Scheme(scheme.Quantified, Visit(scheme.Type));
        }

        /// <summary>
        /// Infers top-level val declarations and expressions (named "it"), and makes them available
        /// to later compilations. The declarations must have been compiled already.
        /// </summary>
        public System.Collections.Generic.List<(string Name, Types.Type Type)> InferTopVals(ModuleSystem modules, System.Collections.Generic.List<Parsing.ModuleDecl> decls)
        {
            var results = InferTopLevel(decls);
            foreach (var (name, scheme) in results) BaseTypeEnv.Add(name, scheme);
            if (results.Count > 0) BaseTypeEnv.Add("it", results[^1].Scheme);
            return results.Select(r => (r.Name, r.Scheme.Type)).ToList();
        }

        /// <summary>
        /// Infers top-level declarations and expressions (named "it") that have been compiled already.
        /// Has one result for each value that Evaluator.EvalTopLevel yields. Later compilations do not see
        /// the names until they are added to BaseTypeEnv.
        /// </summary>
        public System.Collections.Generic.List<(string Name, Scheme Scheme)> InferTopLevel(System.Collections.Generic.List<Parsing.ModuleDecl> decls)
        {
            var tenv = BaseTypeEnv.Clone();
            ModuleSystem.ApplyOpens(tenv, decls);
            var ti = new TypeInference();
            var results = InferValDecls(ti, tenv, decls);
            _warnings.AddRange(ti.Warnings);
            return results;
        }

        // Infers val declarations and expressions in order, adding each to the environment for the ones that follow
        private static System.Collections.Generic.List<(string Name, Scheme Scheme)> InferValDecls(TypeInference ti, TypeEnv tenv, System.Collections.Generic.List<Parsing.ModuleDecl> decls)
        {
            var results = new System.Collections.Generic.List<(string, Scheme)>();
            foreach (var d in decls)
            {
                if (d is FunGroupDecl group)
                {
                    var schemes = new System.Collections.Generic.Dictionary<string, Scheme>();
                    foreach (var part in BindingGroups.Order(group.Functions.Select(b => (b.Name, b.Expr, b.TypeAnn)).ToList()))
                    {
                        foreach (var ((name, _, _), type) in part.Zip(ti.InferBindings(tenv, part, recursive: true)))
                        {
                            schemes[name] = type;
                            tenv.Add(name, type);
                        }
                    }
                    results.AddRange(group.Functions.Select(b => (b.Name, schemes[b.Name])));
                    continue;
                }
                (string Name, Expr Expr, TypeExpr? TypeAnn) binding;
                if (d is ValDecl vd) binding = (vd.Name, vd.Expr, vd.TypeAnn);
                else if (d is ExprDecl ed) binding = ("it", ed.Expr, null);
                else continue;
                var scheme = ti.InferBindings(tenv, new[] { binding }, recursive: false)[0];
                tenv.Add(binding.Name, scheme);
                results.Add((binding.Name, scheme));
            }
            return results;
        }
    }
}
