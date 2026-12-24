# Hindley–Milner Type Inference

AttoML infers the most general type of every expression, and rejects programs that could go wrong with a type error at run time. A program that passes can still raise an exception, miss a case in a `match` (with a [warning](PatternMatching.md)), or loop.

## Types

- `int`, `float`, `intinf`, `string`, `bool`, `unit`, `exn`
- Functions `t1 -> t2`, tuples `(t1, t2)`, lists `[t]`, records `{x: t}`, sets, maps, and algebraic data types such as `int option` and `(int, string) either`
- Type variables: `'a` stands for any type, `''a` for types that support equality, `'ord` for the types that can be compared with `<` (`int`, `float`, `intinf` and `string`), `'num` for `int`, `float` or `intinf`, and `'integral` for `int` or `intinf`. Each of these kinds includes the next one

## How it works

`TypeInference` implements algorithm J:

- **One substitution.** Everything learned while inferring an expression goes into one `Subst`. Unification always looks types up in it first, binds each variable at most once, and refuses infinite types (occurs check). So a constraint is never lost, wherever in the expression it comes from.
- **Generalization.** The type of a `let`, `fun` or top-level `val` is generalized over the variables that do not occur in the enclosing scope. In `fun x -> let y = x in ...`, `y` has the type of the parameter `x`, and is not polymorphic. There is no value restriction, because the language has no mutable references.
- **Instantiation.** Each use of a polymorphic name gets fresh type variables.
- **Recursion.** A function has one type inside its own body, and is polymorphic after it.
- **Structures.** `BindingGroups` splits the members into groups of mutually recursive ones. Each group is inferred together, after the groups it refers to, so the order of members does not matter for their types.
- **Numeric operators.** `+ - * /` have type `'num -> 'num -> 'num`, `div` and `mod` have type `'integral -> 'integral -> 'integral`, and `< > <= >=` have type `'ord -> 'ord -> bool`. So both operands must have the same type, and `"a" + "b"` is a type error.
- **Equality.** `=` and `<>` have type `''a -> ''a -> bool`. They compare structure, and work on every type except functions, `exn`, streams, and types that contain one of these. That includes datatypes with a constructor that can hold a function. Unlike in Standard ML, `float` supports equality.

## Annotations and signatures

The type variables of an annotation are promises: `val f : 'a -> 'a = fun x -> x + 1` is rejected, because `f` only works for numbers. If a function compares values, write `''a`: `val same : ''a -> ''a -> bool = fun x -> fun y -> x = y`. There is no way to write `'ord`, `'num` or `'integral` in an annotation. An annotation can also make a type less general, as in `val f : int -> int = fun x -> x`.

Each annotation has its own type variables; an `'a` in an inner annotation is unrelated to an `'a` in an outer one.

Members of `structure M : S` must have types at least as general as the signature `S` says, and are seen from outside with the types of the signature.

## Records

- A field can only be accessed where the record type is known already: `fun r -> r.x` is rejected. Use a pattern instead: `fun r -> match r with {x = a} -> a end`, which takes records with exactly the field `x`.
- `M.x` is a field if a record variable `M` is in scope, and otherwise a member of module `M`.

## Redefinitions in the REPL

- If a datatype `t` is redefined differently, existing values keep the old type, shown as `t/1`.
- An exception cannot be redefined with a different payload type.

## Limitations

- Unknown type names in annotations and datatypes are not reported as such. They act as types without values, so they lead to a type mismatch where they are used.
- A structure member whose value needs a later member type-checks, but fails when the structure is evaluated.

## Tests

- `PrincipalTypeTests`: programs with their most general types, and programs that must be rejected
- `TypeSoundnessTests`: thousands of random programs. Well-typed ones must be accepted with the right type. Programs with random type mistakes must be rejected, or else run without failing and return a value of the inferred type.

## Key files

- `src/AttoML.Core/Types/TypeInference.cs`
- `src/AttoML.Core/Types/Types.cs` (types, `Scheme`, `Subst`)
- `src/AttoML.Core/Types/TypeEnv.cs`
- `src/AttoML.Core/Modules/ModuleSystem.cs` and `BindingGroups.cs` (structures and signatures)
- `src/AttoML.Core/Frontend.cs` (types of builtins, and of declarations across REPL inputs)
