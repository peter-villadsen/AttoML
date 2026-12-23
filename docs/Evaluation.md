# Evaluation Model

- Values: integers, floats, strings, booleans, unit, tuples, closures, modules.
- Environments: `Env` is a chain of immutable local bindings in front of a table of globals. Entering a scope adds one link; the table is copied only when a shared one is written to, so `Clone` is a cheap snapshot.
- Tail calls: `Evaluator.Eval` loops on expressions in tail position instead of recursing, so tail calls between AttoML functions use no host stack. The expression protected by `handle` and guards are not in tail position. Calls made by builtins go through `ClosureVal.Invoke`, which does use host stack.
- Closures: `ClosureVal` captures the environment as it is when the function is defined and is represented as `<fun>`. Redefining a top-level name later does not affect functions that already use it. A top-level `fun` can call itself; a `val` cannot.
- Let: evaluate binding, extend environment, evaluate body.
- Let rec: create a closure that refers to itself; extend environment with the closure.
- Qualified access: `Module.name` resolved via injected qualified names.
- Modules: structures evaluate all `let` bindings into a `ModuleVal`, then inject `Module.name` into global env; `open` brings members into scope.
 - Pattern matching: evaluate the scrutinee, then try patterns top-to-bottom; binds variables on success, evaluates the guard (`when`) if there is one, and evaluates the branch, or goes on to the next case if the guard is false; errors on non-exhaustive matches at runtime.
 - Boolean short-circuit: `andthen`/`orelse` are parsed into `if then else` forms so the right-hand side only evaluates when needed.

## Exceptions

- Language-level exceptions are values of type `exn` (e.g., `<Div>`, `<Domain>`, `<Fail "msg">`).
- `raise e` throws a host-side `AttoException` that carries the `exn` value.
- `expr handle pat -> e1 | ...` is implemented by evaluating `expr` and catching `AttoException`; the payload `exn` value is matched against the handlers, including their guards.
- We keep host errors (e.g., interpreter bugs or IO) as normal .NET exceptions; only language-level raises use `AttoException`.
- Operators and libraries can raise:
	- `/` on integers, `div`, and `mod` with zero divisor raise `Div`.
	- `Math.sqrt` for `x < 0` and `Math.log` for `x <= 0` raise `Domain`.

See also: `docs/Exceptions.md` for language surface and examples.

Key files:
- `src/AttoML.Interpreter/Runtime/Value.cs`
- `src/AttoML.Interpreter/Runtime/Env.cs`
- `src/AttoML.Interpreter/Runtime/Evaluator.cs`
- `src/AttoML.Interpreter/Runtime/AttoException.cs`
