using System;

namespace AttoML.Interpreter.Runtime
{
    /// <summary>Carries an AttoML exception, which is a value of type exn, through .NET code.</summary>
    public sealed class AttoException : Exception
    {
        public Value Exn { get; }
        public AttoException(Value exn) : base($"uncaught exception {exn}")
        {
            Exn = exn;
        }

        /// <summary>One of the exceptions declared in Prelude/Basis.atto.</summary>
        public AttoException(string constructor, string? message = null)
            : this(new AdtVal(constructor, message == null ? null : new StringVal(message)))
        {
        }
    }
}
