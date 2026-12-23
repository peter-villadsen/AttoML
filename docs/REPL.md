# The Prompt

```bash
dotnet run --project src/AttoML.Interpreter
```

An input is run as soon as it is complete. If a line ends in the middle of something, such as an open parenthesis, a `match` without `end`, or an operator without a right side, the prompt changes to `..` and waits for the rest:

```repl
>> fun twice f x =
.. f (f x)
val twice : ('a -> 'a) -> 'a -> 'a = <fun>
val it : ('a -> 'a) -> 'a -> 'a = <fun>

>> twice (fun x -> x * 10) 7
val it : int = 700

>> match [1, 2] with
.. [] -> "empty"
.. | _ -> "not empty"
.. end
val it : string = "not empty"
```

Because of this, an operator that continues on the next line must be at the end of the line, not at the start of the next one. The same goes for the `and` between functions that call each other. A `\` at the end of a line also continues it. To leave an input that you do not want to complete, type `;;` on a line of its own.

`it` is the value of the last input. Definitions remain until they are replaced. If an input has an error, nothing in it is defined, except for the values before an exception:

```repl
>> 6 * 7
val it : int = 42

>> it + 1
val it : int = 43

>> val x = 1 + "a"
error: line 1, column 13: Application type mismatch: func int -> int applied to arg string. Type mismatch: int vs string

>> x
error: line 1, column 1: Unbound variable 'x'
```

Start with `--verbose` to see what is loaded and how the input is parsed.

## Several expressions

Declarations and expressions are evaluated in source order, in files and at the prompt. A line break does not end an expression, so `f 1` followed by `g 2` on the next line means `f 1 g 2`. Put `;;` between them. It is not needed before or after something that starts with a keyword such as `val`, `let`, `if` or `open`:

```repl
>> val x = 20;; x + 1;; it * 2
val x : int = 20
val it : int = 21
val it : int = 42
```
