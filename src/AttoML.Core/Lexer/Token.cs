using System;

namespace AttoML.Core.Lexer
{
    public enum TokenKind
    {
        EOF,
        Identifier,
        IntLiteral,
        FloatLiteral,
        IntInfLiteral,
        StringLiteral,
        BoolLiteral,
        Unit,
        // Keywords
        Match,
        With,
        When,
        Case,
        Type,
        Of,
        Let,
        Rec,
        In,
        Fun,
        And, // joins functions
        Fn,
        If,
        Then,
        Else,
        Open,
        Structure,
        Signature,
        Val,
        Exception,
        Raise,
        Handle,
        End,
        ModuleQualifiedSep, // '.'
        // Punctuation
        Plus,
        Minus,
        Star,
        Slash,
        LParen,
        RParen,
        LBrace,
        RBrace,
        LBracket,
        RBracket,
        Comma,
        Arrow, // '->'
        FatArrow, // '=>'
        Equals, // '='
        EqEq,   // '=='
        BangEq, // '!='
        NotEqual, // '<>'
        Colon,
        ColonColon, // '::'
        At,    // '@'
        Bar,   // '|'
        Pipe,  // '|>'
        SemiSemi, // ';;' ends a top-level expression or declaration
        LessThan, // '<'
        GreaterThan, // '>'
        LessEqual,   // '<='
        GreaterEqual, // '>='
        AndThen, // keyword 'andthen'
        OrElse,  // keyword 'orelse'
        Caret,   // '^'
        Quote,   // '\'' for type variables
    }

    public readonly struct Token
    {
        public TokenKind Kind { get; }
        public string Text { get; }
        public int Position { get; }

        public Token(TokenKind kind, string text, int position)
        {
            Kind = kind;
            Text = text;
            Position = position;
        }

        public override string ToString() => $"{Kind}('{Text}')@{Position}";
    }
}
