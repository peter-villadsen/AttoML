using AttoML.Core;
using AttoML.Core.Lexer;
using AttoML.Core.Modules;
using AttoML.Core.Parsing;
using AttoML.Core.Types;
using AttoML.Interpreter.Builtins;
using AttoML.Interpreter.Runtime;
using Type = AttoML.Core.Types.Type;

namespace AttoML.Interpreter
{
    /// <summary>
    /// An interpreter with the built-in modules and the prelude loaded. Runs source texts one after
    /// the other, each of which can use the definitions of the ones before.
    /// </summary>
    public sealed class Session
    {
        // Loaded in this order
        private static readonly string[] Prelude = { "Basis.atto", "Option.atto", "Result.atto", "TextIO.atto", "Map.atto" };

        // Prelude files that are only loaded when a program mentions one of their structures, which
        // keeps startup fast and their constructor names (Var, Add, C, ...) out of other programs.
        private static readonly (string File, string[] Structures, string[] Requires)[] OptionalPrelude =
        {
            ("Char.atto", new[] { "Char" }, Array.Empty<string>()),
            ("Complex.atto", new[] { "Complex" }, Array.Empty<string>()),
            ("Parser.atto", new[] { "Parser" }, new[] { "Char" }),
            ("State.atto", new[] { "State", "Random" }, Array.Empty<string>()),
            ("Writer.atto", new[] { "Writer", "Traced" }, Array.Empty<string>()),
            ("SymCalc.atto", new[] { "SymCalc" }, Array.Empty<string>()),
            ("EGraph.atto", new[] { "EGraph" }, new[] { "SymCalc" }),
            ("LaTeXRewrite.atto", new[] { "LaTeXRewrite" }, new[] { "EGraph" }),
            ("LaTeX.atto", new[] { "LaTeX" }, new[] { "LaTeXRewrite" }),
        };

        private readonly Action<string>? _log;

        public Frontend Frontend { get; } = new();
        public Evaluator Evaluator { get; } = new();

        /// <param name="log">Receives details about what is loaded and compiled, for verbose mode.</param>
        public Session(Action<string>? log = null)
        {
            _log = log;
            LoadBuiltins();
            foreach (var file in Prelude) LoadPreludeFile(file);
        }

        /// <summary>
        /// Runs a source text, and reports the name, type and value of each top-level definition and
        /// expression as soon as it has been evaluated. Expressions, and the last value, are named "it".
        /// </summary>
        /// <param name="warn">Receives the warnings, before anything is run.</param>
        /// <exception cref="AttoMLException">The program is not valid. Nothing has been run or defined.</exception>
        /// <exception cref="AttoException">The program raised an exception. What it defined before that remains.</exception>
        public void Run(string source, Action<string, Type, Value> report, Action<Warning>? warn = null)
        {
            LoadReferencedPrelude(source);

            // If something is wrong before the first value has been reported, nothing must remain: a name
            // with the type of the new definition but the value of an old one would break type safety
            var undoTypes = Frontend.Snapshot();
            var undoValues = Evaluator.Snapshot();
            List<ModuleDecl> decls;
            Expr? expr;
            Type? exprType;
            List<(string Name, Scheme Scheme)> types;
            try
            {
                (decls, var modules, expr, exprType) = Frontend.Compile(source);
                foreach (var d in decls) _log?.Invoke($"Declaration: {AstPrinter.Print(d)}");
                if (expr != null) _log?.Invoke($"Expression: {AstPrinter.Print(expr)}");
                types = Frontend.InferTopLevel(decls);
                Evaluator.LoadModules(modules);
                Evaluator.ApplyOpen(decls);
                ModuleSystem.ApplyOpens(Frontend.BaseTypeEnv, decls);
            }
            catch
            {
                undoTypes();
                undoValues();
                throw;
            }

            if (warn != null)
            {
                foreach (var warning in Frontend.Warnings) warn(warning);
            }

            (Scheme Scheme, Value Value)? last = null;
            foreach (var ((name, scheme), value) in types.Zip(Evaluator.EvalTopLevel(decls)))
            {
                Frontend.BaseTypeEnv.Add(name, scheme);
                report(name, scheme.Type, value);
                last = (scheme, value);
            }
            if (expr != null) last = (Scheme.Close(exprType!), Evaluator.Eval(expr, Evaluator.GlobalEnv));
            if (last == null) return;
            var (lastScheme, lastValue) = last.Value;
            Frontend.BaseTypeEnv.Add("it", lastScheme);
            Evaluator.GlobalEnv.Set("it", lastValue);
            report("it", expr != null ? exprType! : lastScheme.Type, lastValue);
        }

        private void LoadBuiltins()
        {
            void Load(string name, ModuleVal module, bool open = false)
            {
                Evaluator.Modules[name] = module;
                foreach (var (member, value) in module.Members)
                {
                    Evaluator.GlobalEnv.Set($"{name}.{member}", value);
                    if (open) Evaluator.GlobalEnv.Set(member, value);
                }
            }

            Load("Base", BaseModule.Build(), open: true);
            Load("Math", MathModule.Build());
            Load("List", ListModule.Build(), open: true);
            Load("String", StringModule.Build());
            Load("IntInf", IntInfModule.Build());
            Load("Tuple", TupleModule.Build());
            Load("Set", SetModule.Build());
            Load("Http", HttpModule.Build());
            // Wrapped by the modules Map and TextIO of the prelude
            Load("MapImplementation", MapImplementationModule.Build());
            Load("TextIOImplementation", TextIOImplementationModule.Build());
        }

        /// <summary>
        /// Loads the optional prelude modules that the source refers to, as "open M" or "M.name".
        /// A structure of the same name defined by the user takes priority.
        /// </summary>
        private void LoadReferencedPrelude(string source)
        {
            void Require(string structure)
            {
                if (Evaluator.Modules.ContainsKey(structure)) return;
                foreach (var (file, structures, requires) in OptionalPrelude)
                {
                    if (!structures.Contains(structure)) continue;
                    foreach (var dependency in requires) Require(dependency);
                    LoadPreludeFile(file);
                }
            }

            var tokens = new Lexer(source).Lex().ToList();
            var defined = new HashSet<string>();
            var referenced = new List<string>();
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                var (current, next) = (tokens[i], tokens[i + 1]);
                if (current.Kind == TokenKind.Structure) defined.Add(next.Text);
                else if (current.Kind == TokenKind.Open) referenced.Add(next.Text);
                else if (current.Kind == TokenKind.Identifier && next.Kind == TokenKind.ModuleQualifiedSep) referenced.Add(current.Text);
            }
            foreach (var structure in referenced)
            {
                if (!defined.Contains(structure)) Require(structure);
            }
        }

        private void LoadPreludeFile(string file)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Prelude", file);
            _log?.Invoke($"Loading {path}");
            var typesBefore = Frontend.BaseTypeEnv.Clone();
            var valuesBefore = Evaluator.GlobalEnv.Clone();
            var (_, modules, _, _) = Frontend.Compile(File.ReadAllText(path));
            Evaluator.LoadModules(modules);
            KeepExceptions(modules, typesBefore, valuesBefore);
        }

        /// <summary>
        /// Lets the names of existing exceptions keep their meaning when a prelude datatype has a constructor
        /// with the same name: after loading SymCalc, Div is still the exception. The constructor is Expr.Div.
        /// </summary>
        private void KeepExceptions(ModuleSystem prelude, TypeEnv typesBefore, Env valuesBefore)
        {
            foreach (var (ctor, _) in prelude.Adts.Values.SelectMany(adt => adt.Ctors))
            {
                if (!typesBefore.TryGet(ctor, out var scheme) || !valuesBefore.TryGet(ctor, out var value)) continue;
                var result = scheme.Type is TFun f ? f.To : scheme.Type;
                if (result is not TConst c || c.Name != TConst.Exn.Name) continue;
                Frontend.BaseTypeEnv.Add(ctor, scheme);
                Evaluator.GlobalEnv.Set(ctor, value);
            }
        }
    }
}
