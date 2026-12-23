using System;
using System.Collections.Generic;
using System.Numerics;
using AttoML.Interpreter.Runtime;

namespace AttoML.Interpreter.Builtins
{
    /// <summary>The functions behind the operators, see docs/Operators.md.</summary>
    public static class BaseModule
    {
        public static ModuleVal Build()
        {
            var m = new Dictionary<string, Value>();
            m["add"] = Arithmetic((x, y) => x + y, (x, y) => x + y, (x, y) => x + y);
            m["sub"] = Arithmetic((x, y) => x - y, (x, y) => x - y, (x, y) => x - y);
            m["mul"] = Arithmetic((x, y) => x * y, (x, y) => x * y, (x, y) => x * y);
            m["div"] = Arithmetic(FloorDiv, (x, y) => x / y, FloorDiv);
            m["idiv"] = m["div"]; // the type checker does not allow float here
            m["mod"] = Arithmetic(FloorMod, (_, _) => throw new InvalidOperationException("mod on float"), FloorMod);
            m["neg"] = new ClosureVal(a => a switch
            {
                IntVal i => Int(-(long)i.Value),
                FloatVal f => new FloatVal(-f.Value),
                IntInfVal ii => new IntInfVal(-ii.Value),
                _ => throw WrongTypes(a, a)
            });
            m["eq"] = Curry2((a, b) => new BoolVal(ValueEqualityComparer.Instance.Equals(a, b)));
            // Floats need their own comparison because of NaN, for which all of these are false
            m["lt"] = Comparison(c => c < 0, (x, y) => x < y);
            m["le"] = Comparison(c => c <= 0, (x, y) => x <= y);
            m["gt"] = Comparison(c => c > 0, (x, y) => x > y);
            m["ge"] = Comparison(c => c >= 0, (x, y) => x >= y);
            m["and"] = Curry2((a, b) => new BoolVal(((BoolVal)a).Value && ((BoolVal)b).Value));
            m["or"] = Curry2((a, b) => new BoolVal(((BoolVal)a).Value || ((BoolVal)b).Value));
            m["not"] = new ClosureVal(a => new BoolVal(!((BoolVal)a).Value));
            return new ModuleVal(m);
        }

        /// <summary>Division that rounds down, as div does in Standard ML: -7 div 2 is -4.</summary>
        public static BigInteger FloorDiv(BigInteger x, BigInteger y)
        {
            if (y.IsZero) throw new AttoException("Div");
            var quotient = BigInteger.DivRem(x, y, out var remainder);
            return !remainder.IsZero && remainder.Sign != y.Sign ? quotient - 1 : quotient;
        }

        /// <summary>The remainder that belongs to FloorDiv. It has the sign of the divisor: -7 mod 2 is 1.</summary>
        public static BigInteger FloorMod(BigInteger x, BigInteger y)
        {
            if (y.IsZero) throw new AttoException("Div");
            var remainder = x % y;
            return !remainder.IsZero && remainder.Sign != y.Sign ? remainder + y : remainder;
        }

        private static long FloorDiv(long x, long y)
        {
            if (y == 0) throw new AttoException("Div");
            var (quotient, remainder) = Math.DivRem(x, y);
            return remainder != 0 && (remainder < 0) != (y < 0) ? quotient - 1 : quotient;
        }

        private static long FloorMod(long x, long y)
        {
            if (y == 0) throw new AttoException("Div");
            var remainder = x % y;
            return remainder != 0 && (remainder < 0) != (y < 0) ? remainder + y : remainder;
        }

        private static Value Curry2(Func<Value, Value, Value> f)
        {
            return new ClosureVal(a => new ClosureVal(b => f(a, b)));
        }

        // The operation on two ints is done with longs, in which no single one of them can overflow
        private static IntVal Int(long result) =>
            result is >= int.MinValue and <= int.MaxValue ? new IntVal((int)result) : throw new AttoException("Overflow");

        private static Value Arithmetic(Func<long, long, long> onInt, Func<double, double, double> onFloat, Func<BigInteger, BigInteger, BigInteger> onIntInf)
        {
            return Curry2((a, b) => (a, b) switch
            {
                (IntVal x, IntVal y) => Int(onInt(x.Value, y.Value)),
                (FloatVal x, FloatVal y) => new FloatVal(onFloat(x.Value, y.Value)),
                (IntInfVal x, IntInfVal y) => new IntInfVal(onIntInf(x.Value, y.Value)),
                _ => throw WrongTypes(a, b)
            });
        }

        private static Value Comparison(Func<int, bool> holds, Func<double, double, bool> onFloat)
        {
            return Curry2((a, b) => new BoolVal((a, b) switch
            {
                (IntVal x, IntVal y) => holds(x.Value.CompareTo(y.Value)),
                (FloatVal x, FloatVal y) => onFloat(x.Value, y.Value),
                (IntInfVal x, IntInfVal y) => holds(x.Value.CompareTo(y.Value)),
                (StringVal x, StringVal y) => holds(string.CompareOrdinal(x.Value, y.Value)),
                _ => throw WrongTypes(a, b)
            }));
        }

        // The type checker prevents this, so it is an error in the interpreter
        private static Exception WrongTypes(Value a, Value b) => new InvalidOperationException($"Operator applied to {a.GetType().Name} and {b.GetType().Name}");
    }
}
