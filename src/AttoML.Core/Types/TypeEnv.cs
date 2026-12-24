using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AttoML.Core.Types
{
    public sealed class TypeEnv
    {
        private ImmutableDictionary<string, Scheme> _env = ImmutableDictionary<string, Scheme>.Empty;
        // The entries with free variables. These are few, and finding them quickly keeps 'let' cheap.
        private ImmutableDictionary<string, Scheme> _open = ImmutableDictionary<string, Scheme>.Empty;

        // Datatypes with values that cannot be compared with '=', because they can contain functions
        private ImmutableHashSet<string> _withoutEquality = ImmutableHashSet<string>.Empty;

        // The constructors of each datatype, in the order in which they are declared
        private ImmutableDictionary<string, IReadOnlyList<(string Name, bool HasPayload)>> _constructors = ImmutableDictionary<string, IReadOnlyList<(string, bool)>>.Empty;

        public IReadOnlyList<(string Name, bool HasPayload)>? ConstructorsOf(string datatype) => _constructors.GetValueOrDefault(datatype);

        public void SetConstructors(string datatype, IReadOnlyList<(string Name, bool HasPayload)> constructors) =>
            _constructors = _constructors.SetItem(datatype, constructors);

        public bool HasEquality(string datatype) => !_withoutEquality.Contains(datatype);

        public void SetEquality(string datatype, bool hasEquality)
        {
            _withoutEquality = hasEquality ? _withoutEquality.Remove(datatype) : _withoutEquality.Add(datatype);
        }

        public void Add(string name, Scheme scheme)
        {
            _env = _env.SetItem(name, scheme);
            _open = scheme.Free.Count > 0 ? _open.SetItem(name, scheme) : _open.Remove(name);
        }

        public bool TryGet(string name, out Scheme scheme) => _env.TryGetValue(name, out scheme!);
        public IEnumerable<string> Names => _env.Keys;

        /// <summary>Type variables that belong to the scope itself, such as the types of enclosing parameters.</summary>
        public IEnumerable<TVar> FreeVars => _open.Values.SelectMany(s => s.Free);

        public TypeEnv Clone() => new() { _env = _env, _open = _open, _withoutEquality = _withoutEquality, _constructors = _constructors };

        public override string ToString() => string.Join(", ", _env.Select(kv => $"{kv.Key}: {kv.Value}"));
    }
}
