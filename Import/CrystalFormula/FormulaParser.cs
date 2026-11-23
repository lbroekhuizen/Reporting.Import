using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DevExpress.Data.Filtering;

namespace DevExpress.XtraReports.Design.Import.CrystalFormula {
    internal enum StringMembershipComparison {
        Unknown,
        CaseSensitive,
        CaseInsensitive
    }

    public partial class FormulaParser {
        public const string NotSupportedStub = "#NOT_SUPPORTED#";
        CriteriaOperator result;
        FormulaCalculationDirective directive;
        List<OperandParameter> resultParameters = new List<OperandParameter>();
        List<OperandProperty> resultFormulae = new List<OperandProperty>();
        bool allowUnrecognizedFunctions;

        public event Action<string> GotUnrecognizedFunctions;
        FormulaParser() { }
        void yyerror(string message) {
            throw new FormulaParserException(message);
        }
        internal static Formula Parse(yyInput lexer, bool allowUnrecognizedFunctions = false, Action<string> gotUnrecognizedFunctions = null) {
            return ParseWithStringMembershipComparison(lexer, StringMembershipComparison.Unknown, allowUnrecognizedFunctions, gotUnrecognizedFunctions);
        }
        internal static Formula ParseWithStringMembershipComparison(yyInput lexer, StringMembershipComparison comparison, bool allowUnrecognizedFunctions = false, Action<string> gotUnrecognizedFunctions = null) {
            FormulaLexer formulaLexer = lexer as FormulaLexer;
            if(formulaLexer != null) {
                string rewritten = RewriteMembershipOperators(formulaLexer.SourceText, comparison);
                if(rewritten != null)
                    lexer = new FormulaLexer(new StringReader(rewritten));
            }
            var parser = new FormulaParser();
            parser.allowUnrecognizedFunctions = allowUnrecognizedFunctions;
            if(gotUnrecognizedFunctions != null)
                parser.GotUnrecognizedFunctions += gotUnrecognizedFunctions;
            parser.yyparse(lexer);
            return new Formula {
                Statement = parser.result,
                Directive = parser.directive,
                Parameters = parser.resultParameters,
                Formulae = parser.resultFormulae,
            };
        }
        static FormulaCalculationDirective GetDirective(object value) {
            return (FormulaCalculationDirective)value;
        }
        OperandParameter GetParameter(object value) {
            string paramName = (string)value;
            Assert(!string.IsNullOrEmpty(paramName));
            foreach(OperandParameter p in resultParameters) {
                if(ReferenceEquals(p, null))
                    continue;
                if(p.ParameterName != paramName)
                    continue;
                resultParameters.Add(p);
                return p;
            }
            OperandParameter param = new OperandParameter(paramName);
            resultParameters.Add(param);
            return param;
        }
        OperandProperty GetFormula(object value) {
            string formulaName = (string)value;
            Assert(!string.IsNullOrEmpty(formulaName));
            foreach(OperandProperty p in resultFormulae) {
                if(ReferenceEquals(p, null))
                    continue;
                if(p.PropertyName != formulaName)
                    continue;
                resultFormulae.Add(p);
                return p;
            }
            OperandProperty prop = new OperandProperty(formulaName);
            resultFormulae.Add(prop);
            return prop;
        }
        CriteriaOperator GetNegativeValue(object source) {
            try {
                if(source is OperandValue) {
                    OperandValue operand = (OperandValue)source;
                    if(operand.Value is Int32) {
                        operand.Value = -(Int32)operand.Value;
                        return operand;
                    } else if(operand.Value is Int64) {
                        operand.Value = -(Int64)operand.Value;
                        return operand;
                    } else if(operand.Value is Double) {
                        operand.Value = -(Double)operand.Value;
                        return operand;
                    } else if(operand.Value is Single) {
                        operand.Value = -(Single)operand.Value;
                        return operand;
                    } else if(operand.Value is Decimal) {
                        operand.Value = -(Decimal)operand.Value;
                        return operand;
                    } else if(operand.Value is Int16) {
                        operand.Value = -(Int16)operand.Value;
                        return operand;
                    } else if(operand.Value is SByte) {
                        operand.Value = -(SByte)operand.Value;
                        return operand;
                    }
                }
            } catch { }
            return new UnaryOperator(UnaryOperatorType.Minus, (CriteriaOperator)source);
        }
        CriteriaOperator GetFunctionOperator(object fnName, object fnParameters) {
            string name = (string)fnName;
            var parameters = (IList<CriteriaOperator>)fnParameters;
            string lcName = name.ToLowerInvariant();
            switch(lcName) {
                case "isnull":
                    Assert(parameters.Count == 1);
                    return new UnaryOperator(UnaryOperatorType.IsNull, parameters[0]);
                case "lowercase":
                case "lcase":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.Lower, parameters);
                case "uppercase":
                case "ucase":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.Upper, parameters);
                case "trim":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.Trim, parameters);
                case "rtrim":
                case "righttrim":
                case "trimright":
                    Assert(parameters.Count == 1);
                    return CreateDirectionalTrim(parameters[0], false);
                case "ltrim":
                case "lefttrim":
                case "trimleft":
                    Assert(parameters.Count == 1);
                    return CreateDirectionalTrim(parameters[0], true);
                case "mid":
                    Assert(parameters.Count == 2 || parameters.Count == 3);
                    return new FunctionOperator(FunctionOperatorType.Substring, parameters);
                case "year":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.GetYear, parameters);
                case "month":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.GetMonth, parameters);
                case "day":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.GetDay, parameters);
                case "date":
                    return CreateDateExpression(parameters);
                case "dateadd":
                    return CreateDateAddExpression(parameters);
                case "space":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.PadLeft, new ConstantValue(""), parameters[0]);
                case "iif":
                    Assert(parameters.Count % 2 == 1 && parameters.Count >= 3);
                    return new FunctionOperator(FunctionOperatorType.Iif, parameters);
                case "__crystalcontains":
                    Assert(parameters.Count == 2);
                    return new FunctionOperator(FunctionOperatorType.Contains, parameters);
                case "totext":
                case "cstr":
                    Assert(parameters.Count >= 1 && parameters.Count <= 4);
                    if(parameters.Count == 1)
                        return new FunctionOperator(FunctionOperatorType.ToStr, parameters[0]);
                    if(parameters.Count == 4) {
                        var decimals = parameters[1] as OperandValue;
                        Assert(!ReferenceEquals(decimals, null) && decimals.Value is int && (int)decimals.Value == 0
                            && IsEmptyString(parameters[2]) && IsEmptyString(parameters[3]));
                    } else
                        Assert(parameters.Count == 2 || IsEmptyString(parameters[2]));
                    return new FunctionOperator("FormatString", new OperandValue(GenerateFormatString(parameters[1])), parameters[0]);
                case "sum":
                    return CreateAggregate(parameters, Aggregate.Sum);
                case "count":
                    return CreateAggregate(parameters, Aggregate.Count);
                case "cdbl":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.ToDouble, parameters);
                case "chrw":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.Char, parameters);
                case "length":
                case "len":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.Len, parameters);
                case "instr":
                    Assert(parameters.Count == 2 || parameters.Count == 3);
                    return new FunctionOperator(FunctionOperatorType.CharIndex, parameters);
                case "left":
                    Assert(parameters.Count == 2);
                    return new FunctionOperator(FunctionOperatorType.Substring, parameters[0], new OperandValue(0), parameters[1]);
                case "right":
                    Assert(parameters.Count == 2);
                    return new FunctionOperator(FunctionOperatorType.Substring, parameters[0], new BinaryOperator(new FunctionOperator(FunctionOperatorType.Len, parameters[0]), parameters[1], BinaryOperatorType.Minus), parameters[1]);
                case "tonumber":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.ToInt, parameters[0]);
                case "replace":
                    Assert(parameters.Count == 3);
                    return new FunctionOperator(FunctionOperatorType.Replace, parameters);
                case "round":
                    Assert(parameters.Count == 1 || parameters.Count == 2);
                    return new FunctionOperator(FunctionOperatorType.Round, parameters);
                case "chr":
                    Assert(parameters.Count == 1);
                    return new FunctionOperator(FunctionOperatorType.Char, parameters);
            }
            GotUnrecognizedFunctions?.Invoke(name);
            if(allowUnrecognizedFunctions)
                return new FunctionOperator(name, parameters);
            return new FunctionOperator(FunctionOperatorType.Iif, new OperandValue(true), new OperandValue(NotSupportedStub), new OperandValue(new FunctionOperator(name, parameters).ToString()));
        }
        static bool IsEmptyString(CriteriaOperator value) {
            var operand = value as OperandValue;
            return !ReferenceEquals(operand, null) && operand.Value is string && (string)operand.Value == string.Empty;
        }
        static CriteriaOperator CreateDirectionalTrim(CriteriaOperator value, bool trimLeft) {
            // A non-space marker protects the side Crystal must leave unchanged.
            var marked = trimLeft ? new BinaryOperator(value, new ConstantValue("x"), BinaryOperatorType.Plus)
                : new BinaryOperator(new ConstantValue("x"), value, BinaryOperatorType.Plus);
            var trimmed = new FunctionOperator(FunctionOperatorType.Trim, marked);
            CriteriaOperator result = trimLeft
                ? new FunctionOperator(FunctionOperatorType.Substring, trimmed, new ConstantValue(0),
                    new BinaryOperator(new FunctionOperator(FunctionOperatorType.Len, trimmed), new ConstantValue(1), BinaryOperatorType.Minus))
                : new FunctionOperator(FunctionOperatorType.Substring, trimmed, new ConstantValue(1));
            return new FunctionOperator(FunctionOperatorType.Iif, new UnaryOperator(UnaryOperatorType.IsNull, value),
                new ConstantValue(null), result);
        }
        CriteriaOperator GetSpecialField(object fieldName) {
            string fieldNameString = (string)fieldName;
            if(string.Equals(fieldNameString, "CurrentDate", StringComparison.OrdinalIgnoreCase))
                return new FunctionOperator(FunctionOperatorType.Today);
            throw new FormulaParserException($"Special Field '{fieldName}' is not supported.");
        }
        static string GenerateFormatString(CriteriaOperator criteriaOperator) {
            var operandValue = criteriaOperator as OperandValue;
            object value = !ReferenceEquals(operandValue, null) ? operandValue.Value : null;
            if(value is string)
                return "{0:" + value + "}";
            if(value is int) {
                int afterDot = (int)value;
                return afterDot == 0
                    ? "{0:0}"
                    : "{0:0." + new string('0', afterDot) + "}";
            }
            return "{0}";
        }
        CriteriaOperator CreateDateExpression(IList<CriteriaOperator> parameters) {
            Assert(parameters.Count == 1 || parameters.Count == 3);
            if(parameters.Count == 1)
                return new FunctionOperator(FunctionOperatorType.GetDate, parameters[0]);
            if(parameters.OfType<FunctionOperator>()
                .Select(x => x.OperatorType)
                .SequenceEqual(new FunctionOperatorType[] { FunctionOperatorType.GetYear, FunctionOperatorType.GetMonth, FunctionOperatorType.GetDay })) {

                var operands = parameters.OfType<FunctionOperator>().Select(x => x.Operands[0]).ToArray();
                if(operands[0].Equals(operands[1]) && operands[0].Equals(operands[2]))
                    return new FunctionOperator(FunctionOperatorType.GetDate, operands[0]);
            }
            return new FunctionOperator(FunctionOperatorType.AddDays, new FunctionOperator(FunctionOperatorType.AddMonths, new FunctionOperator(FunctionOperatorType.AddYears, new ConstantValue(new DateTime(1, 1, 1)), parameters[0] - 1), parameters[1] - 1), parameters[2] - 1);
        }
        CriteriaOperator CreateDateAddExpression(IList<CriteriaOperator> parameters) {
            Assert(parameters.Count == 3 && parameters[0] is ConstantValue);
            var dateComponentConst = ((ConstantValue)parameters[0]).Value;
            Assert(dateComponentConst is string);
            string dateComponent = ((string)dateComponentConst).ToLower();

            FunctionOperatorType type = FunctionOperatorType.Cos;
            CriteriaOperator count = parameters[2];
            switch(dateComponent) {
                case "m":
                    type = FunctionOperatorType.AddMonths; break;
                case "d":
                case "y":
                case "w":
                    type = FunctionOperatorType.AddDays; break;
                case "yyyy":
                    type = FunctionOperatorType.AddYears; break;
                //case "q":
                //    type = FunctionOperatorType.AddQuarter; break;
                case "ww":
                    type = FunctionOperatorType.AddDays;
                    count = count * 7;
                    break;
                case "h":
                    type = FunctionOperatorType.AddHours; break;
                case "n":
                    type = FunctionOperatorType.AddMinutes; break;
                case "s":
                    type = FunctionOperatorType.AddSeconds; break;
            }
            Assert(type != FunctionOperatorType.Cos);
            return new FunctionOperator(type, count, parameters[1]);
        }
        CriteriaOperator CreateAggregate(IList<CriteriaOperator> parameters, Aggregate aggregate) {
            Assert(parameters.Count == 2 || parameters.Count == 1);

            CriteriaOperator condition = null;
            if(parameters.Count == 2) {
                Assert(parameters[1] is OperandProperty);
                var prop = parameters[1] as OperandProperty;
                condition = new BinaryOperator(prop, new OperandProperty("^." + prop.PropertyName), BinaryOperatorType.Equal);
            }
            CriteriaOperator aggregatedExpression = aggregate == Aggregate.Count
                ? null
                : parameters[0];
            return new AggregateOperand(new OperandProperty(""), aggregatedExpression, aggregate, condition);
        }
        CriteriaOperator GetPercentExpression(CriteriaOperator leftOperand, CriteriaOperator rightOperand) {
            return new ConstantValue(100.0) * leftOperand / rightOperand;
        }
        CriteriaOperator GetPowerExpression(CriteriaOperator leftOperand, CriteriaOperator rightOperand) {
            return new FunctionOperator(FunctionOperatorType.Power, leftOperand, rightOperand);
        }
        CriteriaOperator GetIifFormula(CriteriaOperator condition, CriteriaOperator thenOperand, CriteriaOperator elseOperand) {
            FunctionOperator tail = elseOperand as FunctionOperator;
            List<CriteriaOperator> operands = new List<CriteriaOperator>() {
                condition,
                thenOperand
            };
            if(!ReferenceEquals(tail, null) && tail.OperatorType == FunctionOperatorType.Iif) {
                operands.AddRange(tail.Operands);
            } else
                operands.Add(elseOperand ?? new ConstantValue(null));
            return new FunctionOperator(FunctionOperatorType.Iif, operands.ToArray());
        }
        void Assert(bool condition) {
            if(!condition)
                throw new FormulaParserException("syntax error");
        }

        sealed class MembershipToken {
            public int Kind;
            public object Value;
            public string Text;
            public int Start;
            public int End;
        }

        static string RewriteMembershipOperators(string source, StringMembershipComparison comparison) {
            if(source.Length > 64000)
                return null;
            var tokens = new List<MembershipToken>();
            try {
                var lexer = new FormulaLexer(new StringReader(source));
                while(lexer.Advance()) {
                    if(tokens.Count >= 4096)
                        return null;
                    tokens.Add(new MembershipToken {
                        Kind = lexer.CurrentToken,
                        Value = lexer.CurrentValue,
                        Text = source.Substring(lexer.CurrentTokenPosition, lexer.Position - lexer.CurrentTokenPosition),
                        Start = lexer.CurrentTokenPosition,
                        End = lexer.Position
                    });
                }
            } catch(FormulaParserException) {
                return null;
            }
            var replacements = new List<Tuple<int, int, string>>();
            for(int i = 0; i < tokens.Count; i++) {
                if(tokens[i].Kind != Token.IDENTIFIER || !string.Equals((string)tokens[i].Value, "in", StringComparison.OrdinalIgnoreCase))
                    continue;

                int leftStart = i - 1;
                int leftEnd = i - 1;
                int leftOpen = -1;
                string leftCase = null;
                if(leftEnd >= 0 && tokens[leftEnd].Kind == ')') {
                    leftOpen = FindMatchingOpen(tokens, leftEnd);
                    int function = leftOpen - 1;
                    if(function >= 0 && tokens[function].Kind == Token.IDENTIFIER) {
                        string name = (string)tokens[function].Value;
                        if(IsCaseFunction(name)) {
                            leftCase = name;
                            leftStart = function;
                        }
                    }
                }
                if(leftStart < 0)
                    return null;

                if(i + 1 >= tokens.Count || tokens[i + 1].Kind != '[') {
                    int rightEnd;
                    int rightOpen;
                    string rightCase;
                    if(leftCase != null && TryReadCaseFunction(tokens, i + 1, out rightOpen, out rightEnd, out rightCase) &&
                        string.Equals(leftCase, rightCase, StringComparison.OrdinalIgnoreCase)) {
                        string leftArgument = source.Substring(tokens[leftOpen].End, tokens[leftEnd].Start - tokens[leftOpen].End).Trim();
                        string rightArgument = source.Substring(tokens[rightOpen].End, tokens[rightEnd].Start - tokens[rightOpen].End).Trim();
                        if(leftArgument.Length == 0 || rightArgument.Length == 0)
                            return null;
                        string contains = "__CrystalContains(" + leftCase + "(" + rightArgument + "), " + leftCase + "(" + leftArgument + "))";
                        replacements.Add(Tuple.Create(tokens[leftStart].Start, tokens[rightEnd].End, contains));
                        i = rightEnd;
                        continue;
                    }
                    if(leftCase != null || comparison == StringMembershipComparison.Unknown ||
                        !IsStringOperand(tokens, leftStart, leftEnd) || !IsStringOperand(tokens, i + 1, i + 1))
                        return null;
                    string needle = source.Substring(tokens[leftStart].Start, tokens[leftEnd].End - tokens[leftStart].Start);
                    string haystack = source.Substring(tokens[i + 1].Start, tokens[i + 1].End - tokens[i + 1].Start);
                    if(comparison == StringMembershipComparison.CaseInsensitive) {
                        needle = "UpperCase(" + needle + ")";
                        haystack = "UpperCase(" + haystack + ")";
                    }
                    replacements.Add(Tuple.Create(tokens[leftStart].Start, tokens[i + 1].End,
                        "__CrystalContains(" + haystack + ", " + needle + ")"));
                    i++;
                    continue;
                }

                if(leftCase != null || !IsMembershipOperand(tokens, leftStart, leftEnd))
                    return null;
                int cursor = i + 2;
                int close = -1;
                var values = new List<string>();
                string rangeStart = null;
                string rangeEnd = null;
                int firstAtomStart = cursor;
                if(cursor < tokens.Count && TryReadMembershipAtom(tokens, ref cursor, out rangeStart)) {
                    if(cursor < tokens.Count && tokens[cursor].Kind == Token.IDENTIFIER &&
                        string.Equals((string)tokens[cursor].Value, "to", StringComparison.OrdinalIgnoreCase)) {
                        cursor++;
                        if(!TryReadMembershipAtom(tokens, ref cursor, out rangeEnd))
                            return null;
                    } else {
                        if(!IsNumericConstantSpan(tokens, firstAtomStart, cursor))
                            return null;
                        values.Add(rangeStart);
                        while(cursor < tokens.Count && tokens[cursor].Kind == ',') {
                            cursor++;
                            string value;
                            if(!TryReadNumericConstant(tokens, ref cursor, out value))
                                return null;
                            values.Add(value);
                        }
                    }
                    if(cursor >= tokens.Count || tokens[cursor].Kind != ']')
                        return null;
                    close = cursor;
                }
                if(close < 0)
                    return null;

                string left = source.Substring(tokens[leftStart].Start, tokens[leftEnd].End - tokens[leftStart].Start);
                string expression;
                if(rangeEnd != null) {
                    expression = "((" + left + " >= " + rangeStart + ") and (" + left + " <= " + rangeEnd + "))";
                } else {
                    var comparisons = values.Select(value => "(" + left + " = " + value + ")").ToArray();
                    expression = comparisons.Length == 1 ? comparisons[0] : "(" + string.Join(" or ", comparisons) + ")";
                }
                replacements.Add(Tuple.Create(tokens[leftStart].Start, tokens[close].End, expression));
                i = close;
            }
            if(replacements.Count == 0)
                return null;
            var result = new System.Text.StringBuilder(source.Length + replacements.Count * 32);
            int position = 0;
            foreach(var replacement in replacements) {
                if(replacement.Item1 < position)
                    return null;
                result.Append(source, position, replacement.Item1 - position);
                result.Append(replacement.Item3);
                position = replacement.Item2;
            }
            result.Append(source, position, source.Length - position);
            return result.Length <= 64000 ? result.ToString() : null;
        }

        static int FindMatchingOpen(List<MembershipToken> tokens, int close) {
            int depth = 0;
            for(int i = close; i >= 0; i--) {
                if(tokens[i].Kind == ')')
                    depth++;
                else if(tokens[i].Kind == '(' && --depth == 0)
                    return i;
            }
            return -1;
        }

        static bool TryReadCaseFunction(List<MembershipToken> tokens, int start, out int open, out int close, out string name) {
            open = close = -1;
            name = null;
            if(start < 0 || start + 1 >= tokens.Count || tokens[start].Kind != Token.IDENTIFIER || tokens[start + 1].Kind != '(')
                return false;
            name = (string)tokens[start].Value;
            if(!IsCaseFunction(name))
                return false;
            open = start + 1;
            int depth = 0;
            for(int i = open; i < tokens.Count; i++) {
                if(tokens[i].Kind == '(')
                    depth++;
                else if(tokens[i].Kind == ')' && --depth == 0) {
                    close = i;
                    return true;
                }
            }
            return false;
        }

        static bool IsCaseFunction(string name) {
            return string.Equals(name, "UpperCase", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "LowerCase", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsMembershipOperand(List<MembershipToken> tokens, int start, int end) {
            if(start != end)
                return false;
            MembershipToken token = tokens[start];
            return token.Kind == Token.COLUMN || token.Kind == Token.PARAM ||
                (token.Kind == Token.CONST && IsNumber(token.Value));
        }

        static bool IsStringOperand(List<MembershipToken> tokens, int start, int end) {
            return start == end && (tokens[start].Kind == Token.COLUMN || tokens[start].Kind == Token.PARAM ||
                (tokens[start].Kind == Token.CONST && tokens[start].Value is string));
        }

        static bool TryReadMembershipAtom(List<MembershipToken> tokens, ref int position, out string text) {
            text = null;
            int start = position;
            if(position < tokens.Count && tokens[position].Kind == '-')
                position++;
            if(position >= tokens.Count)
                return false;
            MembershipToken token = tokens[position];
            if(token.Kind != Token.COLUMN && token.Kind != Token.PARAM &&
                !(token.Kind == Token.CONST && IsNumber(token.Value)))
                return false;
            if(token.Kind == Token.CONST && !IsNumber(token.Value))
                return false;
            if(position > start && token.Kind != Token.CONST)
                return false;
            text = string.Concat(tokens.Skip(start).Take(position - start + 1).Select(part => part.Text));
            position++;
            return true;
        }

        static bool TryReadNumericConstant(List<MembershipToken> tokens, ref int position, out string text) {
            text = null;
            int start = position;
            if(position < tokens.Count && tokens[position].Kind == '-')
                position++;
            if(position >= tokens.Count || tokens[position].Kind != Token.CONST || !IsNumber(tokens[position].Value))
                return false;
            text = string.Concat(tokens.Skip(start).Take(position - start + 1).Select(part => part.Text));
            position++;
            return true;
        }

        static bool IsNumericConstantSpan(List<MembershipToken> tokens, int start, int end) {
            if(start < 0 || end <= start)
                return false;
            if(tokens[start].Kind == '-')
                start++;
            return end == start + 1 && tokens[start].Kind == Token.CONST && IsNumber(tokens[start].Value);
        }

        static bool IsNumber(object value) {
            return value is byte || value is sbyte || value is short || value is ushort || value is int || value is uint ||
                value is long || value is ulong || value is float || value is double || value is decimal;
        }
        CriteriaOperator GetSelectExpression(CriteriaOperator selectExpression, List<Tuple<List<CriteriaOperator>, CriteriaOperator>> caseList, CriteriaOperator defaultExpression) {
            List<CriteriaOperator> operands = new List<CriteriaOperator>();
            foreach(var caseCondition in caseList) {
                var conditions = caseCondition.Item1.Select(x => new BinaryOperator(selectExpression, x, BinaryOperatorType.Equal)).ToArray();
                CriteriaOperator condition = conditions.Length == 1 ? (CriteriaOperator)conditions[0] : new GroupOperator(GroupOperatorType.Or, conditions);
                operands.Add(condition);
                operands.Add(caseCondition.Item2);
            }
            operands.Add(defaultExpression);
            return new FunctionOperator(FunctionOperatorType.Iif, operands.ToArray());
        }
    }
}

