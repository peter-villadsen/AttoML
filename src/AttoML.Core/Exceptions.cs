using System;

namespace AttoML.Core
{
    /// <summary>
    /// Base exception for all AttoML errors
    /// </summary>
    public class AttoMLException : Exception
    {
        /// <summary>Where in the source text the error is, or -1 if that is not known.</summary>
        public int Position { get; set; } = -1;

        /// <summary>Whether the source ended too early, so that more text could make it valid.</summary>
        public bool AtEnd { get; init; }

        /// <summary>The message, with the line and column if they are known.</summary>
        public string Describe(string source) => Describe(source, Position, Message);

        internal static string Describe(string source, int position, string message)
        {
            if (position < 0 || position > source.Length) return message;
            int line = 1, column = 1;
            for (int i = 0; i < position; i++)
            {
                if (source[i] == '\n') { line++; column = 1; } else column++;
            }
            return $"line {line}, column {column}: {message}";
        }

        public AttoMLException(string message) : base(message) { }
        public AttoMLException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Something in a valid program that is probably a mistake.</summary>
    public sealed record Warning(int Position, string Message)
    {
        /// <summary>The message, with the line and column if they are known.</summary>
        public string Describe(string source) => AttoMLException.Describe(source, Position, Message);
    }

    /// <summary>
    /// Exception thrown during lexical analysis
    /// </summary>
    public class LexerException : AttoMLException
    {
        public LexerException(string message, int position = -1) : base(message)
        {
            Position = position;
        }
    }

    /// <summary>
    /// Exception thrown during parsing
    /// </summary>
    public class ParseException : AttoMLException
    {
        public ParseException(string message) : base(message) { }
    }

    /// <summary>
    /// Exception thrown during type inference
    /// </summary>
    public class TypeException : AttoMLException
    {
        public TypeException(string message) : base(message) { }
        public TypeException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Exception thrown during module system operations
    /// </summary>
    public class ModuleException : AttoMLException
    {
        public string? ModuleName { get; }

        public ModuleException(string message) : base(message) { }

        public ModuleException(string message, string moduleName) : base(message)
        {
            ModuleName = moduleName;
        }
    }
}
