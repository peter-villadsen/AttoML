# Missing Cases

AttoML warns about every `match` that does not have a case for every value, and lists patterns for the values that are missing. Adding cases with these patterns removes the warning.

```repl
>> fun describe x = match x with (true, []) -> "a" | (_, [n]) -> "b" end
warning: line 1, column 18: No case for (true, _ :: _ :: _), (false, []), (false, _ :: _ :: _)
val describe : (bool, ['a]) -> string = <fun>
val it : (bool, ['a]) -> string = <fun>

>> fun first (x :: _) = x
warning: line 1, column 11: No case for []
val first : ['a] -> 'a = <fun>
val it : ['a] -> 'a = <fun>

>> let (Some n, m) = (Some 1, 2) in n + m
warning: line 1, column 5: No case for (None, _)
val it : int = 3

>> match 3 with 1 -> "one" | 2 -> "two" end
warning: line 1, column 1: No case for other values (_)
error: uncaught exception <Match "no case for 3 in 1 | 2">

>> fun sign n = match n with n when n > 0 -> 1 | n when n <= 0 -> 0 end
warning: line 1, column 14: No case for other values (_). Cases with 'when' do not count, because the condition can be false
val sign : int -> int = <fun>
val it : int -> int = <fun>
```

- Patterns in parameters and in `let` are checked too.
- At most four patterns are listed, followed by `...` if there are more.
- A case with `when` does not count, because the condition can be false. In the last example, `when` is not needed on the last case: `n -> 0` says the same, without a warning.
- Numbers, strings and exceptions cannot all be listed, so a `match` on them needs a case with `_` or a variable.
- `handle` is not checked. An exception without a case goes on to the next enclosing `handle`.
- A warning does not stop the program. When you run a file, warnings go to standard error, and the exit code does not change.

If a value without a case turns up when the program runs, the exception `Match` is raised. See [Exceptions.md](Exceptions.md).

There is no warning about cases that can never be reached because earlier ones cover the same values.

## Implementation

`src/AttoML.Core/Types/MissingCases.cs` has the algorithm, which is from Luc Maranget, "Warnings for pattern matching" (2007). `TypeInference` calls it for each `match` after checking the types. It needs exponential time in the worst case, so it gives up on extremely complicated matches. Then the warning can be incomplete or absent.

`MissingCasesTests` compares the warnings with what happens when random matches are run on all values of a type.
