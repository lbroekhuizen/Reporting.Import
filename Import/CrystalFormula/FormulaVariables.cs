using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DevExpress.XtraReports.Design.Import.CrystalFormula {
    // Rewrites bounded, definitely initialized string or numeric assignments to a pure expression.
    static class FormulaVariables {
        const int MaxTokens = 4096;
        const int MaxExpressionLength = 64000;
        const int MaxDepth = 64;

        sealed class Part {
            public int Kind;
            public string Text;
        }

        sealed class Statement {
            public string Name;
            public string VariableType;
            public bool IsDeclaration;
            public List<Part> Expression;
            public List<Part> Condition;
            public Statement Yes;
            public Statement No;
            public List<Statement> Block;
        }

        sealed class Rewriter {
            readonly List<Part> parts;
            readonly HashSet<string> sharedNumberVars;
            readonly Dictionary<string, string> declaredNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int position;
            int expansionBudget = MaxExpressionLength * 16;
            bool assigned;

            public Rewriter(List<Part> parts, ICollection<string> sharedNumberVars) {
                this.parts = parts;
                this.sharedNumberVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(sharedNumberVars != null) {
                    foreach(string name in sharedNumberVars) {
                        if(!string.IsNullOrEmpty(name))
                            this.sharedNumberVars.Add(name);
                    }
                }
            }

            bool IsSharedNumberVar(string name) {
                return sharedNumberVars.Contains(name);
            }

            bool Is(int kind) {
                return position < parts.Count && parts[position].Kind == kind;
            }

            bool IsIdentifier(string name) {
                return Is(Token.IDENTIFIER) && string.Equals(parts[position].Text, name, StringComparison.OrdinalIgnoreCase);
            }

            bool IsBoundary() {
                return position == parts.Count || Is(';') || Is(')') || Is(Token.ELSE);
            }

            public string Rewrite() {
                List<Statement> block = ReadBlock(0);
                if(block == null || position != parts.Count)
                    return null;
                CollectDeclarations(block);
                var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool complete;
                string result = CompileBlock(block, variables, 0, out complete);
                return assigned && complete ? result : null;
            }

            List<Statement> ReadBlock(int depth) {
                if(depth > MaxDepth)
                    return null;
                var block = new List<Statement>();
                while(position < parts.Count && !Is(')')) {
                    Statement statement = ReadStatement(depth + 1);
                    if(statement == null)
                        return null;
                    block.Add(statement);
                    if(!Is(';'))
                        break;
                    position++;
                }
                return block.Count > 0 ? block : null;
            }

            Statement ReadStatement(int depth) {
                if(depth > MaxDepth)
                    return null;
                int start = position;
                bool explicitlyLocal = false;
                if(Is('(')) {
                    position++;
                    List<Statement> block = ReadBlock(depth + 1);
                    if(block != null && Is(')')) {
                        position++;
                        if(IsBoundary())
                            return new Statement { Block = block };
                    }
                    position = start;
                }
                if(Is(Token.IF)) {
                    position++;
                    List<Part> condition = ReadExpression(true);
                    if(condition == null || !Is(Token.THEN))
                        return null;
                    position++;
                    Statement yes = ReadStatement(depth + 1);
                    if(yes == null)
                        return null;
                    Statement no = null;
                    if(Is(Token.ELSE)) {
                        position++;
                        no = ReadStatement(depth + 1);
                        if(no == null)
                            return null;
                    }
                    return new Statement { Condition = condition, Yes = yes, No = no };
                }
                bool declaration = false;
                if(IsIdentifier("Local")) {
                    explicitlyLocal = true;
                    position++;
                    if(!IsIdentifier("StringVar") && !IsIdentifier("NumberVar"))
                        return null;
                }
                string variableType = null;
                if(IsIdentifier("StringVar") || IsIdentifier("NumberVar")) {
                    variableType = parts[position].Text;
                    declaration = true;
                    position++;
                }
                if(declaration || (Is(Token.IDENTIFIER) && position + 1 < parts.Count &&
                    parts[position + 1].Kind == FormulaLexer.AssignmentToken)) {
                    if(!Is(Token.IDENTIFIER))
                        return null;
                    string name = parts[position++].Text;
                    if(!Is(FormulaLexer.AssignmentToken))
                        return null;
                    position++;
                    if(string.Equals(variableType, "NumberVar", StringComparison.OrdinalIgnoreCase) &&
                        !explicitlyLocal && IsSharedNumberVar(name))
                        return null;
                    List<Part> expression = ReadExpression(false);
                    return expression == null ? null : new Statement { Name = name, VariableType = variableType, Expression = expression, IsDeclaration = declaration };
                }
                List<Part> value = ReadExpression(false);
                return value == null ? null : new Statement { Expression = value };
            }

            List<Part> ReadExpression(bool untilThen) {
                int start = position;
                int parentheses = 0;
                int conditionals = 0;
                while(position < parts.Count) {
                    int kind = parts[position].Kind;
                    if(parentheses == 0) {
                        if(kind == ';' || kind == ')' || (untilThen && kind == Token.THEN) ||
                            (kind == Token.ELSE && conditionals == 0))
                            break;
                        if(kind == Token.IF)
                            conditionals++;
                        if(kind == Token.ELSE)
                            conditionals--;
                    }
                    if(kind == '(') parentheses++;
                    if(kind == ')') parentheses--;
                    if(kind == FormulaLexer.AssignmentToken || parentheses > MaxDepth)
                        return null;
                    position++;
                }
                return position > start && parentheses == 0 ? parts.GetRange(start, position - start) : null;
            }

            void CollectDeclarations(List<Statement> block) {
                foreach(Statement statement in block) {
                    if(statement.IsDeclaration) {
                        string existingType;
                        if(!declaredNames.TryGetValue(statement.Name, out existingType))
                            declaredNames.Add(statement.Name, statement.VariableType);
                        else if(!string.Equals(existingType, statement.VariableType, StringComparison.OrdinalIgnoreCase))
                            declaredNames[statement.Name] = null;
                    }
                    if(statement.Block != null)
                        CollectDeclarations(statement.Block);
                    if(statement.Yes != null)
                        CollectDeclarations(new List<Statement> { statement.Yes });
                    if(statement.No != null)
                        CollectDeclarations(new List<Statement> { statement.No });
                }
            }

            string CompileBlock(List<Statement> block, Dictionary<string, string> variables, int depth, out bool complete) {
                complete = false;
                string result = null;
                for(int i = 0; i < block.Count; i++) {
                    bool changed;
                    result = Compile(block[i], variables, depth + 1, out changed, out complete);
                    if(result == null || (i < block.Count - 1 && (!changed || !CanDiscard(block[i]))))
                        return null;
                }
                return result;
            }

            string Compile(Statement statement, Dictionary<string, string> variables, int depth, out bool changed, out bool complete) {
                changed = false;
                complete = true;
                if(depth > MaxDepth)
                    return null;
                if(statement.Block != null) {
                    string blockResult = CompileBlock(statement.Block, variables, depth + 1, out complete);
                    changed = HasAssignments(statement);
                    return blockResult;
                }
                if(statement.Condition != null) {
                    string condition = Expand(statement.Condition, variables);
                    if(condition == null)
                        return null;
                    var yesVariables = new Dictionary<string, string>(variables, StringComparer.OrdinalIgnoreCase);
                    var noVariables = new Dictionary<string, string>(variables, StringComparer.OrdinalIgnoreCase);
                    bool yesChanged, noChanged = false, yesComplete, noComplete = false;
                    string yes = Compile(statement.Yes, yesVariables, depth + 1, out yesChanged, out yesComplete);
                    string no = statement.No == null ? null : Compile(statement.No, noVariables, depth + 1, out noChanged, out noComplete);
                    if(yes == null || (statement.No != null && no == null))
                        return null;
                    var names = new HashSet<string>(yesVariables.Keys, StringComparer.OrdinalIgnoreCase);
                    names.UnionWith(noVariables.Keys);
                    foreach(string name in names) {
                        string yesValue, noValue;
                        if(!yesVariables.TryGetValue(name, out yesValue) || !noVariables.TryGetValue(name, out noValue))
                            return null;
                        string merged = yesValue == noValue ? yesValue : Conditional(condition, yesValue, noValue);
                        if(merged == null)
                            return null;
                        variables[name] = merged;
                    }
                    changed = yesChanged || noChanged;
                    complete = yesComplete && noComplete;
                    return Conditional(condition, yes, no);
                }
                if(statement.Name != null) {
                    bool exists = variables.ContainsKey(statement.Name);
                    if(exists == statement.IsDeclaration)
                        return null;
                    if(statement.IsDeclaration && !string.Equals(declaredNames[statement.Name], statement.VariableType, StringComparison.OrdinalIgnoreCase))
                        return null;
                    string value = Expand(statement.Expression, variables);
                    if(value == null)
                        return null;
                    variables[statement.Name] = value;
                    assigned = changed = true;
                    return value;
                }
                return Expand(statement.Expression, variables);
            }

            static bool HasAssignments(Statement statement) {
                if(statement.Name != null)
                    return true;
                if(statement.Yes != null && HasAssignments(statement.Yes))
                    return true;
                if(statement.No != null && HasAssignments(statement.No))
                    return true;
                return statement.Block != null && statement.Block.Exists(HasAssignments);
            }

            static bool CanDiscard(Statement statement) {
                if(statement.Name != null)
                    return true;
                if(statement.Block != null)
                    return statement.Block.TrueForAll(CanDiscard);
                return statement.Yes != null && CanDiscard(statement.Yes) && (statement.No == null || CanDiscard(statement.No));
            }

            string Conditional(string condition, string yes, string no) {
                return Limit("(if (" + condition + ") then (" + yes + ")" + (no == null ? "" : " else (" + no + ")") + ")");
            }

            string Limit(string expression) {
                expansionBudget -= expression.Length;
                return expression.Length <= MaxExpressionLength && expansionBudget >= 0 ? expression : null;
            }

            string Expand(List<Part> expression, Dictionary<string, string> variables) {
                var result = new StringBuilder();
                for(int i = 0; i < expression.Count; i++) {
                    Part part = expression[i];
                    string value;
                    if(part.Kind == Token.IDENTIFIER && (i + 1 == expression.Count || expression[i + 1].Kind != '(') &&
                        declaredNames.ContainsKey(part.Text)) {
                        if(!variables.TryGetValue(part.Text, out value))
                            return null;
                        result.Append('(').Append(value).Append(')');
                    } else
                        result.Append(part.Text);
                    result.Append(' ');
                    if(result.Length > MaxExpressionLength)
                        return null;
                }
                string expanded = Limit(result.ToString());
                if(expanded == null)
                    return null;
                bool unsupported = false;
                FormulaParser.Parse(new FormulaLexer(new StringReader(expanded)), false, name => unsupported = true);
                return unsupported ? null : expanded;
            }
        }

        internal static string Rewrite(string text) {
            return Rewrite(text, null);
        }

        internal static string Rewrite(string text, ICollection<string> sharedNumberVars) {
            if(string.IsNullOrEmpty(text) || text.Length > MaxExpressionLength)
                return null;
            try {
                var parts = new List<Part>();
                var lexer = new FormulaLexer(new StringReader(text), true);
                int parentheses = 0;
                while(lexer.Advance()) {
                    if(parts.Count >= MaxTokens)
                        return null;
                    if(lexer.CurrentToken == '(' && ++parentheses > MaxDepth)
                        return null;
                    if(lexer.CurrentToken == ')' && --parentheses < 0)
                        return null;
                    parts.Add(new Part {
                        Kind = lexer.CurrentToken,
                        Text = text.Substring(lexer.CurrentTokenPosition, lexer.Position - lexer.CurrentTokenPosition)
                    });
                }
                if(parentheses != 0)
                    return null;
                return new Rewriter(parts, sharedNumberVars).Rewrite();
            } catch(FormulaParserException) {
                return null;
            } catch(ArgumentException) {
                return null;
            } catch(OverflowException) {
                return null;
            }
        }

        internal static List<string> GetNumberVarNames(string text) {
            var names = new List<string>();
            if(string.IsNullOrEmpty(text))
                return names;
            try {
                var lexer = new FormulaLexer(new StringReader(text), true);
                string previous = null;
                bool pendingNumberVar = false;
                while(lexer.Advance()) {
                    if(pendingNumberVar) {
                        string name = lexer.CurrentValue as string;
                        if(lexer.CurrentToken == Token.IDENTIFIER && !string.IsNullOrEmpty(name))
                            names.Add(name);
                        pendingNumberVar = false;
                    }
                    if(lexer.CurrentToken == Token.IDENTIFIER) {
                        string ident = lexer.CurrentValue as string;
                        if(string.Equals(ident, "NumberVar", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(previous, "Local", StringComparison.OrdinalIgnoreCase))
                            pendingNumberVar = true;
                        previous = ident;
                    } else
                        previous = null;
                }
            } catch(FormulaParserException) {
            } catch(ArgumentException) {
            } catch(OverflowException) {
            }
            return names;
        }

        internal static List<string> GetSharedNumberVarNames(IEnumerable<Tuple<string, string>> formulas) {
            var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(formulas != null) {
                foreach(Tuple<string, string> formula in formulas) {
                    if(formula == null)
                        continue;
                    foreach(string name in GetNumberVarNames(formula.Item2)) {
                        string owner;
                        if(!owners.TryGetValue(name, out owner))
                            owners.Add(name, formula.Item1);
                        else if(!string.Equals(owner, formula.Item1, StringComparison.OrdinalIgnoreCase))
                            shared.Add(name);
                    }
                }
            }
            return new List<string>(shared);
        }

        internal static bool HasSharedNumberVar(string text, ICollection<string> sharedNumberVars) {
            if(string.IsNullOrEmpty(text) || sharedNumberVars == null || sharedNumberVars.Count == 0)
                return false;
            foreach(string name in GetNumberVarNames(text)) {
                if(sharedNumberVars.Contains(name))
                    return true;
            }
            return false;
        }

        internal static List<string> GetColumns(string expression) {
            try {
                var columns = new List<string>();
                var lexer = new FormulaLexer(new StringReader(expression));
                while(lexer.Advance()) {
                    if(lexer.CurrentToken == Token.COLUMN)
                        columns.Add((string)lexer.CurrentValue);
                }
                return columns;
            } catch(FormulaParserException) {
                return null;
            } catch(ArgumentException) {
                return null;
            } catch(OverflowException) {
                return null;
            }
        }
    }
}
