# Architecture Overview

Projects:
- `AttoML.Core`: Frontend (lexing, parsing, AST, types, HM inference), modules, `Frontend` driver.
- `AttoML.Interpreter`: Runtime values, environments, evaluator, built-ins, prelude, REPL.
- `AttoML.Tests`: xUnit tests for frontend, typing, evaluation, modules, examples, and the samples in the documentation.

Data Structures:
- Tokens: `TokenKind`, `Token`
- AST: `Expr` variants (literals, `Var`, `Fun`, `App`, `Let`, `LetRec`, `IfThenElse`, `Tuple`, `List`, `Record`, `Qualify`, `Match`, `Raise`, `Handle`), top-level decls (`ValDecl`, `FunGroupDecl`, `ExprDecl`, `TypeDecl`, `ExceptionDecl`, `StructureDecl`, `SignatureDecl`, `OpenDecl`), `Pattern` nodes
- Types: `Type` variants (`TVar`, `TConst`, `TFun`, `TTuple`, `TList`, `TSet`, `TMap`, `TRecord`, `TAdt`), `Scheme`, `Subst`, `TypeEnv`
- Values: runtime `Value` variants and `Env`

Separation of Phases:
- Lexing: `Lexer`
- Parsing: `Parser`
- Typing: `TypeInference`
- Evaluation: `Evaluator`
- Module handling: `ModuleSystem`
- All of these together: `Session` runs source texts one after the other. The command line, the REPL (`Repl`) and the tests use it.

Library:
- `Builtins/*.cs`: modules written in C#. Their types are in `Frontend`.
- `Prelude/*.atto`: modules written in AttoML. `Session` lists them; most are loaded when a program first mentions them.

Errors:
- `AttoMLException` and its subclasses are errors in the program, found before it runs. They have a position in the source.
- `AttoException` carries an exception of the program itself.
- A `Warning` is about a valid program. `Frontend.Warnings` has those of the last source text.

Reuse: The frontend is designed for reuse by a future compiler backend.
