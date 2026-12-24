using System.Globalization;
using System.Numerics;
using System.Text;

namespace AttoML.Core.Parsing
{
    public static class AstPrinter
    {
        public static string Print(Expr expr)
        {
            var sb = new StringBuilder();
            PrintExpr(sb, expr);
            return sb.ToString();
        }

        public static string Print(ModuleDecl decl)
        {
            var sb = new StringBuilder();
            PrintDecl(sb, decl);
            return sb.ToString();
        }

        public static string Print(Pattern pattern)
        {
            var sb = new StringBuilder();
            PrintPattern(sb, pattern);
            return sb.ToString();
        }

        private static string Text(string value) =>
            "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"";

        private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Text(BigInteger value) => value.ToString(CultureInfo.InvariantCulture) + "I";

        private static string Text(double value)
        {
            var text = value.ToString("R", CultureInfo.InvariantCulture);
            return text.Contains('.') || text.Contains('E') ? text : text + ".0"; // still a float when read again
        }

        private static void PrintSeparated<T>(StringBuilder sb, IReadOnlyList<T> items, string separator, Action<T> print)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(separator);
                print(items[i]);
            }
        }

        // Prints an expression in a place where only some forms can go without parentheses
        private static void PrintOperand(StringBuilder sb, Expr expr, bool allowApp)
        {
            var simple = expr switch
            {
                IntLit i => i.Value >= 0,
                FloatLit f => !double.IsNegative(f.Value),
                IntInfLit i => i.Value.Sign >= 0,
                StringLit or BoolLit or UnitLit or Var or Qualify or RecordAccess or Tuple or ListLit or RecordLit => true,
                App => allowApp,
                _ => false
            };
            if (!simple) sb.Append('(');
            PrintExpr(sb, expr);
            if (!simple) sb.Append(')');
        }

        private static void PrintCases(StringBuilder sb, List<(Pattern Pat, Expr? Guard, Expr Expr)> cases)
        {
            PrintSeparated(sb, cases, " | ", c =>
            {
                PrintPattern(sb, c.Pat);
                if (c.Guard != null)
                {
                    sb.Append(" when ");
                    PrintOperand(sb, c.Guard, allowApp: true);
                }
                sb.Append(" -> ");
                PrintOperand(sb, c.Expr, allowApp: true); // a 'handle' here would take the cases that follow
            });
        }

        private static void PrintExpr(StringBuilder sb, Expr expr)
        {
            switch (expr)
            {
                case IntLit i: sb.Append(Text(i.Value)); break;
                case FloatLit f: sb.Append(Text(f.Value)); break;
                case IntInfLit i: sb.Append(Text(i.Value)); break;
                case StringLit s: sb.Append(Text(s.Value)); break;
                case BoolLit b: sb.Append(b.Value ? "true" : "false"); break;
                case UnitLit: sb.Append("()"); break;
                case Var v: sb.Append(v.Name); break;
                case Qualify q: sb.Append(q.FullName); break;
                case Fun fun:
                    sb.Append("fun ").Append(fun.Param).Append(" -> ");
                    PrintExpr(sb, fun.Body);
                    break;
                case App app:
                    PrintOperand(sb, app.Func, allowApp: true);
                    sb.Append(' ');
                    PrintOperand(sb, app.Arg, allowApp: false);
                    break;
                case Let let:
                    sb.Append("let ").Append(let.Name);
                    PrintAnnotation(sb, let.TypeAnn);
                    sb.Append(" = ");
                    PrintExpr(sb, let.Expr);
                    sb.Append(" in ");
                    PrintExpr(sb, let.Body);
                    break;
                case LetRec lr:
                    sb.Append("let rec ").Append(lr.Name).Append(' ').Append(lr.Param);
                    PrintAnnotation(sb, lr.TypeAnn);
                    sb.Append(" = ");
                    PrintExpr(sb, lr.FuncBody);
                    sb.Append(" in ");
                    PrintExpr(sb, lr.InBody);
                    break;
                case IfThenElse ite:
                    sb.Append("if "); PrintExpr(sb, ite.Cond);
                    sb.Append(" then "); PrintExpr(sb, ite.Then);
                    sb.Append(" else "); PrintExpr(sb, ite.Else);
                    break;
                case Tuple tup:
                    sb.Append('(');
                    PrintSeparated(sb, tup.Items, ", ", e => PrintExpr(sb, e));
                    sb.Append(')');
                    break;
                case ListLit ll:
                    sb.Append('[');
                    PrintSeparated(sb, ll.Items, ", ", e => PrintExpr(sb, e));
                    sb.Append(']');
                    break;
                case RecordLit rl:
                    sb.Append('{');
                    PrintSeparated(sb, rl.Fields, ", ", f =>
                    {
                        sb.Append(f.Name).Append(" = ");
                        PrintExpr(sb, f.Expr);
                    });
                    sb.Append('}');
                    break;
                case RecordAccess ra:
                    PrintOperand(sb, ra.Record, allowApp: false);
                    sb.Append('.').Append(ra.Field);
                    break;
                case Match m:
                    sb.Append("match ");
                    PrintExpr(sb, m.Scrutinee);
                    sb.Append(" with ");
                    PrintCases(sb, m.Cases);
                    sb.Append(" end");
                    break;
                case Raise r:
                    sb.Append("raise ");
                    PrintExpr(sb, r.Expr);
                    break;
                case Handle h:
                    PrintOperand(sb, h.Expr, allowApp: true);
                    sb.Append(" handle ");
                    PrintCases(sb, h.Cases);
                    break;
                default:
                    throw new NotSupportedException($"Cannot print {expr.GetType().Name}");
            }
        }

        private static void PrintAnnotation(StringBuilder sb, TypeExpr? type)
        {
            if (type == null) return;
            sb.Append(" : ");
            PrintTypeExpr(sb, type);
        }

        // A pattern in a place where 'x :: xs' needs parentheses
        private static void PrintPatternInCons(StringBuilder sb, Pattern pat)
        {
            if (pat is PListCons) sb.Append('(');
            PrintPattern(sb, pat);
            if (pat is PListCons) sb.Append(')');
        }

        private static void PrintPattern(StringBuilder sb, Pattern pat)
        {
            switch (pat)
            {
                case PWildcard: sb.Append('_'); break;
                case PVar pv: sb.Append(pv.Name); break;
                case PInt pi: sb.Append(Text(pi.Value)); break;
                case PFloat pf: sb.Append(Text(pf.Value)); break;
                case PIntInf pii: sb.Append(Text(pii.Value)); break;
                case PString ps: sb.Append(Text(ps.Value)); break;
                case PBool pb: sb.Append(pb.Value ? "true" : "false"); break;
                case PUnit: sb.Append("()"); break;
                case PTuple pt:
                    sb.Append('(');
                    for (int i = 0; i < pt.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        PrintPattern(sb, pt.Items[i]);
                    }
                    sb.Append(')');
                    break;
                case PCtor pc:
                    if (pc.Module != null)
                    {
                        sb.Append(pc.Module).Append('.');
                    }
                    sb.Append(pc.Name);
                    if (pc.Payload != null)
                    {
                        sb.Append(' ');
                        if (pc.Payload is PCtor { Payload: not null })
                        {
                            sb.Append('(');
                            PrintPattern(sb, pc.Payload);
                            sb.Append(')');
                        }
                        else
                        {
                            PrintPatternInCons(sb, pc.Payload);
                        }
                    }
                    break;
                case PList pl:
                    sb.Append('[');
                    for (int i = 0; i < pl.Items.Count; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(", ");
                        }
                        PrintPattern(sb, pl.Items[i]);
                    }
                    sb.Append(']');
                    break;
                case PListCons plc:
                    PrintPatternInCons(sb, plc.Head);
                    sb.Append(" :: ");
                    PrintPattern(sb, plc.Tail);
                    break;
                case PRecord pr:
                    sb.Append('{');
                    for (int i = 0; i < pr.Fields.Count; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(", ");
                        }
                        sb.Append(pr.Fields[i].Name);
                        sb.Append('=');
                        PrintPattern(sb, pr.Fields[i].Pat);
                    }
                    sb.Append('}');
                    break;
            }
        }

        private static void PrintDecl(StringBuilder sb, ModuleDecl decl)
        {
            switch (decl)
            {
                case TypeDecl td:
                    sb.Append("type ");
                    // Print type parameters if present
                    if (td.TypeParams.Count == 1)
                    {
                        sb.Append("'").Append(td.TypeParams[0]).Append(" ");
                    }
                    else if (td.TypeParams.Count > 1)
                    {
                        sb.Append("(");
                        for (int i = 0; i < td.TypeParams.Count; i++)
                        {
                            if (i > 0) sb.Append(", ");
                            sb.Append("'").Append(td.TypeParams[i]);
                        }
                        sb.Append(") ");
                    }
                    sb.Append(td.Name).Append(" = ");
                    for (int i = 0; i < td.Ctors.Count; i++)
                    {
                        if (i > 0) sb.Append(" | ");
                        var c = td.Ctors[i];
                        sb.Append(c.Name);
                        if (c.PayloadType != null)
                        {
                            sb.Append(" of ");
                            PrintTypeExpr(sb, c.PayloadType);
                        }
                    }
                    break;
                case SignatureDecl sd:
                    sb.Append("signature ").Append(sd.Name).Append(" = {");
                    for (int i = 0; i < sd.Vals.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        var v = sd.Vals[i];
                        sb.Append("val ").Append(v.Name);
                        if (v.Type != null)
                        {
                            sb.Append(" : ");
                            PrintTypeExpr(sb, v.Type);
                        }
                    }
                    sb.Append('}');
                    break;
                case StructureDecl st:
                    sb.Append("structure ").Append(st.Name);
                    if (st.SigName != null)
                    {
                        sb.Append(" : ").Append(st.SigName);
                    }
                    sb.Append(" = {");
                    for (int i = 0; i < st.Bindings.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        var b = st.Bindings[i];
                        sb.Append("val ").Append(b.Name);
                        if (b.TypeAnn != null)
                        {
                            sb.Append(" : ");
                            PrintTypeExpr(sb, b.TypeAnn);
                        }
                        sb.Append(" = ");
                        PrintExpr(sb, b.Expr);
                    }
                    sb.Append('}');
                    break;
                case FunGroupDecl group:
                    sb.Append("fun ");
                    PrintSeparated(sb, group.Functions, " and ", b =>
                    {
                        var fun = (Fun)b.Expr;
                        sb.Append(b.Name).Append(' ').Append(fun.Param).Append(" = ");
                        PrintExpr(sb, fun.Body);
                    });
                    break;
                case ExprDecl ed:
                    PrintExpr(sb, ed.Expr);
                    break;
                case ValDecl vd:
                    sb.Append("val ").Append(vd.Name);
                    if (vd.TypeAnn != null)
                    {
                        sb.Append(" : ");
                        PrintTypeExpr(sb, vd.TypeAnn);
                    }
                    sb.Append(" = ");
                    PrintExpr(sb, vd.Expr);
                    break;
                case ExceptionDecl ed:
                    sb.Append("exception ").Append(ed.Name);
                    if (ed.PayloadType != null)
                    {
                        sb.Append(" of ");
                        PrintTypeExpr(sb, ed.PayloadType);
                    }
                    break;
                case OpenDecl od:
                    sb.Append("open ").Append(od.Name);
                    break;
                default:
                    sb.Append("<unknown decl>");
                    break;
            }
        }

        private static void PrintTypeExpr(StringBuilder sb, TypeExpr te)
        {
            switch (te)
            {
                case TypeName tn:
                    sb.Append(tn.Name);
                    break;
                case TypeArrow ta:
                    // Right-associative printing
                    PrintTypeAtom(sb, ta.From);
                    sb.Append(" -> ");
                    PrintTypeExpr(sb, ta.To);
                    break;
                case TypeTuple tt:
                    // Print product as A * B * C for readability
                    for (int i = 0; i < tt.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(" * ");
                        PrintTypeAtom(sb, tt.Items[i]);
                    }
                    break;
            }
        }

        private static void PrintTypeAtom(StringBuilder sb, TypeExpr te)
        {
            switch (te)
            {
                case TypeName tn:
                    sb.Append(tn.Name);
                    break;
                case TypeTuple tt:
                    sb.Append('(');
                    for (int i = 0; i < tt.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        PrintTypeExpr(sb, tt.Items[i]);
                    }
                    sb.Append(')');
                    break;
                default:
                    PrintTypeExpr(sb, te);
                    break;
            }
        }
    }
}