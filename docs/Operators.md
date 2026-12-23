# Operators

From tightest to loosest:

| Operators | Associativity | Operands |
|---|---|---|
| function application | left | |
| `-` before an operand | - | `int`, `float` or `intinf` |
| `*` `/` | left | `int`, `float` or `intinf` |
| `div` `mod` | left | `int` or `intinf` |
| `+` `-` | left | `int`, `float` or `intinf` |
| `^` | left | `string` |
| `::` `@` | right | an element and a list, two lists |
| `\|>` | left | a value and a function |
| `<` `>` `<=` `>=` | left | `int`, `float`, `intinf` or `string` |
| `=` `<>` (also `==` `!=`) | left | any type without functions, exceptions or streams |
| `andalso` (also `andthen`) | left | `bool` |
| `orelse` | left | `bool` |
| `handle` | - | see [Exceptions.md](Exceptions.md) |

`*`, `/`, `div` and `mod` have the same precedence, as do `+`, `-` and `^`, and all comparisons.

- Both operands must have the same type, except for `::` and `|>`.
- Operands are evaluated once, from left to right. `andalso` and `orelse` evaluate the right one only if it matters. (`and` is not an operator; it joins functions that call each other.)
- `div` rounds down, and `mod` has the sign of the divisor, as in Standard ML. `/` on integers is the same as `div`. A divisor of zero raises `Div`.
- An `int` result that does not fit in 32 bits raises `Overflow`.
- `=` compares structure: tuples, lists, records, sets, maps and constructors with their contents.
- Strings are compared by character code, so `"Z" < "a"`.
- A minus sign after an operand is always a subtraction: write `f (-1)`, not `f -1`.

```repl
>> 1 + 2 * 3
val it : int = 7

>> (10 div 3, 10 mod 3)
val it : (int, int) = (3, 1)

>> (-10 div 3, -10 mod 3)
val it : (int, int) = (-4, 2)

>> let x = 2 in -x * 3
val it : int = -6

>> 1 :: 2 :: [] @ [3]
val it : [int] = [1, 2, 3]

>> 5 |> (fun x -> x + 1) |> String.ofInt
val it : string = "6"

>> {x = 1, y = [2]} = {x = 1, y = [2]}
val it : bool = true

>> None <> Some 1
val it : bool = true

>> false andalso (1 div 0 = 1)
val it : bool = false
```

## Implementation

The parser turns operators into calls of built-in functions, such as `Base.add` and `List.append`, and `andalso` and `orelse` into `if`. An operator always means the built-in function, even if a program defines its own structure `List`.
