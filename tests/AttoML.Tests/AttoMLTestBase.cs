using System.Collections.Generic;
using AttoML.Core;
using AttoML.Core.Modules;
using AttoML.Core.Parsing;
using AttoML.Interpreter;
using AttoML.Interpreter.Runtime;

namespace AttoML.Tests
{
    public abstract class AttoMLTestBase
    {
        // Uses the same built-ins and prelude as the interpreter itself
        protected (Frontend frontend, Evaluator evaluator, Expr? expr, AttoML.Core.Types.Type? type) CompileAndInitialize(string source)
        {
            var (frontend, evaluator, _, _, expr, type) = CompileAndInitializeFull(source);
            return (frontend, evaluator, expr, type);
        }

        protected (Frontend frontend, Evaluator evaluator, List<ModuleDecl> decls, ModuleSystem mods, Expr? expr, AttoML.Core.Types.Type? type) CompileAndInitializeFull(string source)
        {
            var session = new Session();
            var (decls, mods, expr, type) = session.Frontend.Compile(source);
            session.Evaluator.LoadModules(mods);
            return (session.Frontend, session.Evaluator, decls, mods, expr, type);
        }

        /// <summary>Runs a source text and returns what the interpreter prints for each value.</summary>
        protected static List<string> RunProgram(string source, Session? session = null)
        {
            var results = new List<string>();
            (session ?? new Session()).Run(source, (name, type, value) => results.Add($"val {name} : {AttoML.Core.Types.TypePrinter.Print(type)} = {value}"));
            return results;
        }
    }
}
