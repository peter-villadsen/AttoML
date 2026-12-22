# REPL Usage

- Prompt shows `>>` for the first line and `..` for subsequent lines in a multi-line block.
- Enter one or more lines, then either:
  - Press Enter on an empty line, or
  - Type `;;` on a line by itself

This submits the accumulated block for compilation and execution.

The REPL also auto-continues only when delimiters are unbalanced (e.g., an open `(`, `{`, or `[` without a matching close) or when a line ends with a trailing `\`. Otherwise, single lines are executed immediately without requiring a blank line.

## Several expressions

Declarations and expressions are evaluated in source order, in files and in the REPL. Each result is printed, and the value of the latest expression is available as `it`.

A line break does not end an expression, so `f 1` followed by `g 2` on the next line means `f 1 g 2`. Put `;;` between them. It is not needed before or after something that starts with a keyword such as `val`, `let`, `if` or `open`:

```
val x = 20;;
x + 1;;
it * 2
```

prints

```
val x : int = 20
val it : int = 21
val it : int = 42
```

Top-level convenience:
- You can define named functions with sugar:
  - `fun add x y = x + y` defines a curried function `add`.
  - `fun addPair (x, y) = x + y` defines a function that pattern-matches a tuple parameter.
  - These desugar to `val` bindings with nested `fun`s (and `match` for tuple patterns).

Examples:

```
>> val x = 1
.. val y = 2
.. ;;
val x : int = 1
val y : int = 2
val it : int = 2
>> x + y
val it : int = 3
>> (1 / 0) handle Div -> 42
val it : int = 42
>> (Math.sqrt (0.0 - 1.0)) handle Domain -> 0.0
val it : float = 0
```
