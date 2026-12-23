using AttoML.Core.Lexer;
using System;
using System.IO;
using AttoML.Core;
using AttoML.Core.Parsing;
using AttoML.Core.Types;
using AttoML.Interpreter.Builtins;
using AttoML.Interpreter.Runtime;

namespace AttoML.Interpreter
{
	internal class Program
	{
		static void Main(string[] args)
		{
			bool verbose = false;
			bool forceRepl = false;
			string? path = null;
			for (int i = 0; i < args.Length; i++)
			{
				var a = args[i];
				var aLower = a.ToLowerInvariant();
				if (aLower == "-v" || aLower == "--verbose") 
				{ 
					verbose = true; 
					continue; 
				}
				
				if (aLower == "-r" || aLower == "--repl") 
				{ 
					forceRepl = true; 
					continue; 
				}
				
				if (!a.StartsWith("-")) 
				{ 
					path = a; 
					break; 
				}
			}

			if (forceRepl || path == null)
			{
				RunRepl(verbose);
			}
			else
			{
				var source = File.ReadAllText(path);
				EvaluateSource(source, verbose);
			}
		}

		static void EvaluateSource(string source, bool verbose)
		{
			var frontend = new Frontend();
			var evaluator = new Evaluator();
			LoadBuiltins(evaluator);
			LoadPrelude(frontend, evaluator, verbose);
			LoadReferencedPrelude(source, frontend, evaluator, verbose);
			var (decls, modules, expr, exprType) = frontend.Compile(source);
			if (verbose)
			{
				foreach (var d in decls)
				{
					var dstr = AstPrinter.Print(d);
					Console.WriteLine($"AST decl: {dstr}");
				}
			}
			evaluator.LoadModules(modules);
			evaluator.LoadAdts(modules);
			evaluator.LoadExceptions(modules);
			evaluator.ApplyOpen(decls);
			
			// Handle 'open' declarations by injecting unqualified names into BaseTypeEnv
			foreach (var d in decls)
			{
				if (d is OpenDecl od)
				{
					if (verbose) Console.WriteLine($"[FILE] Processing open {od.Name} - injecting unqualified names into BaseTypeEnv");
					// Find all qualified names starting with "ModuleName."
					var prefix = od.Name + ".";
					var qualifiedNames = frontend.BaseTypeEnv.Names.Where(n => n.StartsWith(prefix)).ToList();
					if (verbose) Console.WriteLine($"[FILE]   Found {qualifiedNames.Count} qualified names for {od.Name}");
					foreach (var qname in qualifiedNames)
					{
						var unqualifiedName = qname.Substring(prefix.Length);
						if (frontend.BaseTypeEnv.TryGet(qname, out var scheme))
						{
							frontend.BaseTypeEnv.Add(unqualifiedName, scheme);
							if (verbose) Console.WriteLine($"[FILE]     Added {unqualifiedName} -> {scheme.Type}");
						}
					}
				}
			}

			EvaluateAndPrint(frontend, evaluator, modules, decls, expr, exprType, verbose);
		}

		// Evaluates top-level declarations and expressions in source order, printing each result
		static void EvaluateAndPrint(Frontend frontend, Evaluator evaluator, AttoML.Core.Modules.ModuleSystem modules, List<ModuleDecl> decls, Expr? expr, AttoML.Core.Types.Type? exprType, bool verbose)
		{
			var types = frontend.InferTopVals(modules, decls);
			Value? last = null;
			foreach (var ((name, type), value) in types.Zip(evaluator.EvalTopLevel(decls)))
			{
				Print(name, type, value);
				last = value;
			}
			if (expr != null)
			{
				if (verbose) Console.WriteLine($"AST: {AstPrinter.Print(expr)}");
				last = evaluator.Eval(expr, evaluator.GlobalEnv);
				Print("it", exprType!, last);
				frontend.BaseTypeEnv.Add("it", AttoML.Core.Types.Scheme.Close(exprType!));
			}
			else if (last != null)
			{
				// After a val declaration, 'it' is its value
				Print("it", types[^1].Type, last);
			}
			if (last != null) evaluator.GlobalEnv.Set("it", last);

			static void Print(string name, AttoML.Core.Types.Type type, Value value) =>
				Console.WriteLine($"val {name} : {TypePrinter.Print(type)} = {value}");
		}

		static void RunRepl(bool verbose)
		{
			Console.WriteLine("AttoML REPL. Enter expressions or module definitions. Ctrl+C to exit.");
			var frontend = new Frontend();
			var evaluator = new Evaluator();
			LoadBuiltins(evaluator);
			LoadPrelude(frontend, evaluator, verbose);

			while (true)
			{
				Console.Write(">> ");
				string? line = Console.ReadLine();
				if (line == null) break;
				if (string.IsNullOrWhiteSpace(line)) continue;
				
				string source = line;
				// ';;' submits the line as it is
				if (!source.Contains(";;"))
				{
					// Enter continuation mode only if delimiters are unbalanced or the line ends with '\\'
					bool NeedsMore(string s)
					{
						int par = 0, br = 0, brk = 0;
						foreach (var ch in s)
						{
							if (ch == '(') par++; else if (ch == ')') par--;
							else if (ch == '{') br++; else if (ch == '}') br--;
							else if (ch == '[') brk++; else if (ch == ']') brk--;
						}
						if (par != 0 || br != 0 || brk != 0) return true;
						return s.TrimEnd().EndsWith("\\");
					}
					if (NeedsMore(source))
					{
						var buffer = new System.Text.StringBuilder();
						buffer.AppendLine(source);
						while (true)
						{
							Console.Write(".. ");
							var next = Console.ReadLine();
							if (next == null) break;
							if (next.Trim() == ";;") { break; }
							buffer.AppendLine(next);
							if (!NeedsMore(buffer.ToString())) break;
						}
						source = buffer.ToString();
					}
				}
				try
				{
					if (verbose) Console.WriteLine($"[REPL] Compiling: {source}");
					LoadReferencedPrelude(source, frontend, evaluator, verbose);
					var (decls, modules, expr, exprType) = frontend.Compile(source);
					if (verbose)
					{
						Console.WriteLine($"[REPL] Compiled. Decls: {decls.Count}, Expr: {expr != null}");
						foreach (var d in decls)
						{
							var dstr = AstPrinter.Print(d);
							Console.WriteLine($"[REPL]   AST decl: {dstr}");
							if (d is OpenDecl od)
							{
								Console.WriteLine($"[REPL]   Opening module: {od.Name}");
								Console.WriteLine($"[REPL]   Available in evaluator.Modules: {string.Join(", ", evaluator.Modules.Keys)}");
							}
						}
					}
					evaluator.LoadModules(modules);
					evaluator.LoadAdts(modules);
					evaluator.LoadExceptions(modules);
					evaluator.ApplyOpen(decls);
					
					// Handle 'open' declarations by injecting unqualified names into BaseTypeEnv
					foreach (var d in decls)
					{
						if (d is OpenDecl od)
						{
							if (verbose) Console.WriteLine($"[REPL] Processing open {od.Name} - injecting unqualified names into BaseTypeEnv");
							// Find all qualified names starting with "ModuleName."
							var prefix = od.Name + ".";
							var qualifiedNames = frontend.BaseTypeEnv.Names.Where(n => n.StartsWith(prefix)).ToList();
							if (verbose) Console.WriteLine($"[REPL]   Found {qualifiedNames.Count} qualified names for {od.Name}");
							foreach (var qname in qualifiedNames)
							{
								var unqualifiedName = qname.Substring(prefix.Length);
								if (frontend.BaseTypeEnv.TryGet(qname, out var scheme))
								{
									frontend.BaseTypeEnv.Add(unqualifiedName, scheme);
									if (verbose) Console.WriteLine($"[REPL]     Added {unqualifiedName} -> {scheme.Type}");
								}
							}
						}
					}

					if (verbose && decls.Any(d => d is OpenDecl))
					{
						Console.WriteLine($"[REPL] After processing open declarations, checking for unqualified names:");
						if (frontend.BaseTypeEnv.TryGet("testAdd", out var testAddScheme))
						{
							Console.WriteLine($"[REPL]   testAdd found: {testAddScheme.Type}");
						}
						else
						{
							Console.WriteLine($"[REPL]   testAdd NOT found!");
						}
					}
					
					EvaluateAndPrint(frontend, evaluator, modules, decls, expr, exprType, verbose);
				}
				catch (Exception ex)
				{
					Console.WriteLine($"error: {ex.Message}");
					if (verbose)
					{
						Console.WriteLine($"[REPL] Exception stack trace:");
						Console.WriteLine(ex.StackTrace);
					}
				}
			}
		}

		static void LoadBuiltins(Evaluator evaluator)
		{
			var baseMod = BaseModule.Build();
			evaluator.Modules["Base"] = baseMod;
			foreach (var kv in baseMod.Members)
			{
				evaluator.GlobalEnv.Set($"Base.{kv.Key}", kv.Value);
			}
			var mathMod = MathModule.Build();
			evaluator.Modules["Math"] = mathMod;
			foreach (var kv in mathMod.Members)
			{
				evaluator.GlobalEnv.Set($"Math.{kv.Key}", kv.Value);
			}
			var listMod = ListModule.Build();
			evaluator.Modules["List"] = listMod;
			foreach (var kv in listMod.Members)
			{
				evaluator.GlobalEnv.Set($"List.{kv.Key}", kv.Value);
			}
			var stringMod = StringModule.Build();
			evaluator.Modules["String"] = stringMod;
			foreach (var kv in stringMod.Members)
			{
				evaluator.GlobalEnv.Set($"String.{kv.Key}", kv.Value);
			}
			var intInfMod = IntInfModule.Build();
			evaluator.Modules["IntInf"] = intInfMod;
			foreach (var kv in intInfMod.Members)
			{
				evaluator.GlobalEnv.Set($"IntInf.{kv.Key}", kv.Value);
			}
			var tupleMod = TupleModule.Build();
			evaluator.Modules["Tuple"] = tupleMod;
			foreach (var kv in tupleMod.Members)
			{
				evaluator.GlobalEnv.Set($"Tuple.{kv.Key}", kv.Value);
			}
			var setMod = SetModule.Build();
			evaluator.Modules["Set"] = setMod;
			foreach (var kv in setMod.Members)
			{
				evaluator.GlobalEnv.Set($"Set.{kv.Key}", kv.Value);
			}
			// MapImplementation module (low-level, internal)
			// The high-level Map wrapper is loaded from Prelude/Map.atto
			var mapImplMod = MapImplementationModule.Build();
			evaluator.Modules["MapImplementation"] = mapImplMod;
			foreach (var kv in mapImplMod.Members)
			{
				evaluator.GlobalEnv.Set($"MapImplementation.{kv.Key}", kv.Value);
			}
			// TextIOImplementation module (low-level, internal)
			// The high-level TextIO wrapper is loaded from Prelude/TextIO.atto
			var textIOImplMod = TextIOImplementationModule.Build();
			evaluator.Modules["TextIOImplementation"] = textIOImplMod;
			foreach (var kv in textIOImplMod.Members)
			{
				evaluator.GlobalEnv.Set($"TextIOImplementation.{kv.Key}", kv.Value);
			}
			// HTTP module
			var httpMod = HttpModule.Build();
			evaluator.Modules["Http"] = httpMod;
			foreach (var kv in httpMod.Members)
			{
				evaluator.GlobalEnv.Set($"Http.{kv.Key}", kv.Value);
			}
			// Also open Base by default for convenience
			foreach (var kv in baseMod.Members)
			{
				evaluator.GlobalEnv.Set(kv.Key, kv.Value);
			}
			// Optionally open List by default
			foreach (var kv in listMod.Members)
			{
				evaluator.GlobalEnv.Set(kv.Key, kv.Value);
			}
			// Do not open String by default; prefer qualified usage

			// Built-in exception constructor: Fail : string -> exn
			evaluator.GlobalEnv.Set("Fail", new ClosureVal(arg => new AdtVal("Fail", arg)));
			// Built-in exception constructors: Div, Domain
			evaluator.GlobalEnv.Set("Div", new AdtVal("Div", null));
			evaluator.GlobalEnv.Set("Domain", new AdtVal("Domain", null));
		}

		static void LoadPrelude(Frontend frontend, Evaluator evaluator, bool verbose)
		{
			LoadPreludeFile("Option.atto", frontend, evaluator, verbose);
			LoadPreludeFile("Result.atto", frontend, evaluator, verbose);
			LoadPreludeFile("TextIO.atto", frontend, evaluator, verbose);
			LoadPreludeFile("Map.atto", frontend, evaluator, verbose);
		}

		// Prelude files that are only loaded when a program mentions one of their structures, which
		// keeps startup fast and their constructor names (Var, Add, C, ...) out of other programs.
		static readonly (string File, string[] Structures, string[] Requires)[] OptionalPrelude =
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

		/// <summary>
		/// Loads the optional prelude modules that the source refers to, as "open M" or "M.name".
		/// A structure of the same name defined by the user takes priority.
		/// </summary>
		static void LoadReferencedPrelude(string source, Frontend frontend, Evaluator evaluator, bool verbose)
		{
			void Require(string structure)
			{
				if (evaluator.Modules.ContainsKey(structure)) return;
				foreach (var (file, structures, requires) in OptionalPrelude)
				{
					if (!structures.Contains(structure)) continue;
					foreach (var dependency in requires) Require(dependency);
					LoadPreludeFile(file, frontend, evaluator, verbose);
				}
			}

			var tokens = new AttoML.Core.Lexer.Lexer(source).Lex().ToList();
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

		/// <summary>
		/// Lets the names of existing exceptions keep their meaning when a prelude datatype has a constructor
		/// with the same name: after loading SymCalc, Div is still the exception. The constructor is Expr.Div.
		/// </summary>
		static void KeepExceptions(AttoML.Core.Modules.ModuleSystem prelude, TypeEnv typesBefore, Env valuesBefore, Frontend frontend, Evaluator evaluator)
		{
			foreach (var (ctor, _) in prelude.Adts.Values.SelectMany(adt => adt.Ctors))
			{
				if (!typesBefore.TryGet(ctor, out var scheme) || !valuesBefore.TryGet(ctor, out var value)) continue;
				var result = scheme.Type is TFun f ? f.To : scheme.Type;
				if (result is not TConst c || c.Name != TConst.Exn.Name) continue;
				frontend.BaseTypeEnv.Add(ctor, scheme);
				evaluator.GlobalEnv.Set(ctor, value);
			}
		}

		static void LoadPreludeFile(string filename, Frontend frontend, Evaluator evaluator, bool verbose)
		{
			var abs = Path.Combine(AppContext.BaseDirectory, "Prelude", filename);
			string src;
			if (File.Exists(abs))
			{
				if (verbose) Console.WriteLine($"[PRELUDE] Found {filename} at: {abs}");
				src = File.ReadAllText(abs);
			}
			else
			{
				var repoRel = Path.Combine(Directory.GetCurrentDirectory(), "src", "AttoML.Interpreter", "Prelude", filename);
				if (File.Exists(repoRel))
				{
					if (verbose) Console.WriteLine($"[PRELUDE] Found {filename} at: {repoRel}");
					src = File.ReadAllText(repoRel);
				}
				else
				{
					if (verbose) Console.WriteLine($"[PRELUDE] WARNING: Could not find {filename}");
					if (verbose) Console.WriteLine($"[PRELUDE]   Tried: {abs}");
					if (verbose) Console.WriteLine($"[PRELUDE]   Tried: {repoRel}");
					src = "";
				}
			}
			if (!string.IsNullOrWhiteSpace(src))
			{
				if (verbose) Console.WriteLine($"[PRELUDE] Loading {filename}... (size: {src.Length} bytes)");
				var typesBefore = frontend.BaseTypeEnv.Clone();
				var valuesBefore = evaluator.GlobalEnv.Clone();
				var (pDecls, pModules, _, _) = frontend.Compile(src);
				if (verbose) Console.WriteLine($"[PRELUDE]   Compiled: {pModules.Structures.Count} structures, {pModules.Adts.Count} ADTs");
				
				evaluator.LoadAdts(pModules);
				if (verbose) Console.WriteLine($"[PRELUDE]   Loaded ADTs");
				
				evaluator.LoadModules(pModules);
				KeepExceptions(pModules, typesBefore, valuesBefore, frontend, evaluator);
				if (verbose) Console.WriteLine($"[PRELUDE]   Loaded modules into evaluator. Modules in evaluator.Modules: {string.Join(", ", evaluator.Modules.Keys)}");

				if (verbose) Console.WriteLine($"[PRELUDE]   Completed loading {filename}");
			}
			else
			{
				if (verbose) Console.WriteLine($"[PRELUDE] Skipping {filename} - file is empty or not found");
			}
		}
	}
}
