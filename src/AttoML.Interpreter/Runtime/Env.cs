using System.Collections.Generic;

namespace AttoML.Interpreter.Runtime
{
    /// <summary>
    /// A runtime environment: a chain of immutable local bindings in front of a table of
    /// global/module bindings.
    ///
    /// Entering a scope adds one link to the chain. The table is shared between environments and
    /// copied only when one of them writes to it, so <see cref="Clone"/> is O(1) but still behaves
    /// as an independent snapshot.
    /// </summary>
    public sealed class Env
    {
        private sealed class Binding
        {
            public readonly string Name;
            public readonly Value Value;
            public readonly Binding? Next;
            public Binding(string name, Value value, Binding? next)
            {
                Name = name;
                Value = value;
                Next = next;
            }
        }

        private Dictionary<string, Value> _table;
        private bool _tableShared;
        private Binding? _locals;

        public Env()
        {
            _table = new Dictionary<string, Value>();
        }

        private Env(Dictionary<string, Value> table, Binding? locals)
        {
            _table = table;
            _tableShared = true;
            _locals = locals;
        }

        /// <summary>Adds or replaces a binding in this environment, leaving clones unaffected.</summary>
        public void Set(string name, Value val)
        {
            if (_locals != null)
            {
                // A table entry would be hidden by a local of the same name.
                Bind(name, val);
                return;
            }
            if (_tableShared)
            {
                _table = new Dictionary<string, Value>(_table);
                _tableShared = false;
            }
            _table[name] = val;
        }

        public bool TryGet(string name, out Value val)
        {
            for (var b = _locals; b != null; b = b.Next)
            {
                if (b.Name == name)
                {
                    val = b.Value;
                    return true;
                }
            }
            return _table.TryGetValue(name, out val!);
        }

        /// <summary>Returns an O(1) snapshot of this environment.</summary>
        public Env Clone()
        {
            _tableShared = true;
            return new Env(_table, _locals);
        }

        /// <summary>
        /// Returns an environment for a closure to capture, unaffected by later calls to Set.
        /// Only global and module environments are written to after code has run in them, and those
        /// have no locals, so an environment with locals can be shared as it is.
        /// </summary>
        public Env Capture() => _locals == null ? Clone() : this;

        /// <summary>Returns a new environment with one extra local binding.</summary>
        public Env Extend(string name, Value val)
        {
            _tableShared = true;
            return new Env(_table, new Binding(name, val, _locals));
        }

        /// <summary>
        /// Adds a local binding in place. Only for an environment that is still being built,
        /// such as a recursive function's own scope or a pattern's bindings.
        /// </summary>
        internal void Bind(string name, Value val) => _locals = new Binding(name, val, _locals);
    }
}
