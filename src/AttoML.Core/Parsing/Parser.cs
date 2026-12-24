using AttoML.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using AttoML.Core.Lexer;

namespace AttoML.Core.Parsing
{
    public sealed class Parser
    {
        private readonly List<Token> _tokens;
        private int _pos;

        public Parser(IEnumerable<Token> tokens)
        {
            _tokens = new List<Token>(tokens);
            _pos = 0;
        }

        private Token Peek(int offset = 0) => _pos + offset < _tokens.Count ? _tokens[_pos + offset] : _tokens[^1];
        private TokenKind Kind => Peek().Kind;
        private Token Next() => _tokens[_pos++];
        private bool Match(TokenKind kind) { if (Kind == kind) { _pos++; return true; } return false; }
        private Token Expect(TokenKind kind)
        {
            if (Kind != kind) throw Error($"Expected {Describe(kind)} but got {Found}");
            return Next();
        }

        // An error at the current token
        private ParseException Error(string message) => new(Kind == TokenKind.And ? $"{message}. {AndHint}" : message) { Position = Peek().Position, AtEnd = Kind == TokenKind.EOF };

        private const string AndHint = "'and' joins top-level functions; the Boolean operator is 'andalso'";

        private string Found => Peek() switch
        {
            { Kind: TokenKind.EOF } => "end of input",
            { Kind: TokenKind.StringLiteral } => "a string",
            var t => $"'{t.Text}'"
        };

        private static string Describe(TokenKind kind) => kind switch
        {
            TokenKind.Identifier => "a name",
            TokenKind.Equals => "'='",
            TokenKind.Colon => "':'",
            TokenKind.Quote => "a type variable",
            TokenKind.LParen => "'('",
            TokenKind.RParen => "')'",
            TokenKind.LBracket => "'['",
            TokenKind.RBracket => "']'",
            TokenKind.LBrace => "'{'",
            TokenKind.RBrace => "'}'",
            _ => $"'{kind.ToString().ToLowerInvariant()}'"
        };

        private static T At<T>(int position, T expr) where T : Expr
        {
            if (expr is not UnitLit && expr.Position < 0) expr.Position = position; // UnitLit is shared
            return expr;
        }

        // Helper to accept either -> or => for backward compatibility
        private void ExpectArrow()
        {
            if (Kind == TokenKind.Arrow || Kind == TokenKind.FatArrow)
            {
                Next();
            }
            else
            {
                throw Error($"Expected '->' or '=>' but got {Found}");
            }
        }

        // STANDARD ML COMPATIBILITY: Keywords can be used as identifiers in binding positions
        // This matches the behavior of SML/NJ, OCaml, and other ML implementations
        // Keywords that can be used as identifiers (parameter names, pattern variables, etc.)
        private bool IsBindableKeyword(TokenKind kind)
        {
            return kind == TokenKind.Open || kind == TokenKind.Type ||
                   kind == TokenKind.In || kind == TokenKind.Case ||
                   kind == TokenKind.Of || kind == TokenKind.End ||
                   kind == TokenKind.Match || kind == TokenKind.With ||
                   kind == TokenKind.Then || kind == TokenKind.Else ||
                   kind == TokenKind.Handle;
            // Note: We keep these reserved for parsing:
            // Fun, Let, Rec, If, Val, Structure, Signature, Exception, Raise, When, And
        }

        private bool IsIdentifierOrBindable()
        {
            return Kind == TokenKind.Identifier || IsBindableKeyword(Kind);
        }

        private string ExpectIdentifierOrBindable(string context = "")
        {
            if (IsIdentifierOrBindable())
            {
                var text = Peek().Text;
                Next();
                return text;
            }
            var contextMsg = string.IsNullOrEmpty(context) ? "" : $" in {context}";
            throw Error($"Expected identifier{contextMsg}, got {Found}");
        }

        /// <summary>
        /// Parses a whole source text. A final expression is returned separately; expressions that
        /// have a val declaration or another expression after them are ExprDecls among the modules,
        /// so that everything can be evaluated in source order.
        /// </summary>
        public (List<ModuleDecl> modules, Expr? expr) ParseCompilationUnit()
        {
            var modules = new List<ModuleDecl>();
            while (Kind != TokenKind.EOF)
            {
                if (Match(TokenKind.SemiSemi)) continue;
                if (Kind == TokenKind.Structure)
                {
                    modules.Add(ParseStructure());
                }
                else if (Kind == TokenKind.Signature)
                {
                    modules.Add(ParseSignature());
                }
                else if (Kind == TokenKind.Type)
                {
                    modules.Add(ParseTypeDecl());
                }
                else if (Kind == TokenKind.Exception)
                {
                    modules.Add(ParseExceptionDecl());
                }
                else if (Kind == TokenKind.Open)
                {
                    modules.Add(ParseOpen());
                }
                else if (Kind == TokenKind.Val)
                {
                    modules.Add(ParseTopValDecl());
                }
                else if (IsTopLevelFunDecl())
                {
                    modules.Add(ParseTopLevelFunDecls());
                }
                else
                {
                    modules.Add(new ExprDecl(ParseExpr()));
                }
            }
            int last = modules.FindLastIndex(d => d is ValDecl or FunGroupDecl or ExprDecl);
            if (last >= 0 && modules[last] is ExprDecl final)
            {
                modules.RemoveAt(last);
                return (modules, final.Expr);
            }
            return (modules, null);
        }

        private bool IsTopLevelFunDecl()
        {
            if (Kind != TokenKind.Fun) return false;
            // Look for: fun <name> <param> ... = expr
            // Distinguish from anonymous function: fun <param> -> expr
            var t1 = Peek(1);
            if (t1.Kind != TokenKind.Identifier) return false; // function name
            var t2 = Peek(2);
            if (t2.Kind == TokenKind.Arrow) return false; // anonymous function
            // Require that a parameter follows the function name
            return t2.Kind == TokenKind.Identifier || IsBindableKeyword(t2.Kind) || IsStructuredPatternStart(t2.Kind);
        }

        private static bool IsStructuredPatternStart(TokenKind kind) => kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace;

        // fun f p1 p2 ... = body [and g p1 ... = body]*
        private ModuleDecl ParseTopLevelFunDecls()
        {
            var functions = new List<Binding>();
            Expect(TokenKind.Fun);
            do
            {
                // 'fun f x = a and b' was perhaps meant as a condition
                if (functions.Count > 0 && Kind != TokenKind.Identifier) throw Error($"Expected a function name after 'and' but got {Found}. {AndHint}");
                var name = Expect(TokenKind.Identifier).Text;
                if (functions.Exists(b => b.Name == name)) throw Error($"Function '{name}' is defined twice in the same group");
                if (functions.Count > 0 && !IsParameterStart) throw Error($"Expected a parameter for function '{name}' but got {Found}. {AndHint}");
                var parameters = ParseParameters(name);
                if (functions.Count > 0 && Kind != TokenKind.Equals) throw Error($"Expected '=' after the parameters of function '{name}' but got {Found}. {AndHint}");
                Expect(TokenKind.Equals);
                functions.Add(new Binding(name, null, Curry(parameters, ParseExpr())));
            } while (Match(TokenKind.And));
            if (functions.Count > 1) return new FunGroupDecl(functions);

            // val name = let rec name p1 = fun p2 -> ... -> body in name
            var (single, fun) = (functions[0].Name, (Fun)functions[0].Expr);
            return new ValDecl(single, null, At(fun.Position, new LetRec(single, fun.Param, null, fun.Body, new Var(single))));
        }

        private bool IsParameterStart => IsIdentifierOrBindable() || IsStructuredPatternStart(Kind);

        // A parameter is a name, or a pattern: (a, b), (), [x], {x = a}
        private (string Name, Pattern? Pattern) ParseParameter() => IsIdentifierOrBindable()
            ? (ExpectIdentifierOrBindable("function parameter"), null)
            : ("__arg", ParseAtomicPattern());

        private List<(string Name, Pattern? Pattern)> ParseParameters(string function)
        {
            if (!IsParameterStart) throw Error($"Expected at least one parameter after function name '{function}', got {Found}");
            var parameters = new List<(string Name, Pattern? Pattern)>();
            var names = new HashSet<string>();
            while (IsParameterStart)
            {
                var start = Peek().Position;
                var parameter = ParseParameter();
                foreach (var name in parameter.Pattern?.Names() ?? new[] { parameter.Name })
                {
                    if (name != "_" && !names.Add(name)) throw new ParseException($"Parameter '{name}' of function '{function}' is defined twice") { Position = start };
                }
                parameters.Add(parameter);
            }
            return parameters;
        }

        // fun p1 -> fun p2 -> ... -> body, where a pattern becomes fun __arg -> match __arg with pattern -> ...
        private static Fun Curry(List<(string Name, Pattern? Pattern)> parameters, Expr body)
        {
            for (int i = parameters.Count - 1; i >= 0; i--)
            {
                var (name, pattern) = parameters[i];
                var start = body.Position;
                if (pattern != null) body = At(pattern.Position, new Match(At(start, new Var(name)), new List<(Pattern, Expr?, Expr)> { (pattern, null, body) }));
                body = At(start, new Fun(name, body));
            }
            return (Fun)body;
        }

        private ValDecl ParseTopValDecl()
        {
            Expect(TokenKind.Val);
            var name = ExpectIdentifierOrBindable("val declaration name");
            TypeExpr? texpr = null;
            if (Match(TokenKind.Colon))
            {
                texpr = ParseTypeExpr();
            }
            Expect(TokenKind.Equals);
            var e = ParseExpr();
            return new ValDecl(name, texpr, e);
        }

        public Expr ParseExpr()
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            return At(Peek().Position, Kind switch
            {
                TokenKind.Let => ParseLetOrLetRec(),
                TokenKind.If => ParseIfThenElse(),
                TokenKind.Fun or TokenKind.Fn => ParseAnonymousFunction(),
                TokenKind.Match => ParseMatch(),
                TokenKind.Raise => ParseRaise(),
                _ => ParseApp()
            });
        }

        private Expr ParseLetOrLetRec()
        {
            Expect(TokenKind.Let);
            bool isRec = Match(TokenKind.Rec);
            // let (a, b) = e in body, and the same for [a, b] and {x = a}
            if (!isRec && IsStructuredPatternStart(Kind))
            {
                var pattern = ParseAtomicPattern();
                var (annotation, value, rest) = ParseLetRemainder();
                // let __tmp = value in match __tmp with pattern -> rest
                var match = At(pattern.Position, new Match(new Var("__tmp"), new List<(Pattern, Expr?, Expr)> { (pattern, null, rest) }));
                return new Let("__tmp", annotation, value, match);
            }

            var name = ExpectIdentifierOrBindable("let binding name");
            if (!isRec && !IsParameterStart)
            {
                var (annotation, value, rest) = ParseLetRemainder();
                return new Let(name, annotation, value, rest);
            }

            // let [rec] f p1 p2 ... = body in rest
            var parameters = ParseParameters(name);
            var (type, body, inBody) = ParseLetRemainder();
            var fun = Curry(parameters, body);
            return isRec ? new LetRec(name, fun.Param, type, fun.Body, inBody) : new Let(name, type, fun, inBody);
        }

        // [: type] = value in body
        private (TypeExpr? Type, Expr Value, Expr Body) ParseLetRemainder()
        {
            var type = Match(TokenKind.Colon) ? ParseTypeExpr() : null;
            Expect(TokenKind.Equals);
            var value = ParseExpr();
            Expect(TokenKind.In);
            return (type, value, ParseExpr());
        }

        private Expr ParseIfThenElse()
        {
            Expect(TokenKind.If);
            var cond = ParseExpr();
            Expect(TokenKind.Then);
            var thenE = ParseExpr();
            Expect(TokenKind.Else);
            var elseE = ParseExpr();
            return new IfThenElse(cond, thenE, elseE);
        }

        // fun p -> body, or fn p => body
        private Expr ParseAnonymousFunction()
        {
            Next();
            if (!IsParameterStart) throw Error($"Expected a parameter for the function, got {Found}");
            var parameter = ParseParameter();
            ExpectArrow();
            return Curry(new List<(string, Pattern?)> { parameter }, ParseExpr());
        }

        // Binary operators from loosest to tightest. Application binds tighter than all of them,
        // and 'handle' looser.
        private enum Precedence { None, OrElse, AndThen, Relational, Pipe, Cons, Additive, Multiplicative }

        private Expr ParseApp()
        {
            var expr = ParseBinary(Precedence.OrElse);
            while (Match(TokenKind.Handle))
            {
                expr = new Handle(expr, ParseHandleCases());
            }
            return expr;
        }

        private Precedence OperatorPrecedence()
        {
            switch (Kind)
            {
                case TokenKind.OrElse: return Precedence.OrElse;
                case TokenKind.AndThen: return Precedence.AndThen;
                case TokenKind.Equals:
                case TokenKind.EqEq:
                case TokenKind.NotEqual:
                case TokenKind.BangEq:
                case TokenKind.LessThan:
                case TokenKind.GreaterThan:
                case TokenKind.LessEqual:
                case TokenKind.GreaterEqual: return Precedence.Relational;
                case TokenKind.Pipe: return Precedence.Pipe;
                case TokenKind.At:
                case TokenKind.ColonColon: return Precedence.Cons;
                case TokenKind.Plus:
                case TokenKind.Minus:
                case TokenKind.Caret: return Precedence.Additive;
                case TokenKind.Star:
                case TokenKind.Slash: return Precedence.Multiplicative;
                case TokenKind.Identifier:
                    return Peek().Text switch
                    {
                        "div" or "mod" => Precedence.Multiplicative,
                        _ => Precedence.None
                    };
                default: return Precedence.None;
            }
        }

        // Precedence climbing: parses operators binding at least as tightly as 'min'
        private Expr ParseBinary(Precedence min)
        {
            int start = Peek().Position;
            var left = ParseApplication();
            while (true)
            {
                var prec = OperatorPrecedence();
                if (prec == Precedence.None || prec < min) return left;
                var op = Next();
                // '::' and '@' associate to the right, everything else to the left
                var right = ParseBinary(prec == Precedence.Cons ? prec : prec + 1);
                left = At(start, MakeBinary(op, left, right));
            }
        }

        private Expr ParseApplication()
        {
            int start = Peek().Position;
            // A minus sign here comes before an operand; the operator never gets here. '-f x' is '-(f x)'.
            if (Kind == TokenKind.Minus && Peek(1).Kind is not (TokenKind.IntLiteral or TokenKind.FloatLiteral or TokenKind.IntInfLiteral))
            {
                RuntimeHelpers.EnsureSufficientExecutionStack();
                Next();
                return At(start, new App(Operator("Base", "neg"), ParseApplication()));
            }
            var expr = ParseAtom();
            while (!ShouldStopParsing() && OperatorPrecedence() == Precedence.None)
            {
                expr = At(start, new App(expr, ParseAtom()));
            }
            return expr;
        }

        private bool ShouldStopParsing()
        {
            if (Kind == TokenKind.RParen || Kind == TokenKind.RBracket || Kind == TokenKind.EOF ||
                Kind == TokenKind.In || Kind == TokenKind.Then || Kind == TokenKind.Else ||
                Kind == TokenKind.RBrace || Kind == TokenKind.With || Kind == TokenKind.End ||
                Kind == TokenKind.Bar || Kind == TokenKind.Comma || Kind == TokenKind.Handle ||
                Kind == TokenKind.SemiSemi || Kind == TokenKind.And || Kind == TokenKind.Arrow || Kind == TokenKind.FatArrow)
            {
                return true;
            }
            // Avoid starting a new form like let/fun/if/fn/match/val
            if (Kind == TokenKind.Let || Kind == TokenKind.Fun || Kind == TokenKind.Fn ||
                Kind == TokenKind.If || Kind == TokenKind.Match || Kind == TokenKind.Structure ||
                Kind == TokenKind.Signature || Kind == TokenKind.Open || Kind == TokenKind.Type ||
                Kind == TokenKind.Val || Kind == TokenKind.Exception)
            {
                return true;
            }
            return false;
        }

        private static Qualify Operator(string module, string name) => new(module, name, isOperator: true);

        // Operators are rewritten to calls of builtin functions, see docs/Operators.md
        private static Expr MakeBinary(Token op, Expr left, Expr right)
        {
            Expr Call(string module, string name) => new App(At(left.Position, new App(At(op.Position, Operator(module, name)), left)), right);
            Expr Base(string name) => Call("Base", name);

            switch (op.Kind)
            {
                case TokenKind.OrElse: return new IfThenElse(left, new BoolLit(true), right);
                case TokenKind.AndThen: return new IfThenElse(left, right, new BoolLit(false));
                case TokenKind.Equals:
                case TokenKind.EqEq: return Base("eq");
                case TokenKind.NotEqual:
                case TokenKind.BangEq: return new App(Operator("Base", "not"), At(left.Position, Base("eq")));
                case TokenKind.LessThan: return Base("lt");
                case TokenKind.GreaterThan: return Base("gt");
                case TokenKind.LessEqual: return Base("le");
                case TokenKind.GreaterEqual: return Base("ge");
                case TokenKind.Pipe: return new App(right, left);
                case TokenKind.At: return Call("List", "append");
                case TokenKind.ColonColon: return Call("List", "cons");
                case TokenKind.Caret: return Call("String", "concat");
                case TokenKind.Plus: return Base("add");
                case TokenKind.Minus: return Base("sub");
                case TokenKind.Star: return Base("mul");
                case TokenKind.Slash: return Base("div");
                case TokenKind.Identifier: return Base(op.Text == "div" ? "idiv" : op.Text); // div, mod
                default: throw new NotSupportedException($"Unknown operator {op.Kind}");
            }
        }

        private Expr ParseAtom() => At(Peek().Position, ParseAtomWithoutPosition());

        // Numbers are parsed together with a minus sign, because the smallest int has no positive counterpart
        private bool IsNumberStart => Kind is TokenKind.IntLiteral or TokenKind.FloatLiteral or TokenKind.IntInfLiteral
            || Kind == TokenKind.Minus && Peek(1).Kind is TokenKind.IntLiteral or TokenKind.FloatLiteral or TokenKind.IntInfLiteral;

        private int ParseInt()
        {
            var text = ParseSign() + Peek().Text;
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
                throw Error($"{text} is too large for an int. Write {text}I for an intinf");
            Next();
            return value;
        }

        private double ParseFloat()
        {
            var text = ParseSign() + Peek().Text;
            var value = double.Parse(text, CultureInfo.InvariantCulture);
            if (double.IsInfinity(value)) throw Error($"{text} is too large for a float");
            Next();
            return value;
        }

        private BigInteger ParseIntInf() => BigInteger.Parse(ParseSign() + Next().Text, CultureInfo.InvariantCulture);

        private string ParseSign() => Match(TokenKind.Minus) ? "-" : "";

        private Expr ParseAtomWithoutPosition()
        {
            if (IsNumberStart)
            {
                return Peek(Kind == TokenKind.Minus ? 1 : 0).Kind switch
                {
                    TokenKind.IntLiteral => new IntLit(ParseInt()),
                    TokenKind.FloatLiteral => new FloatLit(ParseFloat()),
                    _ => new IntInfLit(ParseIntInf())
                };
            }
            switch (Kind)
            {
                case TokenKind.StringLiteral:
                    return new StringLit(Next().Text);
                case TokenKind.BoolLiteral:
                    return new BoolLit(Next().Text == "true");
                case TokenKind.Unit:
                    Next(); return UnitLit.Instance;
                case TokenKind.Identifier:
                    // Might be qualified: Module.Name
                    var id = Expect(TokenKind.Identifier).Text;
                    if (Match(TokenKind.ModuleQualifiedSep))
                    {
                        var member = ExpectIdentifierOrBindable("qualified member name");
                        return new Qualify(id, member);
                    }
                    return new Var(id);
                case TokenKind.LParen:
                    return ParseParenOrTuple();
                case TokenKind.LBracket:
                    return ParseList();
                case TokenKind.LBrace:
                    return ParseRecord();
                default:
                    // Check if it's a bindable keyword used as a variable
                    if (IsBindableKeyword(Kind))
                    {
                        var keywordText = ExpectIdentifierOrBindable("variable name");
                        // Check for qualified names: keyword.Member
                        if (Match(TokenKind.ModuleQualifiedSep))
                        {
                            var member = ExpectIdentifierOrBindable("qualified member name");
                            return new Qualify(keywordText, member);
                        }
                        return new Var(keywordText);
                    }
                    throw Error($"Unexpected {Found}");
            }
        }

        private Expr ParseMatch()
        {
            Expect(TokenKind.Match);
            var scrutinee = ParseExpr();
            Expect(TokenKind.With);
            var cases = new List<(Pattern, Expr?, Expr)>();
            // Allow optional leading '|'
            if (Kind == TokenKind.Bar)
            {
                Next();
            }
            // Parse pattern-expression pairs until 'end'
            while (Kind != TokenKind.End)
            {
                cases.Add(ParseCase());
                // Continue on Bar
                if (Kind == TokenKind.Bar)
                {
                    Next();
                    continue;
                }
                // Must be followed by 'end'
                if (Kind != TokenKind.End)
                {
                    throw Error($"Expected 'end' or '|' after match case, got {Found}");
                }
            }
            Expect(TokenKind.End);
            return new Match(scrutinee, cases);
        }


        private Expr ParseRaise()
        {
            Expect(TokenKind.Raise);
            var e = ParseExpr();
            return new Raise(e);
        }

        private List<(Pattern, Expr?, Expr)> ParseHandleCases()
        {
            var cases = new List<(Pattern, Expr?, Expr)>();
            // Optional leading '|'
            if (Kind == TokenKind.Bar) Next();
            // Parse pattern-expression pairs
            // Handle clauses end at natural expression boundaries (no explicit 'end')
            while (true)
            {
                cases.Add(ParseCase());
                // Continue on Bar
                if (Kind == TokenKind.Bar)
                {
                    Next();
                    continue;
                }
                break;
            }
            return cases;
        }

        // pattern [when guard] -> expression
        private (Pattern, Expr?, Expr) ParseCase()
        {
            var pat = ParsePattern();
            var guard = Match(TokenKind.When) ? ParseExpr() : null;
            ExpectArrow();
            return (pat, guard, ParseExpr());
        }

        private Pattern ParsePattern()
        {
            var pat = ParseAtomicPattern();

            // Check for cons pattern: pat :: rest
            if (Kind == TokenKind.ColonColon)
            {
                Next();
                var tail = ParsePattern();
                return new PListCons(pat, tail);
            }

            return pat;
        }

        private Pattern ParseAtomicPattern()
        {
            int start = Peek().Position;
            var pattern = ParseAtomicPatternWithoutPosition();
            if (pattern is not (PWildcard or PUnit)) pattern.Position = start; // those two are shared
            return pattern;
        }

        private Pattern ParseAtomicPatternWithoutPosition()
        {
            if (IsNumberStart)
            {
                return Peek(Kind == TokenKind.Minus ? 1 : 0).Kind switch
                {
                    TokenKind.IntLiteral => new PInt(ParseInt()),
                    TokenKind.FloatLiteral => new PFloat(ParseFloat()),
                    _ => new PIntInf(ParseIntInf())
                };
            }
            switch (Kind)
            {
                case TokenKind.StringLiteral:
                    return new PString(Next().Text);
                case TokenKind.BoolLiteral:
                    return new PBool(Next().Text == "true");
                case TokenKind.Unit:
                    Next(); return PUnit.Instance;
                case TokenKind.LParen:
                    return ParseParenOrTuplePattern();
                case TokenKind.LBracket:
                    return ParseListPattern();
                case TokenKind.LBrace:
                    return ParseRecordPattern();
                case TokenKind.Identifier:
                    // Wildcard pattern
                    var idTok = Expect(TokenKind.Identifier);
                    var id = idTok.Text;
                    if (id == "_")
                    {
                        return PWildcard.Instance;
                    }
                    // Qualified constructor pattern Module.Name
                    string? module = null;
                    string name = id;
                    if (Match(TokenKind.ModuleQualifiedSep))
                    {
                        module = id;
                        name = ExpectIdentifierOrBindable("qualified constructor name");
                    }
                    // Constructor pattern if capitalized or qualified; optional payload pattern
                    if (module != null || (name.Length > 0 && char.IsUpper(name[0])))
                    {
                        Pattern? payload = null;
                        if (IsNumberStart || IsPatternStart(Kind))
                        {
                            // Binds tighter than '::', as in expressions: 'Some x :: rest' is '(Some x) :: rest'
                            payload = ParseAtomicPattern();
                        }
                        return new PCtor(module, name, payload);
                    }
                    // Otherwise variable pattern
                    return new PVar(name);
                default:
                    // Check if it's a bindable keyword used as a pattern variable
                    if (IsBindableKeyword(Kind))
                    {
                        var keywordText = ExpectIdentifierOrBindable("pattern variable");
                        // Keywords are always lowercase, so they're pattern variables, not constructors
                        return new PVar(keywordText);
                    }
                    throw Error($"Unexpected {Found} in pattern");
            }
        }

        private bool IsPatternStart(TokenKind k)
        {
            return k == TokenKind.Identifier || k == TokenKind.StringLiteral || k == TokenKind.BoolLiteral || k == TokenKind.Unit || k == TokenKind.LParen || k == TokenKind.LBracket || k == TokenKind.LBrace || IsBindableKeyword(k);
        }

        private Pattern ParseParenOrTuplePattern()
        {
            Expect(TokenKind.LParen);
            if (Match(TokenKind.RParen)) return PUnit.Instance;
            var items = new List<Pattern>();
            items.Add(ParsePattern());
            while (Match(TokenKind.Comma)) items.Add(ParsePattern());
            Expect(TokenKind.RParen);
            if (items.Count == 1)
            {
                return items[0];
            }
            return new PTuple(items);
        }

        private Pattern ParseListPattern()
        {
            Expect(TokenKind.LBracket);
            var items = new List<Pattern>();
            if (Kind != TokenKind.RBracket)
            {
                items.Add(ParsePattern());
                while (Match(TokenKind.Comma))
                {
                    items.Add(ParsePattern());
                }
            }
            Expect(TokenKind.RBracket);
            return new PList(items);
        }

        private Pattern ParseRecordPattern()
        {
            Expect(TokenKind.LBrace);
            var fields = new List<(string, Pattern)>();
            if (Kind != TokenKind.RBrace)
            {
                while (true)
                {
                    var fieldName = Expect(TokenKind.Identifier).Text;
                    Expect(TokenKind.Equals);
                    var pat = ParsePattern();
                    fields.Add((fieldName, pat));
                    if (!Match(TokenKind.Comma))
                    {
                        break;
                    }
                }
            }
            Expect(TokenKind.RBrace);
            return new PRecord(fields);
        }

        private Expr ParseParenOrTuple()
        {
            Expect(TokenKind.LParen);
            var items = new List<Expr>();
            if (Kind == TokenKind.RParen)
            {
                Expect(TokenKind.RParen);
                return UnitLit.Instance;
            }
            items.Add(ParseExpr());
            while (Match(TokenKind.Comma))
            {
                items.Add(ParseExpr());
            }
            Expect(TokenKind.RParen);
            if (items.Count == 1) return items[0];
            return new Tuple(items);
        }

        private StructureDecl ParseStructure()
        {
            Expect(TokenKind.Structure);
            var name = Expect(TokenKind.Identifier).Text;
            string? sigName = null;
            if (Match(TokenKind.Colon))
            {
                sigName = Expect(TokenKind.Identifier).Text;
            }
            Expect(TokenKind.Equals);
            Expect(TokenKind.LBrace);
            var binds = new List<Binding>();
            while (Kind != TokenKind.RBrace)
            {
                // Support val, fun, or let syntax
                if (Kind == TokenKind.Val)
                {
                    // val name : type? = expr
                    Expect(TokenKind.Val);
                    var bn = ExpectIdentifierOrBindable("structure val binding name");
                    TypeExpr? texpr = null;
                    if (Match(TokenKind.Colon))
                    {
                        texpr = ParseTypeExpr();
                    }
                    Expect(TokenKind.Equals);
                    var be = ParseExpr();
                    binds.Add(new Binding(bn, texpr, be));
                }
                else if (Kind == TokenKind.Fun)
                {
                    // fun name p1 p2 ... [: type] = body
                    Expect(TokenKind.Fun);
                    var bn = ExpectIdentifierOrBindable("structure function name");
                    var parameters = ParseParameters(bn);
                    var funTypeAnn = Match(TokenKind.Colon) ? ParseTypeExpr() : null;
                    Expect(TokenKind.Equals);
                    binds.Add(new Binding(bn, funTypeAnn, Curry(parameters, ParseExpr())));
                }
                else if (Kind == TokenKind.Let)
                {
                    // let name : type? = expr (backward compatibility)
                    Expect(TokenKind.Let);
                    var bn = Expect(TokenKind.Identifier).Text;
                    TypeExpr? texpr = null;
                    if (Match(TokenKind.Colon))
                    {
                        texpr = ParseTypeExpr();
                    }
                    Expect(TokenKind.Equals);
                    var be = ParseExpr();
                    binds.Add(new Binding(bn, texpr, be));
                }
                else
                {
                    throw Error($"Expected val, fun, or let in structure body, but got {Found}");
                }
                
                if (Kind == TokenKind.Comma) Next();
            }
            Expect(TokenKind.RBrace);
            return new StructureDecl(name, binds, sigName);
        }

        private SignatureDecl ParseSignature()
        {
            Expect(TokenKind.Signature);
            var name = Expect(TokenKind.Identifier).Text;
            Expect(TokenKind.Equals);
            Expect(TokenKind.LBrace);
            var vals = new List<SignatureVal>();
            while (Kind != TokenKind.RBrace)
            {
                Expect(TokenKind.Val);
                var vn = Expect(TokenKind.Identifier).Text;
                TypeExpr? texpr = null;
                if (Match(TokenKind.Colon))
                {
                    texpr = ParseTypeExpr();
                }
                vals.Add(new SignatureVal(vn, texpr));
                if (Kind == TokenKind.Comma) Next();
            }
            Expect(TokenKind.RBrace);
            return new SignatureDecl(name, vals);
        }

        private OpenDecl ParseOpen()
        {
            Expect(TokenKind.Open);
            var name = Expect(TokenKind.Identifier).Text;
            return new OpenDecl(name);
        }

        private TypeDecl ParseTypeDecl()
        {
            Expect(TokenKind.Type);

            // Parse optional type parameters: 'a or ('a, 'b)
            var typeParams = new List<string>();
            if (Kind == TokenKind.Quote)  // Single param: 'a option
            {
                Next();  // consume '
                typeParams.Add(Expect(TokenKind.Identifier).Text);
            }
            else if (Kind == TokenKind.LParen && Peek(1).Kind == TokenKind.Quote)  // Multiple params: ('a, 'b) either
            {
                Next();  // consume (
                while (true)
                {
                    Expect(TokenKind.Quote);  // '
                    typeParams.Add(Expect(TokenKind.Identifier).Text);
                    if (!Match(TokenKind.Comma)) break;
                }
                Expect(TokenKind.RParen);
            }

            var name = Expect(TokenKind.Identifier).Text;
            Expect(TokenKind.Equals);
            var ctors = new List<TypeCtorDecl>();
            while (true)
            {
                if (Kind == TokenKind.Bar)
                {
                    Next();
                }
                var ctorName = Expect(TokenKind.Identifier).Text;
                TypeExpr? payload = null;
                if (Match(TokenKind.Of))
                {
                    payload = ParseTypeExpr();
                }
                ctors.Add(new TypeCtorDecl(ctorName, payload));
                if (Kind != TokenKind.Bar)
                {
                    break;
                }
            }
            return new TypeDecl(name, typeParams, ctors);
        }

        private ExceptionDecl ParseExceptionDecl()
        {
            Expect(TokenKind.Exception);
            var name = Expect(TokenKind.Identifier).Text;
            TypeExpr? payload = null;
            if (Match(TokenKind.Of))
            {
                payload = ParseTypeExpr();
            }
            return new ExceptionDecl(name, payload);
        }

        private TypeExpr ParseTypeExpr()
        {
            // Parse arrow types with right associativity: a -> b -> c == a -> (b -> c)
            // '*' forms product types; we treat sequences like A * B * C as tuples (A, B, C)
            var left = ParseTypeProduct();
            return Match(TokenKind.Arrow) ? new TypeArrow(left, ParseTypeExpr()) : left;
        }

        private TypeExpr ParseTypeProduct()
        {
            var items = new List<TypeExpr>();
            items.Add(ParseTypeAtom());
            while (Match(TokenKind.Star))
            {
                items.Add(ParseTypeAtom());
            }
            if (items.Count == 1) return items[0];
            return new TypeTuple(items);
        }

        private TypeExpr ParseTypeAtom()
        {
            TypeExpr baseType;
            List<TypeExpr>? args = null; // from "(t1, t2)", which is a tuple unless a type constructor follows
            if (Match(TokenKind.LParen))
            {
                var items = new List<TypeExpr>();
                items.Add(ParseTypeExpr());
                while (Match(TokenKind.Comma)) items.Add(ParseTypeExpr());
                Expect(TokenKind.RParen);
                if (items.Count == 1) baseType = items[0];
                else
                {
                    baseType = new TypeTuple(items);
                    args = items;
                }
            }
            else if (Match(TokenKind.Quote))
            {
                // Type variable: 'a, or ''a for types that support equality
                var prefix = Match(TokenKind.Quote) ? "'" : "";
                baseType = new TypeVar(prefix + Expect(TokenKind.Identifier).Text);
            }
            else
            {
                var id = Expect(TokenKind.Identifier).Text;
                baseType = new TypeName(id);
            }

            // Handle postfix type constructor application (e.g., "t list", "t option", "t map")
            // In ML, type constructors are postfix: "'a list", "('a * 'b) option", etc.
            // Type constructors start with lowercase (by convention) or are predefined types
            // We need to distinguish between type constructors and continuing expressions
            // Type constructors appear when:
            // 1. We just parsed a complete type atom (baseType)
            // 2. Next token is an identifier (potential type constructor)
            // 3. We're not in a context expecting something else (checked by caller)
            while (Kind == TokenKind.Identifier)
            {
                var ctorName = Peek().Text;
                // Check if this looks like a type constructor
                // Type constructors: list, option, result, map, set, etc.
                // We can't easily distinguish from type variables or other uses here,
                // so we'll be permissive and let type checking catch errors
                // However, we need to stop at certain keywords that might follow types
                if (ctorName == "andalso" || ctorName == "orelse" ||
                    ctorName == "of" || ctorName == "in" || ctorName == "then" ||
                    ctorName == "else" || ctorName == "end")
                {
                    // These keywords indicate we've reached the end of the type expression
                    break;
                }
                // Stop at uppercase identifiers (data constructors, not type constructors)
                // Type constructors are lowercase (list, option, map), data constructors are uppercase (Some, None, MYSOME)
                // This prevents consuming data constructors from subsequent expressions
                if (ctorName.Length > 0 && char.IsUpper(ctorName[0]))
                {
                    break;
                }
                Next(); // consume the type constructor
                baseType = new TypeApp(args ?? new List<TypeExpr> { baseType }, ctorName);
                args = null;
            }

            return baseType;
        }

        private Expr ParseList()
        {
            Expect(TokenKind.LBracket);
            var items = new List<Expr>();
            if (Kind == TokenKind.RBracket)
            {
                Expect(TokenKind.RBracket);
                return new ListLit(items);
            }
            items.Add(ParseExpr());
            while (Match(TokenKind.Comma))
            {
                items.Add(ParseExpr());
            }
            Expect(TokenKind.RBracket);
            return new ListLit(items);
        }

        private Expr ParseRecord()
        {
            Expect(TokenKind.LBrace);
            var fields = new List<(string, Expr)>();
            if (Kind == TokenKind.RBrace)
            {
                Expect(TokenKind.RBrace);
                return new RecordLit(fields);
            }
            var name = Expect(TokenKind.Identifier).Text;
            Expect(TokenKind.Equals);
            var e = ParseExpr();
            fields.Add((name, e));
            while (Match(TokenKind.Comma))
            {
                name = Expect(TokenKind.Identifier).Text;
                Expect(TokenKind.Equals);
                e = ParseExpr();
                fields.Add((name, e));
            }
            Expect(TokenKind.RBrace);
            return new RecordLit(fields);
        }
    }
}
