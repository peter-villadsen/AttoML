# AttoML

AttoML is a small functional language in the ML family, with an interpreter written in C#. It has Hindley–Milner type inference, algebraic data types, pattern matching with guards, exceptions, structures and signatures, and a library that includes parser combinators and symbolic math.

It is meant for learning and experimenting: the whole implementation is small enough to read.

```ml
datatype 'a tree = Leaf | Node of 'a tree * 'a * 'a tree

fun insert x t = match t with
    Leaf -> Node (Leaf, x, Leaf)
  | Node (l, y, r) when x < y -> Node (insert x l, y, r)
  | Node (l, y, r) when x > y -> Node (l, y, insert x r)
  | _ -> t
  end

fun toList t = match t with
    Leaf -> []
  | Node (l, x, r) -> toList l @ [x] @ toList r
  end

val sorted = ["pear", "apple", "fig"] |> List.foldl (fun t -> fun x -> insert x t) Leaf |> toList
```

No types are written, but all are checked. The inferred type of `insert` is `'ord -> 'ord tree -> 'ord tree`, where `'ord` stands for the types that can be compared with `<`.

## Quick start

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/peter-villadsen/AttoML.git
cd AttoML
dotnet run --project src/AttoML.Interpreter                             # interactive prompt
dotnet run --project src/AttoML.Interpreter examples/math_demo.atto     # run a file
dotnet test                                                             # run the tests
```

`--help` lists the options. The folder [examples](examples) has larger programs.

## A tour

The parts marked `>>` are typed at the prompt. After an expression, `it` is its value. More about the prompt is in [docs/REPL.md](docs/REPL.md).

### Values and operators

```repl
>> 1 + 2 * 3
val it : int = 7

>> 1.5 + 2.25
val it : float = 3.75

>> -7 div 2
val it : int = -4

>> -7 mod 2
val it : int = 1

>> "abc" ^ "def"
val it : string = "abcdef"

>> 1 < 2 andalso "a" < "b"
val it : bool = true

>> (1, "hello", true)
val it : (int, string, bool) = (1, "hello", true)
```

- `+ - * /` work on `int`, `float` and `intinf`. The operands must have the same type; there are no implicit conversions.
- `div` and `mod` work on `int` and `intinf` and round down, as in Standard ML. `/` on integers does the same.
- `< > <= >=` compare numbers and strings, and `=` and `<>` compare everything that contains no functions.
- `andalso` and `orelse` evaluate their right side only if needed.

An `int` has 32 bits. A result that does not fit raises `Overflow`. An `intinf`, written with the suffix `I`, has no limit:

```repl
>> 2147483647 + 1
error: uncaught exception <Overflow>

>> 2147483647I + 1I
val it : intinf = 2147483648I

>> IntInf.pow 2I 100
val it : intinf = 1267650600228229401496703205376I
```

See [docs/Operators.md](docs/Operators.md) for all operators and their precedence.

### Functions

```repl
>> fun add x y = x + y
val add : 'num -> 'num -> 'num = <fun>
val it : 'num -> 'num -> 'num = <fun>

>> add 1 2
val it : int = 3

>> (fun x -> x * 2) 21
val it : int = 42

>> (fn x => x * 2) 21
val it : int = 42

>> fun swap (a, b) = (b, a)
val swap : ('a, 'b) -> ('b, 'a) = <fun>
val it : ('a, 'b) -> ('b, 'a) = <fun>

>> let square x = x * x in square 5
val it : int = 25
```

`fun x -> e` and `fn x => e` mean the same, and `->` and `=>` are interchangeable everywhere. Parameters can be patterns, including `()`.

A function defined with `fun`, or `let rec` inside an expression, can call itself. Functions that call each other are joined with `and`:

```ml
fun even n = if n = 0 then true else odd (n - 1)
and odd n = if n = 0 then false else even (n - 1);;

even 10
```

`|>` passes a value to a function:

```repl
>> [1, 2, 3, 4, 5] |>
.. List.map (fun x -> x * 2) |>
.. List.filter (fun x -> x > 5)
val it : [int] = [6, 8, 10]
```

### Lists, records and pattern matching

```repl
>> 1 :: [2, 3] @ [4]
val it : [int] = [1, 2, 3, 4]

>> match [1, 2, 3] with [] -> 0 | first :: rest -> first end
val it : int = 1

>> let point = {x = 3.0, y = 4.0} in Math.sqrt (point.x * point.x + point.y * point.y)
val it : float = 5

>> match {x = 10, y = 20} with {x = a, y = b} -> a + b end
val it : int = 30

>> match {data = [(1, "a"), (2, "b")]} with {data = _ :: (n, s) :: _} -> s | _ -> "" end
val it : string = "b"
```

Every `match` is closed with `end`. Patterns are `_`, variables, literals, tuples, lists, `h :: t`, records and constructors, nested in any way. A constructor binds tighter than `::`, so `Some x :: rest` means `(Some x) :: rest`.

A case can have a condition, written with `when`. If it is false, the next case is tried:

```repl
>> fun sign n = match n with n when n > 0 -> 1 | n when n < 0 -> -1 | _ -> 0 end
val sign : int -> int = <fun>
val it : int -> int = <fun>

>> sign (-5)
val it : int = -1
```

You get a warning if a value has no case. The program still runs, and raises the exception `Match` if it meets such a value:

```repl
>> datatype light = Off | On | Dimmed of int

>> fun power l = match l with Off -> 0 | Dimmed n when n < 100 -> n end
warning: line 1, column 15: No case for On, Dimmed _. Cases with 'when' do not count, because the condition can be false
val power : light -> int = <fun>
val it : light -> int = <fun>

>> power On
error: uncaught exception <Match "no case for <On> in Off | Dimmed n when ...">
```

So when you add a constructor to a datatype, the warnings show you which functions to update. More in [docs/PatternMatching.md](docs/PatternMatching.md).

### Data types

```repl
>> datatype color = Red | Green | Blue

>> Red
val it : color = <Red>

>> datatype ('a, 'b) either = Left of 'a | Right of 'b

>> [Left 42, Right "error"]
val it : [(int, string) either] = [<Left 42>, <Right "error">]

>> datatype 'a chain = Empty | Link of 'a * 'a chain

>> Link (1, Link (2, Empty))
val it : int chain = <Link (1, <Link (2, <Empty>)>)>
```

`type` can be used instead of `datatype`. The types `'a option` (`None`, `Some`), `('a, 'b) result` (`Ok`, `Error`) and `order` (`LESS`, `EQUAL`, `GREATER`) are built in.

### Exceptions

```repl
>> (1 div 0) handle Div -> 42
val it : int = 42

>> exception Code of int

>> (raise (Code 7)) handle Code n when n > 5 -> n | Code _ -> 0
val it : int = 7

>> (List.head []) handle _ -> 0
val it : int = 0
```

Run-time errors in a program that passed the type checker are exceptions that it can handle. The built-in ones are listed in [docs/Exceptions.md](docs/Exceptions.md).

### Type annotations

Annotations are optional, and are checked:

```repl
>> val x : int = 1
val x : int = 1
val it : int = 1

>> val f : int -> int = fun x -> x
val f : int -> int = <fun>
val it : int -> int = <fun>

>> val g : 'a -> 'a = fun x -> x + 1
error: Type annotation 'a -> 'a is more general than the actual type int -> int
```

Parameters cannot have annotations.

### Structures and signatures

```ml
signature COUNTER = {
  val start : int,
  val next : int -> int
}

structure Counter : COUNTER = {
  val step = 2,
  val start = 0,
  fun next n = n + step
}

val a = Counter.next Counter.start

open Counter
val b = next a
```

The functions in a structure can call each other in any order. See [docs/Modules.md](docs/Modules.md).

### Comments and separators

Comments are written `(* ... *)`, which can be nested, or `// ...` to the end of the line.

A line break does not end an expression. Put `;;` after an expression if the next line would otherwise continue it:

```ml
1 + 1;;
"two";;
val x = 3;;
x * 2
```

## Library

| Module | Contents |
|---|---|
| `List` | `append`, `map`, `filter`, `foldl`, `foldr`, `exists`, `all`, `head`/`hd`, `tail`/`tl`, `length`, `null`, `cons`. Also available without `List.` |
| `String` | `size`/`length`, `concat`, `concatList`, `sub`, `substring`, `explode`, `implode`, `translate`, `compare`, `equalsIgnoreCase`, `isPrefix`, `isSuffix`, `contains`, `ofInt`, `ofFloat`, `toInt`, `toFloat` |
| `Char` | `isSpace`, `isDigit`, `isAlpha`, `isAlnum`. A character is a string of length one |
| `Math` | `pi`, `exp`, `log`, `pow`, `sqrt`, `sin`, `cos`, `atan`, `asin`, `acos`, `atan2`, `sinh`, `cosh`, `tanh` |
| `IntInf` | `fromInt`, `toInt`, `fromString`, `toString`, `add`, `sub`, `mul`, `div`, `mod`, `neg`, `abs`, `sign`, `compare`, `min`, `max`, `pow` |
| `Option` | `isSome`, `isNone`, `getOr`, `map`, `map2`, `bind`/`andThen`, `filter`, `fold`, `orElse`, `toList`, `fromList` |
| `Result` | `isOk`, `isError`, `getOr`, `getError`, `map`, `mapError`, `map2`, `bind`/`andThen`, `orElse`, `orElse2`, `andAlso`, `fold`, `toOption`, `errorToOption` |
| `Tuple` | `fst`, `snd`, `swap`, `curry`, `uncurry`, `fst3`, `snd3`, `thd3` |
| `Set` | `empty`, `singleton`, `add`, `remove`, `contains`, `size`, `isEmpty`, `union`, `intersect`, `diff`, `isSubset`, `toList`, `fromList` |
| `Map` | `empty`, `singleton`, `add`, `remove`, `get`, `contains`, `size`, `isEmpty`, `keys`, `values`, `toList`, `fromList`, `mapValues`, `fold` |
| `TextIO` | `print`, files and standard streams. See [docs/TextIO_and_HTTP.md](docs/TextIO_and_HTTP.md) |
| `Http` | `get`, `getWithHeaders`, `post`, `postJson`. See [docs/TextIO_and_HTTP.md](docs/TextIO_and_HTTP.md) |
| `Complex` | `C (re, im)`, `mk`, `re`, `im`, `add`, `sub`, `mul`, `conj`, `magnitude`, `magnitudeSquared`, `ofPolar`, `toPolar` |
| `Parser`, `State`, `Writer` | Monads for parsing, state and logging, with the applications `Random` and `Traced`. See [docs/Monads.md](docs/Monads.md) |
| `SymCalc` | Symbolic math: `parse`, `simplify`, `diff`, `toString` and more |
| `EGraph`, `LaTeXRewrite`, `LaTeX` | Simplification with equality saturation, and LaTeX output |

All functions are curried: `IntInf.pow 2I 100`, not `IntInf.pow (2I, 100)`. The modules from `Complex` on, and `Char`, are loaded when a program first mentions them.

```repl
>> Option.map (fun x -> x * 2) (Some 21)
val it : int option = <Some 42>

>> Result.bind (fun x -> if x > 0 then Ok (x * 2) else Error "negative") (Ok 21)
val it : (int, string) result = <Ok 42>

>> Set.union (Set.fromList [1, 2]) (Set.fromList [2, 3])
val it : int set = {1, 2, 3}

>> let m = Map.fromList [("one", 1), ("two", 2)] in Map.get "two" m
val it : int option = <Some 2>

>> Map.fold (fun k -> fun v -> fun sum -> sum + v) 0 (Map.fromList [(1, 10), (2, 20)])
val it : int = 30

>> Tuple.curry (fun (x, y) -> x + y) 3 5
val it : int = 8

>> Complex.magnitude (C (3.0, 4.0))
val it : float = 5
```

Sets and maps are immutable, and adding an element copies them.

## Recursion depth

A call in tail position does not use the stack, so a loop written as recursion can run forever:

```repl
>> let rec loop n acc = if n = 0 then acc else loop (n - 1) (acc + 1) in loop 1000000 0
val it : int = 1000000
```

These are in tail position: the body of a function or `let`, the branches of `if`, `match` and `handle`, and the right side of `andalso` and `orelse`.

Other calls, such as `n + sum (n - 1)`, can be nested about 200,000 deep. After that they raise `Fail "stack overflow"`. The same goes for an expression protected by `handle`, and for functions called back by built-in functions such as `List.map`.

Matching `x :: rest` copies the rest of the list, so walking a long list that way takes quadratic time. `List.foldl` and the other functions in `List` do not have this problem.

## Compared to Standard ML

AttoML looks and works like the core of Standard ML, but it is not a subset. The main differences:

| | Standard ML | AttoML |
|---|---|---|
| Matching | `case x of p => e` | `match x with p -> e end` |
| Guards | none | `p when condition -> e` |
| Negative numbers | `~1` | `-1` |
| Local definitions | `let val x = 1 in e end` | `let x = 1 in e` |
| Functions by cases | `fun f 0 = 1 \| f n = n` | `match` in the body |
| Structures | `struct ... end` | `{ ..., ... }`, with commas |
| `=` on `real`/`float` | not allowed | allowed |
| Characters | `char` | strings of length one |

Not available: `ref` and arrays, functors, abstract types, type abbreviations, `as` patterns, user-defined infix operators, and expression sequences `(a; b)`. Use `let _ = a in b` for the last one.

## How it works

`AttoML.Core` contains the lexer, parser and type inference. `AttoML.Interpreter` contains the evaluator, which walks the syntax tree, the built-in modules, and the part of the library that is written in AttoML itself ([Prelude](src/AttoML.Interpreter/Prelude)).

- [Architecture](docs/Architecture.md)
- [Type inference](docs/HindleyMilner.md)
- [Evaluation](docs/Evaluation.md)
- [Modules](docs/Modules.md)
- [Pattern matching](docs/PatternMatching.md)

The tests run the example programs and the code samples in this documentation. They also check the type inference with thousands of random programs.

## License

[MIT](LICENSE)
