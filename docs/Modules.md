# Module System

Syntax:
- `structure Name = { val x = expr, fun f a b = expr }`, with commas between the members
- `signature Sig = { val x : int, val f : int -> int }`
- `structure Name : Sig = { ... }` checks that all members of the signature exist and have the required types. See [HindleyMilner.md](HindleyMilner.md).
- `open Name` brings `x` into scope, in addition to `Name.x` qualified access. It does not change what operators mean.

```ml
signature STACK = {
  val push : 'a -> 'a list -> 'a list,
  val size : 'a list -> int
}

structure Stack : STACK = {
  fun push x stack = x :: stack,
  fun size stack = List.length stack
}

val two = Stack.size (Stack.push 1 (Stack.push 2 []))
```

The members of a structure can refer to each other in any order, and functions can be mutually recursive. A `val` that needs a later member while the structure is being evaluated raises `Fail`. A structure cannot have two members with the same name. Members that are not in the signature remain visible.

Processing:
- Frontend parses module declarations and loads them into `ModuleSystem`.
- `ModuleSystem.InjectStructuresInto` infers and injects qualified names into the `TypeEnv`.
- Interpreter evaluates structures to `ModuleVal` instances, injects qualified names into the value environment, and applies `open`.

Key files:
- `src/AttoML.Core/Parsing/Syntax.cs`
- `src/AttoML.Core/Parsing/Parser.cs`
- `src/AttoML.Core/Modules/ModuleSystem.cs`
