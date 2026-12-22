using System.Linq;
using AttoML.Core;
using AttoML.Core.Types;
using AttoML.Interpreter;
using AttoML.Interpreter.Runtime;
using Xunit;

namespace AttoML.Tests.Types
{
    /// <summary>Programs that type inference must accept with the most general type, or must reject.</summary>
    public class PrincipalTypeTests : AttoMLTestBase
    {
        private string TypeOf(string source)
        {
            var (_, _, _, type) = CompileAndInitialize(source);
            return TypePrinter.Print(type!);
        }

        [Theory]
        // Functions get their most general type
        [InlineData("fun x -> x", "'a -> 'a")]
        [InlineData("fun f -> fun g -> fun x -> f (g x)", "('a -> 'b) -> ('c -> 'a) -> 'c -> 'b")]
        [InlineData("fun x -> fun y -> fun z -> x z (y z)", "('a -> 'b -> 'c) -> ('a -> 'b) -> 'a -> 'c")]
        [InlineData("fun f -> fun x -> f (f x)", "('a -> 'a) -> 'a -> 'a")]
        [InlineData("fun p -> match p with (a, b) -> (b, a) end", "('a, 'b) -> ('b, 'a)")]
        [InlineData("fun x -> [x]", "'a -> ['a]")]
        [InlineData("fun x -> raise (Fail x)", "string -> 'a")]
        // Let-bound names are polymorphic, except in the types of enclosing parameters
        [InlineData("let id = fun x -> x in (id 1, id \"a\")", "(int, string)")]
        [InlineData("fun x -> let y = x in y", "'a -> 'a")]
        [InlineData("fun x -> let f = fun y -> (x, y) in (f 1, f \"a\")", "'a -> (('a, int), ('a, string))")]
        [InlineData("let rec len xs = match xs with [] -> 0 | _ :: t -> 1 + len t end in (len [1], len [\"a\"])", "(int, int)")]
        [InlineData("val id = fun x -> x;; (id 1, id \"a\")", "(int, string)")]
        [InlineData("fun pair x y = (x, y);; (pair 1 \"a\", pair \"b\" true)", "((int, string), (string, bool))")]
        // Constraints flow in every direction
        [InlineData("fun x -> fun b -> if b then x else 1", "int -> bool -> int")]
        [InlineData("fun x -> fun y -> [x, y, \"a\"]", "string -> string -> [string]")]
        [InlineData("fun x -> x handle Fail s -> s", "string -> string")]
        [InlineData("fun o -> match o with Some x -> x ^ \"a\" | None -> \"\" end", "string option -> string")]
        // Operators work on numbers only
        [InlineData("fun x -> fun y -> x + y", "'num -> 'num -> 'num")]
        [InlineData("fun x -> fun y -> x < y", "'num -> 'num -> bool")]
        [InlineData("fun x -> x * 1.5", "float -> float")]
        [InlineData("fun square x = x * x;; (square 2, square 1.5, square 3I)", "(int, float, intinf)")]
        // Equality works on everything without functions
        [InlineData("fun x -> fun y -> x = y", "''a -> ''a -> bool")]
        [InlineData("fun x -> fun y -> [x] = [(y, 1)]", "(''a, int) -> ''a -> bool")]
        [InlineData("fun x -> fun y -> (x = y, x + y)", "'num -> 'num -> (bool, 'num)")]
        [InlineData("fun mem x xs = match xs with [] -> false | y :: t -> x = y orelse mem x t end;; mem", "''a -> [''a] -> bool")]
        [InlineData("val eq : ''a -> ''a -> bool = fun x -> fun y -> x = y;; (eq 1 1, eq \"a\" \"b\")", "(bool, bool)")]
        [InlineData("val f : ''a -> ''a = fun x -> x;; f", "''a -> ''a")]
        [InlineData("datatype 'a tree = Leaf | Node of 'a tree * 'a * 'a tree\nfun t -> t = Node (Leaf, 1, Leaf)", "int tree -> bool")]
        [InlineData("match 0I with 0I -> \"zero\" | _ -> \"other\" end", "string")]
        // Structure members are inferred in dependency order
        [InlineData("structure M = { fun g x = (id x, id \"a\"), fun id x = x }\nM.g 1", "(int, string)")]
        [InlineData("structure M = { fun even n = if n = 0 then true else odd (n - 1), fun odd n = if n = 0 then false else even (n - 1) }\nM.even", "int -> bool")]
        // Datatypes with parameters
        [InlineData("datatype ('a, 'b) either = Left of 'a | Right of 'b\nLeft 1", "(int, 'a) either")]
        [InlineData("datatype ('a, 'b) either = Left of 'a | Right of 'b\ndatatype w = W of (int, string) either\nW (Left 1)", "w")]
        [InlineData("datatype 'a tree = Leaf | Node of 'a tree * 'a * 'a tree\nNode (Leaf, 1, Leaf)", "int tree")]
        // Annotations
        [InlineData("val f : 'a -> 'a = fun x -> x;; (f 1, f \"a\")", "(int, string)")]
        [InlineData("val f : int -> int = fun x -> x;; f", "int -> int")]
        [InlineData("val add : int -> int -> int = fun x -> fun y -> x + y;; add 1 2", "int")]
        [InlineData("val f : (int -> int) -> int -> int = fun g -> g;; f", "(int -> int) -> int -> int")]
        [InlineData("signature S = { val add : int -> int -> int }\nstructure M : S = { fun add x y = x + y }\nM.add 1 2", "int")]
        [InlineData("val xs : (int, string) list = [];; xs", "[(int, string)]")]
        [InlineData("datatype ('a, 'b) either = Left of 'a | Right of 'b\nval e : (int, string) either = Left 1;; e", "(int, string) either")]
        [InlineData("val s : int set = Set.fromList [1];; s", "int set")]
        // Signatures can make types less general
        [InlineData("signature S = { val f : int -> int }\nstructure M : S = { fun f x = x }\nM.f", "int -> int")]
        // M.x prefers a record variable M over a module, as evaluation does
        [InlineData("let List = {length = 3} in List.length", "int")]
        public void HasPrincipalType(string source, string type)
        {
            Assert.Equal(type, TypeOf(source));
        }

        [Theory]
        // Generalizing the type of a parameter, or losing one of its constraints
        [InlineData("fun x -> let y = x in (y + 1, y ^ \"a\")")]
        [InlineData("fun x -> let y = x in (y 1, x \"a\")")]
        [InlineData("fun x -> (x + 1, x ^ \"a\")")]
        [InlineData("fun g -> (g 1, g \"a\")")]
        [InlineData("fun x -> match x with (a, b) -> (a + 1, x ^ \"z\") end")]
        [InlineData("fun p -> (match p with (a, b) -> a end, match p with (a, b, c) -> a end)")]
        [InlineData("fun g -> fun h -> fun x -> (g (h x) + h x) ^ \"a\"")]
        [InlineData("datatype 'a box = Box of 'a\nfun b -> match b with Box x -> (x + 1, x ^ \"a\") end")]
        // Infinite types
        [InlineData("fun x -> x x")]
        [InlineData("let rec f x = f in f")]
        // Operators on other types than numbers
        [InlineData("\"a\" + \"b\"")]
        [InlineData("true < false")]
        [InlineData("fun x -> () + x")]
        [InlineData("fun f -> f + (f 1)")]
        [InlineData("1 + 1.5")]
        // Equality on functions, directly or inside other types
        [InlineData("(fun x -> x) = (fun x -> x)")]
        [InlineData("[fun x -> x] = []")]
        [InlineData("Some (fun x -> x) = None")]
        [InlineData("fun f -> (f = f, f 1)")]
        [InlineData("let eq = fun x -> fun y -> x = y in eq not not")]
        [InlineData("datatype t = F of int -> int\nF (fun x -> x) = F (fun x -> x)")]
        [InlineData("datatype t = A | B of u\ndatatype u = C of t | F of int -> int\nA = A")]
        [InlineData("Fail \"a\" = Fail \"a\"")]
        [InlineData("val eq : 'a -> 'a -> bool = fun x -> fun y -> x = y;; eq")]
        // Branches and elements that differ
        [InlineData("fun x -> if x then x + 1 else 2")]
        [InlineData("fun x -> match x with 0 -> \"a\" | n -> n end")]
        [InlineData("fun x -> [x, 1, \"a\"]")]
        [InlineData("fun x -> (x + 1) handle Fail s -> s")]
        // Recursion is monomorphic
        [InlineData("let rec f x = (f 1, f \"a\") in 0")]
        // Mutual and forward references between structure members
        [InlineData("structure M = { fun f x = g x + 1, fun g x = \"s\" }\n0")]
        [InlineData("structure M = { fun f x = g \"s\", fun g x = x + 1 }\n0")]
        [InlineData("structure M = { fun f x = if x = 0 then 0 else g \"a\", fun g y = f (y - 1) }\n0")]
        [InlineData("structure M = { fun f x = k ^ \"a\", val k = 1 }\n0")]
        // Structures are evaluated before anything is opened
        [InlineData("structure A = { val q = 1 }\nopen A\nstructure B = { val r = q }\n0")]
        // Annotations that promise too much
        [InlineData("val f : 'a -> 'a = fun x -> x + 1;; f")]
        [InlineData("val f : 'a -> 'b = fun x -> x;; f")]
        [InlineData("fun x -> let y : 'a = x in y")]
        [InlineData("structure M = { fun f x : 'a -> 'a = x ^ \"a\" }\n0")]
        // Constructor patterns
        [InlineData("match Some 1 with Some -> 1 | None -> 0 end")]
        [InlineData("match Some 1 with Some x -> x | None y -> 0 end")]
        // Exceptions carry their declared type
        [InlineData("exception E of int\n(raise (E 1)) handle E s -> s ^ \"a\"")]
        // Whether this is a field or a member depends on the argument
        [InlineData("fun List -> List.length")]
        public void IsRejected(string source)
        {
            Assert.Throws<TypeException>(() => TypeOf(source));
        }

        [Theory]
        [InlineData("fun f x = x ^ \"a\"")]
        [InlineData("val f = 1")]
        [InlineData("fun g x = x")]
        public void StructureThatDoesNotFitItsSignature_IsRejected(string member)
        {
            Assert.Throws<ModuleException>(() => TypeOf($"signature S = {{ val f : int -> int }}\nstructure M : S = {{ {member} }}\n0"));
        }

        [Fact]
        public void SignatureCannotRequireAMoreGeneralType()
        {
            Assert.Throws<ModuleException>(() => TypeOf("signature S = { val f : 'a -> 'a }\nstructure M : S = { fun f x = x + 1 }\n0"));
        }

        // Compiles and runs each input like the REPL, and returns the type and value of the last one
        private (string Type, string Value) RunSession(params string[] inputs)
        {
            var (fe, ev, _, _) = CompileAndInitialize("0");
            string type = "", value = "";
            foreach (var input in inputs)
            {
                var (decls, mods, expr, exprType) = fe.Compile(input);
                ev.LoadModules(mods);
                fe.InferTopVals(mods, decls);
                ev.ApplyValDecls(decls);
                if (expr == null) continue;
                type = TypePrinter.Print(exprType!);
                value = ev.Eval(expr, ev.GlobalEnv).ToString();
            }
            return (type, value);
        }

        [Fact]
        public void LaterInputs_SeePolymorphicTypesOfEarlierOnes()
        {
            Assert.Equal("(int, string)", RunSession("structure M = { fun id x = x }", "(M.id 1, M.id \"a\")").Type);
            Assert.Equal("(int box, string box)", RunSession("datatype 'a box = Box of 'a", "(Box 1, Box \"a\")").Type);
            Assert.Equal("(int, string)", RunSession("fun id x = x", "(id 1, id \"a\")").Type);
            Assert.Equal("int -> int", RunSession("signature S = { val f : int -> int }", "structure M : S = { fun f x = x }", "M.f").Type);
        }

        [Fact]
        public void LaterInputs_AreCheckedAgainstEarlierStructures()
        {
            Assert.Throws<TypeException>(() => RunSession("structure M = { val k = 1 }", "M.k ^ \"a\""));
        }

        [Fact]
        public void RedefinedDatatype_IsAnotherType()
        {
            string[] session = { "datatype t = A of int", "datatype u = U of t", "val x = A 1", "datatype t = A of string" };
            Assert.Equal("t/1", RunSession(session.Append("x").ToArray()).Type);
            Assert.Equal(("t", "<A \"s\">"), RunSession(session.Append("A \"s\"").ToArray()));
            Assert.Throws<TypeException>(() => RunSession(session.Append("match x with A s -> s ^ \"b\" end").ToArray()));
            Assert.Throws<TypeException>(() => RunSession(session.Append("U (A \"s\")").ToArray()));
        }

        [Fact]
        public void DatatypeOverRedefinedDatatype_IsAnotherType()
        {
            Assert.Throws<TypeException>(() => RunSession(
                "datatype t = A of int", "datatype u = U of t", "val x = U (A 1)",
                "datatype t = A of string\ndatatype u = U of t",
                "match x with U y -> match y with A s -> s ^ \"b\" end end"));
        }

        [Fact]
        public void EqualityOfDatatypes_IsKnownToLaterInputs()
        {
            string[] session = { "datatype t = F of int -> int", "val x = F (fun n -> n)" };
            Assert.Throws<TypeException>(() => RunSession(session.Append("x = x").ToArray()));
            // The new t supports equality, but the type of x still does not
            session = session.Append("datatype t = A").ToArray();
            Assert.Equal("true", RunSession(session.Append("A = A").ToArray()).Value);
            Assert.Throws<TypeException>(() => RunSession(session.Append("x = x").ToArray()));
        }

        [Fact]
        public void SignatureCannotHideThatEqualityIsNeeded()
        {
            Assert.Throws<ModuleException>(() => TypeOf("signature S = { val eq : 'a -> 'a -> bool }\nstructure M : S = { fun eq x y = x = y }\n0"));
            Assert.Equal("bool", TypeOf("signature S = { val eq : ''a -> ''a -> bool }\nstructure M : S = { fun eq x y = x = y }\nM.eq 1 1"));
        }

        [Fact]
        public void DatatypeRepeatedUnchanged_IsTheSameType()
        {
            Assert.Equal("t", RunSession("datatype t = A of int", "val x = A 1", "datatype t = A of int", "x").Type);
        }

        [Fact]
        public void ExceptionCannotBeRedefinedWithAnotherType()
        {
            Assert.Throws<TypeException>(() => RunSession("exception E of int", "exception E of string"));
            RunSession("exception E of int", "exception E of int");
        }
    }
}
