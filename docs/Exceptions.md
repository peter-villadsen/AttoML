# Exceptions

Exceptions are values of type `exn`.

- **Declaring**: `exception Oops`, or with a payload: `exception Code of int`
- **Raising**: `raise e`, where `e : exn`. It has any type, so it can be used anywhere
- **Handling**: `expr handle pattern -> e1 | pattern when condition -> e2 | ...`

`handle` evaluates `expr`. If that raises an exception, the first case whose pattern matches and whose guard, if any, is true gives the result. If there is none, the exception goes on to the next enclosing `handle`. An exception raised by a guard replaces the first one and is not caught by the same `handle`. All cases must have the same type as `expr`.

`handle` has no `end`, so put parentheses around it if a `|` that belongs to something else follows.

```repl
>> exception Code of int

>> (raise (Code 3)) handle Code n -> n
val it : int = 3

>> (raise (Fail "nope")) handle Fail s when s = "" -> "empty" | Fail s -> s
val it : string = "nope"

>> (10 mod 0) handle Div -> 42
val it : int = 42

>> Math.sqrt (-1.0) handle Domain -> 0.0
val it : float = 0

>> String.toInt "12x" handle Fail _ -> -1
val it : int = -1

>> (List.head []) handle _ -> 0
val it : int = 0
```

## Built-in exceptions

| Exception | Raised by |
|---|---|
| `Fail of string` | Library functions, with a message: `List.head []`, `String.toInt "x"`. Also when the stack overflows |
| `Div` | `div`, `mod` and `/` on integers, when the divisor is zero |
| `Overflow` | Results that do not fit in an `int` |
| `Domain` | Functions in `Math` and `IntInf.pow`, for arguments they are not defined for |
| `Subscript` | `String.sub` and `String.substring`, for positions outside the string |
| `Match of string` | A `match` without a case for the value. There is a warning before the program runs, see [PatternMatching.md](PatternMatching.md) |
| `Io of string` | `TextIO` |
| `Http of string` | `Http`, also for an error status such as 404 |

Operations on `float` follow IEEE 754 and never raise: `1.0 / 0.0` is `Infinity`.

An exception cannot be declared again with another payload type.

Library modules do not hide these names. `SymCalc` has a constructor that is also called `Div`; after loading the module, `Div` is still the exception, and the constructor is written `Expr.Div`.

## Implementation

The exceptions above are declared in `src/AttoML.Interpreter/Prelude/Basis.atto`. When a program raises an exception, the interpreter throws the .NET exception `AttoException`, which carries the `exn` value, and `handle` catches only that. Any other .NET exception means that there is an error in the interpreter.
