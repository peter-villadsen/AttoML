using AttoML.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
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
        private Token Expect(TokenKind kind) { var t = Next(); if (t.Kind != kind) throw new ParseException(kind.ToString(), t.Kind.ToString()); return t; }

        // Helper to accept either -> or => for backward compatibility
        private void ExpectArrow()
        {
            if (Kind == TokenKind.Arrow || Kind == TokenKind.FatArrow)
            {
                Next();
            }
            else
            {
                throw new ParseException($"Expected '->' or '=>' but got {Kind}");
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
            // Fun, Let, Rec, If, Val, Structure, Signature, Exception, Raise, When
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
            throw new ParseException($"Expected identifier{contextMsg}, got {Kind}");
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
                    modules.Add(ParseTopLevelFunDecl());
                }
                else
                {
                    modules.Add(new ExprDecl(ParseExpr()));
                }
            }
            int last = modules.FindLastIndex(d => d is ValDecl or ExprDecl);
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
            // Require that a parameter-like token follows function name
            // Accept identifier, bindable keyword, or '(' starting a tuple pattern
            if (t2.Kind != TokenKind.Identifier && t2.Kind != TokenKind.LParen && !IsBindableKeyword(t2.Kind))
                return false;
            return true;
        }

        private ValDecl ParseTopLevelFunDecl()
        {
            // fun name p1 p2 ... = body  ==>  val name = let rec name p1 = fun p2 -> ... -> body in name
            // where each pi can be an identifier or a tuple pattern in parentheses.
            Expect(TokenKind.Fun);
            var name = Expect(TokenKind.Identifier).Text;
            var idParams = new List<string>();
            var patParams = new List<Pattern?>(); // parallel list; null when identifier

            bool sawAnyParam = false;
            while (IsIdentifierOrBindable() || Kind == TokenKind.LParen)
            {
                sawAnyParam = true;
                if (IsIdentifierOrBindable())
                {
                    var p = ExpectIdentifierOrBindable("function parameter");
                    idParams.Add(p);
                    patParams.Add(null);
                }
                else
                {
                    // tuple or parenthesized pattern
                    var pat = ParseParenOrTuplePattern();
                    idParams.Add("__arg");
                    patParams.Add(pat);
                }
            }
            if (!sawAnyParam)
            {
                throw new ParseException("Expected at least one parameter after function name");
            }
            Expect(TokenKind.Equals);
            var body = ParseExpr();
            Expr desugared = body;
            for (int i = idParams.Count - 1; i >= 0; i--)
            {
                var pname = idParams[i];
                var ppat = patParams[i];
                if (ppat == null)
                {
                    desugared = new Fun(pname, desugared);
                }
                else
                {
                    // fun __arg -> match __arg with ppat -> desugared
                    var match = new Match(new Var(pname), new List<(Pattern, Expr?, Expr)> { (ppat, null, desugared) });
                    desugared = new Fun(pname, match);
                }
            }
            var outer = (Fun)desugared;
            return new ValDecl(name, null, new LetRec(name, outer.Param, null, outer.Body, new Var(name)));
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
            if (Kind == TokenKind.Let)
                return ParseLetOrLetRec();
            if (Kind == TokenKind.If)
                return ParseIfThenElse();
            if (Kind == TokenKind.Fun)
                return ParseFun();
            if (Kind == TokenKind.Fn)
                return ParseFn();
            if (Kind == TokenKind.Match)
                return ParseMatch();
            if (Kind == TokenKind.Raise)
                return ParseRaise();
            return ParseApp();
        }

        private Expr ParseLetOrLetRec()
        {
            Expect(TokenKind.Let);
            bool isRec = Match(TokenKind.Rec);
            // Support pattern destructuring in non-recursive let via desugaring
            string? name = null;
            Pattern? pat = null;
            if (Kind == TokenKind.LParen)
            {
                pat = ParseParenOrTuplePattern();
            }
            else
            {
                name = ExpectIdentifierOrBindable("let binding name");
            }
            if (isRec)
            {
                var param = ExpectIdentifierOrBindable("let rec parameter");
                TypeExpr? texpr = null;
                if (Match(TokenKind.Colon))
                {
                    texpr = ParseTypeExpr();
                }
                Expect(TokenKind.Equals);
                var body = ParseExpr();
                Expect(TokenKind.In);
                var inBody = ParseExpr();
                return new LetRec(name, param, texpr, body, inBody);
            }
            else
            {
                TypeExpr? texpr = null;
                if (Match(TokenKind.Colon))
                {
                    texpr = ParseTypeExpr();
                }
                Expect(TokenKind.Equals);
                var e1 = ParseExpr();
                Expect(TokenKind.In);
                var e2 = ParseExpr();
                if (pat != null)
                {
                    // let (pat) = e1 in e2  ==>  let __tmp = e1 in match __tmp with pat -> e2
                    var tmp = "__tmp";
                    var match = new Match(new Var(tmp), new List<(Pattern, Expr?, Expr)> { (pat, null, e2) });
                    return new Let(tmp, null, e1, match);
                }
                else
                {
                    return new Let(name!, texpr, e1, e2);
                }
            }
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

        private Expr ParseFun()
        {
            Expect(TokenKind.Fun);
            if (IsIdentifierOrBindable())
            {
                var param = ExpectIdentifierOrBindable("fun parameter");
                ExpectArrow();
                var body = ParseExpr();
                return new Fun(param, body);
            }
            else if (Kind == TokenKind.LParen)
            {
                // Desugar fun (pat) -> body into fun __arg -> match __arg with pat -> body
                var pat = ParseParenOrTuplePattern();
                ExpectArrow();
                var body = ParseExpr();
                var argName = "__arg";
                var match = new Match(new Var(argName), new List<(Pattern, Expr?, Expr)> { (pat, null, body) });
                return new Fun(argName, match);
            }
            else
            {
                throw new ParseException("Expected parameter after 'fun'");
            }
        }

        private Expr ParseFn()
        {
            Expect(TokenKind.Fn);
            if (Kind == TokenKind.Identifier)
            {
                var param = Expect(TokenKind.Identifier).Text;
                ExpectArrow();
                var body = ParseExpr();
                return new Fun(param, body);
            }
            else if (Kind == TokenKind.LParen)
            {
                // Desugar fn (pat) => body into fn __arg => match __arg with pat -> body
                var pat = ParseParenOrTuplePattern();
                ExpectArrow();
                var body = ParseExpr();
                var argName = "__arg";
                var match = new Match(new Var(argName), new List<(Pattern, Expr?, Expr)> { (pat, null, body) });
                return new Fun(argName, match);
            }
            else
            {
                throw new ParseException("Expected parameter after 'fn'");
            }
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
                        "or" => Precedence.OrElse,
                        "and" => Precedence.AndThen,
                        "div" or "mod" => Precedence.Multiplicative,
                        _ => Precedence.None
                    };
                default: return Precedence.None;
            }
        }

        // Precedence climbing: parses operators binding at least as tightly as 'min'
        private Expr ParseBinary(Precedence min)
        {
            var left = ParseApplication();
            while (true)
            {
                var prec = OperatorPrecedence();
                if (prec == Precedence.None || prec < min) return left;
                var op = Next();
                // '::' and '@' associate to the right, everything else to the left
                var right = ParseBinary(prec == Precedence.Cons ? prec : prec + 1);
                left = MakeBinary(op, left, right);
            }
        }

        private Expr ParseApplication()
        {
            var expr = ParseAtom();
            while (!ShouldStopParsing() && OperatorPrecedence() == Precedence.None)
            {
                expr = new App(expr, ParseAtom());
            }
            return expr;
        }

        private bool ShouldStopParsing()
        {
            if (Kind == TokenKind.RParen || Kind == TokenKind.RBracket || Kind == TokenKind.EOF ||
                Kind == TokenKind.In || Kind == TokenKind.Then || Kind == TokenKind.Else ||
                Kind == TokenKind.RBrace || Kind == TokenKind.With || Kind == TokenKind.End ||
                Kind == TokenKind.Bar || Kind == TokenKind.Comma || Kind == TokenKind.Handle ||
                Kind == TokenKind.SemiSemi || Kind == TokenKind.Arrow || Kind == TokenKind.FatArrow)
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

        // Operators are rewritten to calls of builtin functions, see docs/Operators.md
        private static Expr MakeBinary(Token op, Expr left, Expr right)
        {
            static Expr Call(string module, string name, Expr a, Expr b) => new App(new App(new Qualify(module, name), a), b);
            static Expr Base(string name, Expr a, Expr b) => Call("Base", name, a, b);

            switch (op.Kind)
            {
                case TokenKind.OrElse: return new IfThenElse(left, new BoolLit(true), right);
                case TokenKind.AndThen: return new IfThenElse(left, right, new BoolLit(false));
                case TokenKind.Equals:
                case TokenKind.EqEq: return Base("eq", left, right);
                case TokenKind.NotEqual:
                case TokenKind.BangEq: return new App(new Qualify("Base", "not"), Base("eq", left, right));
                case TokenKind.LessThan: return Base("lt", left, right);
                case TokenKind.GreaterThan: return Base("lt", right, left);
                case TokenKind.LessEqual: return Base("or", Base("lt", left, right), Base("eq", left, right));
                case TokenKind.GreaterEqual: return Base("or", Base("lt", right, left), Base("eq", left, right));
                case TokenKind.Pipe: return new App(right, left);
                case TokenKind.At: return Call("List", "append", left, right);
                case TokenKind.ColonColon: return Call("List", "cons", left, right);
                case TokenKind.Caret: return Call("String", "concat", left, right);
                case TokenKind.Plus: return Base("add", left, right);
                case TokenKind.Minus: return Base("sub", left, right);
                case TokenKind.Star: return Base("mul", left, right);
                case TokenKind.Slash: return Base("div", left, right);
                case TokenKind.Identifier: return Base(op.Text == "div" ? "idiv" : op.Text, left, right); // and, or, div, mod
                default: throw new ParseException($"Unknown operator {op.Kind}");
            }
        }

        private Expr ParseAtom()
        {
            switch (Kind)
            {
                case TokenKind.IntLiteral:
                    return new IntLit(int.Parse(Next().Text, CultureInfo.InvariantCulture));
                case TokenKind.FloatLiteral:
                    return new FloatLit(double.Parse(Next().Text, CultureInfo.InvariantCulture));
                case TokenKind.IntInfLiteral:
                    return new IntInfLit(BigInteger.Parse(Next().Text, CultureInfo.InvariantCulture));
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
                case TokenKind.Minus:
                    // Negative literal. Binary minus never gets here: it follows an operand.
                    Next();
                    return Kind switch
                    {
                        TokenKind.IntLiteral => new IntLit(int.Parse("-" + Next().Text, CultureInfo.InvariantCulture)),
                        TokenKind.FloatLiteral => new FloatLit(double.Parse("-" + Next().Text, CultureInfo.InvariantCulture)),
                        TokenKind.IntInfLiteral => new IntInfLit(BigInteger.Parse("-" + Next().Text, CultureInfo.InvariantCulture)),
                        _ => throw new ParseException($"Expected a number after unary '-', got {Kind}")
                    };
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
                    throw new ParseException($"Unexpected token {Kind}");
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
                    throw new ParseException($"Expected 'end' or '|' after match case, got {Kind}");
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
            switch (Kind)
            {
                case TokenKind.IntLiteral:
                    return new PInt(int.Parse(Next().Text, CultureInfo.InvariantCulture));
                case TokenKind.FloatLiteral:
                    return new PFloat(double.Parse(Next().Text, CultureInfo.InvariantCulture));
                case TokenKind.IntInfLiteral:
                    return new PIntInf(BigInteger.Parse(Next().Text, CultureInfo.InvariantCulture));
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
                        if (IsPatternStart(Kind))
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
                    throw new ParseException($"Unexpected token {Kind} in pattern");
            }
        }

        private bool IsPatternStart(TokenKind k)
        {
            return k == TokenKind.Identifier || k == TokenKind.IntLiteral || k == TokenKind.FloatLiteral || k == TokenKind.IntInfLiteral || k == TokenKind.StringLiteral || k == TokenKind.BoolLiteral || k == TokenKind.Unit || k == TokenKind.LParen || k == TokenKind.LBracket || k == TokenKind.LBrace || IsBindableKeyword(k);
        }

        private Pattern ParseParenOrTuplePattern()
        {
            Expect(TokenKind.LParen);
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
                    // fun name p1 p2 ... = body  ==>  desugared to lambda
                    Expect(TokenKind.Fun);
                    var bn = ExpectIdentifierOrBindable("structure function name");
                    var idParams = new List<string>();
                    var patParams = new List<Pattern?>();

                    bool sawAnyParam = false;
                    while (IsIdentifierOrBindable() || Kind == TokenKind.LParen)
                    {
                        sawAnyParam = true;
                        if (IsIdentifierOrBindable())
                        {
                            var p = ExpectIdentifierOrBindable("structure function parameter");
                            idParams.Add(p);
                            patParams.Add(null);
                        }
                        else
                        {
                            var pat = ParseParenOrTuplePattern();
                            idParams.Add("__arg");
                            patParams.Add(pat);
                        }
                    }

                    if (!sawAnyParam)
                    {
                        throw new ParseException($"Expected at least one parameter after function name '{bn}' in structure. Next token: {Kind}");
                    }

                    // Parse optional type annotation for function
                    TypeExpr? funTypeAnn = null;
                    if (Match(TokenKind.Colon))
                    {
                        funTypeAnn = ParseTypeExpr();
                    }

                    Expect(TokenKind.Equals);
                    var body = ParseExpr();

                    // Desugar to nested lambdas
                    Expr desugared = body;
                    for (int i = idParams.Count - 1; i >= 0; i--)
                    {
                        var pname = idParams[i];
                        var ppat = patParams[i];
                        if (ppat == null)
                        {
                            desugared = new Fun(pname, desugared);
                        }
                        else
                        {
                            var match = new Match(new Var(pname), new List<(Pattern, Expr?, Expr)> { (ppat, null, desugared) });
                            desugared = new Fun(pname, match);
                        }
                    }

                    binds.Add(new Binding(bn, funTypeAnn, desugared));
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
                    throw new ParseException($"Expected val, fun, or let in structure body, but got {Kind}");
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
                if (ctorName == "and" || ctorName == "andalso" || ctorName == "orelse" ||
                    ctorName == "of" || ctorName == "in" || ctorName == "then" ||
                    ctorName == "else" || ctorName == "end")
                {
                    // These keywords indicate we've reached the end of the type expression
                    break;
                }
                // CRITICAL FIX: Stop at uppercase identifiers (data constructors, not type constructors)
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
