#if Crystal
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Cr = CrystalDecisions.ReportAppServer.ReportDefModel;

namespace DevExpress.XtraReports.Import {
    internal sealed class CrystalEmbeddedTextBinding {
        public string Expression;
        public Type ValueType;
        public string MailMergeName;
        public string Reason;
        public bool IsDateOnly;
    }

    internal enum CrystalEmbeddedTextStrategy {
        Fallback,
        MailMerge,
        Expression,
        MarkupExpression
    }

    internal sealed class CrystalEmbeddedTextResult {
        public CrystalEmbeddedTextStrategy Strategy;
        public string Text;
        public string Expression;
        public string Reason;
        public string ReviewReason;
        public bool HasFields;
    }

    // Produces only built-in expressions, so saved layouts need no custom function registration.
    internal static class CrystalEmbeddedText {
        // Resolver expressions must come from the converter's validated field/parameter mappings,
        // not from Crystal's DataSource text. Null sourceCulture deliberately rejects locale-dependent formats.
        internal static IEnumerable<string> GetFieldReferences(Cr.ISCRTextObject text) {
            if(text == null || text.Paragraphs == null)
                yield break;
            foreach(Cr.ISCRParagraph paragraph in text.Paragraphs)
                foreach(Cr.ISCRParagraphElement element in paragraph.ParagraphElements) {
                    var field = element as Cr.ISCRParagraphFieldElement;
                    if(field != null)
                        yield return field.DataSource;
                }
        }

        internal static CrystalEmbeddedTextResult Build(Cr.ISCRTextObject text, string sourceText,
            Func<string, CrystalEmbeddedTextBinding> resolve, CultureInfo sourceCulture) {
            var result = new CrystalEmbeddedTextResult { Text = sourceText };
            if(text == null || text.Paragraphs == null || text.Paragraphs.Count == 0)
                return Fail(result, "paragraph metadata is unavailable");
            var source = new StringBuilder();
            var expressions = new List<string>();
            var markup = new List<string>();
            var merge = new StringBuilder();
            bool canMerge = text.Paragraphs.Count == 1;
            Cr.ISCRParagraph firstParagraph = text.Paragraphs[0];
            Cr.ISCRFontColor firstFont = firstParagraph.FontColor;
            string reason = null;
            if(text.MaxNumberOfLines != 0)
                reason = "text-object line clipping is not supported";
            if(text.ReadingOrder != Cr.CrReadingOrderEnum.crReadingOrderLeftToRight)
                reason = reason ?? "text-object reading order is not supported";
            bool needsMarkup = false;
            bool mixedFontSizes = false;
            bool hasBlankParagraph = false;
            var roundingFields = new List<string>();
            bool first = true;
            foreach(Cr.ISCRParagraph paragraph in text.Paragraphs) {
                bool blankParagraph = true;
                if(!first) {
                    source.Append('\n');
                    expressions.Add(Quote("\n"));
                    markup.Add(Quote("\n"));
                    merge.Append('\n');
                }
                first = false;
                if(!DefaultSpacing(paragraph.IndentAndSpacingFormat))
                    reason = reason ?? "paragraph indentation or line spacing requires rich text";
                if(paragraph.TabStops.Count != 0 || paragraph.Alignment != firstParagraph.Alignment ||
                   paragraph.ReadingOrder != Cr.CrReadingOrderEnum.crReadingOrderLeftToRight)
                    reason = reason ?? "paragraph tabs, direction or mixed alignment require rich text";
                if(!SafeFont(paragraph.FontColor))
                    reason = reason ?? "missing, conditional or unsafe paragraph font metadata";
                if(!SameCharset(firstFont, paragraph.FontColor))
                    reason = reason ?? "mixed font charsets cannot be preserved";
                mixedFontSizes |= !SameFontSize(firstFont, paragraph.FontColor);
                needsMarkup |= !SameFont(firstFont, paragraph.FontColor);
                foreach(Cr.ISCRParagraphElement element in paragraph.ParagraphElements) {
                    if(!SafeFont(element.FontColor))
                        reason = reason ?? "missing, conditional or unsafe embedded font metadata";
                    if(!SameCharset(firstFont, element.FontColor))
                        reason = reason ?? "mixed font charsets cannot be preserved";
                    mixedFontSizes |= !SameFontSize(firstFont, element.FontColor);
                    needsMarkup |= !SameFont(firstFont, element.FontColor);
                    var literal = element as Cr.ISCRParagraphTextElement;
                    if(literal != null) {
                        string value = literal.Text ?? string.Empty;
                        blankParagraph &= string.IsNullOrWhiteSpace(value);
                        source.Append(value);
                        merge.Append(value);
                        expressions.Add(Quote(value));
                        if(SafeFont(element.FontColor))
                            markup.Add(MarkupRun(Quote(value), element.FontColor));
                        canMerge &= value.IndexOfAny(new[] { '[', ']' }) < 0;
                        if(literal.CharacterSpacing != 0)
                            reason = reason ?? "literal character spacing requires rich text";
                        continue;
                    }
                    var field = element as Cr.ISCRParagraphFieldElement;
                    if(field == null) {
                        reason = reason ?? "unsupported paragraph element";
                        continue;
                    }
                    result.HasFields = true;
                    blankParagraph = false;
                    source.Append(field.DataSource);
                    var binding = resolve == null ? null : resolve(field.DataSource);
                    if(binding == null || string.IsNullOrEmpty(binding.Expression) || binding.ValueType == null) {
                        reason = reason ?? (binding == null ? "unresolved field '" + field.DataSource + "'" :
                            binding.Reason ?? "unresolved field '" + field.DataSource + "'");
                        continue;
                    }
                    string expression, formatReason;
                    if(!TryFormat(field.FieldFormat, binding, sourceCulture, out expression, out formatReason, field.DataSource)) {
                        reason = reason ?? ("field '" + field.DataSource + "': " + formatReason);
                        continue;
                    }
                    if(RequiresRoundingGuard(binding.ValueType))
                        roundingFields.Add(field.DataSource);
                    expressions.Add(expression);
                    if(SafeFont(element.FontColor))
                        markup.Add(MarkupRun(expression, element.FontColor));
                    canMerge &= binding.ValueType == typeof(string) && !string.IsNullOrEmpty(binding.MailMergeName) &&
                        field.FieldFormat.CommonFormat.EnableSystemDefault;
                    merge.Append('[').Append(binding.MailMergeName).Append(']');
                }
                hasBlankParagraph |= blankParagraph;
            }
            if(!result.HasFields)
                return result;
            if(!string.Equals(source.ToString(), sourceText, StringComparison.Ordinal))
                reason = reason ?? "paragraph reconstruction does not match the source text";
            if(text.TextObjectFormat.EnableSuppressIfDuplicated || text.TextObjectFormat.EnableSuppressEmbedBlankLines)
                reason = reason ?? "duplicate or embedded blank-line suppression is not supported";
            if(needsMarkup && firstParagraph.Alignment == Cr.CrAlignmentEnum.crAlignmentJustified)
                reason = reason ?? "mixed fonts with justified text require rich text";
            if(needsMarkup && text.Format != null && (int)text.Format.TextRotationAngle != 0)
                reason = reason ?? "mixed fonts with rotated text require rich text";
            if(needsMarkup && firstFont != null && firstFont.Font != null && firstFont.Font.Charset != 1)
                reason = reason ?? "markup cannot preserve non-default font charsets";
            if(hasBlankParagraph && mixedFontSizes)
                reason = reason ?? "blank paragraphs with mixed font sizes require rich text";
            if(reason != null)
                return Fail(result, reason);
            canMerge &= !needsMarkup;
            result.Strategy = canMerge ? CrystalEmbeddedTextStrategy.MailMerge :
                needsMarkup ? CrystalEmbeddedTextStrategy.MarkupExpression : CrystalEmbeddedTextStrategy.Expression;
            result.Text = canMerge ? merge.ToString() : sourceText;
            result.Expression = string.Join(" + ", needsMarkup ? markup : expressions);
            if(roundingFields.Count > 0)
                result.ReviewReason = "Embedded numeric values requiring fractional rounding retain their original references " +
                    "because SAP rounding equivalence is unverified: " + string.Join(", ", roundingFields.Distinct());
            return result;
        }

        static CrystalEmbeddedTextResult Fail(CrystalEmbeddedTextResult result, string reason) {
            result.Reason = reason;
            return result;
        }

        static bool DefaultSpacing(Cr.ISCRIndentAndSpacingFormat spacing) {
            return spacing != null && spacing.FirstLineIndent == 0 && spacing.LeftIndent == 0 &&
                spacing.RightIndent == 0 && spacing.LineSpacingType == Cr.CrLineSpacingTypeEnum.crLineSpacingTypeMultiple &&
                spacing.LineSpacing == 1;
        }

        static bool SameFont(Cr.ISCRFontColor left, Cr.ISCRFontColor right) {
            if(left == null || right == null || left.Font == null || right.Font == null ||
               left.ConditionFormulas.Count != 0 || right.ConditionFormulas.Count != 0)
                return false;
            var a = left.Font;
            var b = right.Font;
            return left.Color == right.Color && a.Name == b.Name && a.Size == b.Size &&
                a.Bold == b.Bold && a.Italic == b.Italic && a.Underline == b.Underline &&
                a.Strikethrough == b.Strikethrough && a.Weight == b.Weight && a.Charset == b.Charset;
        }

        static bool SameCharset(Cr.ISCRFontColor left, Cr.ISCRFontColor right) {
            return left != null && right != null && left.Font != null && right.Font != null &&
                left.Font.Charset == right.Font.Charset;
        }

        static bool SameFontSize(Cr.ISCRFontColor left, Cr.ISCRFontColor right) {
            return left != null && right != null && left.Font != null && right.Font != null &&
                left.Font.Size == right.Font.Size;
        }

        static bool SafeFont(Cr.ISCRFontColor fontColor) {
            if(fontColor == null || fontColor.Font == null || fontColor.ConditionFormulas == null ||
               fontColor.ConditionFormulas.Count != 0)
                return false;
            var font = fontColor.Font;
            return font.Size > 0 && !string.IsNullOrEmpty(font.Name) &&
                font.Name.All(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_') &&
                (font.Weight == 400 || font.Weight == 700);
        }

        static string MarkupRun(string expression, Cr.ISCRFontColor fontColor) {
            var font = fontColor.Font;
            uint color = fontColor.Color;
            string rgb = ((color & 255) << 16 | (color & 65280) | (color >> 16 & 255)).ToString("X6", CultureInfo.InvariantCulture);
            string start = "<font='" + font.Name + "' size=" + font.Size.ToString(CultureInfo.InvariantCulture) + " color=#" + rgb + "><r>";
            string end = "</r></font>";
            foreach(var tag in new[] { font.Bold ? "b" : null, font.Italic ? "i" : null,
                font.Underline ? "u" : null, font.Strikethrough ? "s" : null }) {
                if(tag == null)
                    continue;
                start += "<" + tag + ">";
                end = "</" + tag + ">" + end;
            }
            // DevExpress markup escapes an opening angle bracket by doubling it, not with HTML entities.
            return Quote(start) + " + Replace(" + expression + ", '<', '<<') + " + Quote(end);
        }

        internal static bool TryFormat(Cr.ISCRFieldFormat format, CrystalEmbeddedTextBinding binding,
            CultureInfo sourceCulture, out string expression, out string reason, string originalReference = null) {
            expression = null;
            reason = null;
            if(format == null || format.CommonFormat == null || format.CommonFormat.EnableSuppressIfDuplicated ||
               format.CommonFormat.ConditionFormulas == null || format.CommonFormat.ConditionFormulas.Count != 0) {
                reason = "missing, conditional or duplicate-suppressing field formatting";
                return false;
            }
            string value = "(" + binding.Expression + ")";
            Type type = Nullable.GetUnderlyingType(binding.ValueType) ?? binding.ValueType;
            if(type == typeof(string)) {
                var s = format.StringFormat;
                if(s == null || s.CharacterSpacing != 0 || s.MaxNumberOfLines != 0 ||
                   s.TextFormat != Cr.CrTextFormatEnum.crTextFormatStandardText ||
                   s.ReadingOrder != Cr.CrReadingOrderEnum.crReadingOrderLeftToRight ||
                   !s.EnableWordWrap || !DefaultSpacing(s.IndentAndSpacingFormat)) {
                    reason = "string clipping, markup, direction or spacing requires rich text";
                    return false;
                }
                expression = value;
            } else if(type == typeof(DateTime)) {
                if(!TryDate(format, value, sourceCulture, binding.IsDateOnly, out expression, out reason))
                    return false;
            } else if(IsNumber(type)) {
                if(!TryNumber(format, value, sourceCulture, out expression, out reason))
                    return false;
                if(RequiresRoundingGuard(type))
                    expression = "Iif(" + value + " = Round(" + value + ", " + format.NumericFormat.NDecimalPlaces +
                        "), " + expression + ", " + Quote(originalReference ?? binding.Expression) + ")";
            } else {
                reason = "unsupported embedded value type " + type.Name;
                return false;
            }
            expression = "Iif(IsNull(" + value + "), '', " + expression + ")";
            return true;
        }

        static bool IsNumber(Type type) {
            return type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) ||
                type == typeof(ushort) || type == typeof(int) || type == typeof(uint) ||
                type == typeof(long) || type == typeof(ulong) || type == typeof(float) ||
                type == typeof(double) || type == typeof(decimal);
        }

        static bool RequiresRoundingGuard(Type type) {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type == typeof(float) || type == typeof(double) || type == typeof(decimal);
        }

        static bool TryNumber(Cr.ISCRFieldFormat format, string value, CultureInfo culture,
            out string expression, out string reason) {
            expression = null;
            reason = null;
            var n = format.NumericFormat;
            if(n == null || n.ConditionFormulas.Count != 0 || format.CommonFormat.EnableSystemDefault) {
                reason = "conditional or system-default numeric formatting is not resolved";
                return false;
            }
            int decimals = n.NDecimalPlaces;
            string[] rounding = { "Unit", "Tenth", "Hundredth", "Thousandth", "TenThousandth",
                "HundredThousandth", "Millionth", "TenMillionth", "HundredMillionth", "Billionth", "TenBillionth" };
            if(decimals < 0 || decimals >= rounding.Length ||
               n.RoundingFormat.ToString() != "crRoundingTypeRoundTo" + rounding[decimals] ||
               n.CurrencySymbolFormat != Cr.CrCurrencySymbolTypeEnum.crCurrencySymbolTypeNoSymbol ||
               n.OneCurrencySymbolPerPage || n.DisplayReverseSign ||
               (!string.IsNullOrEmpty(n.ZeroValueString) && n.ZeroValueString != "<Default Format>")) {
                reason = "numeric rounding, currency, reverse-sign or custom zero formatting is not supported";
                return false;
            }
            string decimalSymbol = n.DecimalSymbol;
            string groupSymbol = n.ThousandSymbol;
            if((decimals > 0 && string.IsNullOrEmpty(decimalSymbol)) ||
               (n.ThousandsSeparator && string.IsNullOrEmpty(groupSymbol))) {
                if(culture == null) {
                    reason = "numeric separators require a known source culture";
                    return false;
                }
                decimalSymbol = string.IsNullOrEmpty(decimalSymbol) ? culture.NumberFormat.NumberDecimalSeparator : decimalSymbol;
                groupSymbol = string.IsNullOrEmpty(groupSymbol) ? culture.NumberFormat.NumberGroupSeparator : groupSymbol;
            }
            if((decimalSymbol ?? "").Contains("\uE000") || (groupSymbol ?? "").Contains("\uE000")) {
                reason = "numeric separators contain a reserved formatting marker";
                return false;
            }
            string digits = n.EnableUseLeadZero || decimals == 0 ? "0" : "#";
            string fraction = decimals > 0 ? "." + new string('0', decimals) : "";
            string pattern = digits + fraction;
            expression = Format(pattern, "Abs(" + value + ")");
            string decimalSample = Format("0.0", "1.1");
            string decimalSeparator = "Substring(" + decimalSample + ", 1, Len(" + decimalSample + ") - 2)";
            if(n.ThousandsSeparator) {
                // Literal groups avoid the evaluator culture's group sizes (for example 3,2 in hi-IN).
                // 312 digits exceed the integral part of every finite IEEE double.
                string padded = Format(string.Join("\\\uE000", Enumerable.Repeat("000", 104)) + fraction, "Abs(" + value + ")");
                string integerLength = "(Len(" + expression + ") - " + decimals +
                    (decimals > 0 ? " - Len(" + decimalSeparator + ")" : "") + ")";
                string length = "(Len(" + expression + ") + Floor((" + integerLength + " - 1) / 3))";
                expression = "Iif(" + integerLength + " <= 3 Or Len(" + padded + ") = Len(" + expression + "), " +
                    expression + ", Substring(" + padded + ", Len(" + padded + ") - " + length + "))";
            }
            if(decimals > 0)
                expression = "Replace(" + expression + ", " + decimalSeparator + ", " +
                    Quote(decimalSymbol) + ")";
            if(n.ThousandsSeparator)
                expression = "Replace(" + expression + ", " + Quote("\uE000") + ", " + Quote(groupSymbol) + ")";
            switch(n.NegativeFormat) {
                case Cr.CrNegativeTypeEnum.crNegativeTypeNotNegative:
                    break;
                case Cr.CrNegativeTypeEnum.crNegativeTypeLeadingMinus:
                    expression = "Iif(" + value + " < 0, '-' + " + expression + ", " + expression + ")";
                    break;
                case Cr.CrNegativeTypeEnum.crNegativeTypeTrailingMinus:
                    expression = "Iif(" + value + " < 0, " + expression + " + '-', " + expression + ")";
                    break;
                case Cr.CrNegativeTypeEnum.crNegativeTypeBracketed:
                    expression = "Iif(" + value + " < 0, '(' + " + expression + " + ')', " + expression + ")";
                    break;
                default:
                    reason = "unknown numeric negative format";
                    return false;
            }
            if(n.EnableSuppressIfZero)
                expression = "Iif(" + value + " = 0, '', " + expression + ")";
            return true;
        }

        static bool TryDate(Cr.ISCRFieldFormat format, string value, CultureInfo culture, bool dateOnly,
            out string expression, out string reason) {
            expression = null;
            reason = null;
            var d = format.DateFormat;
            var dt = format.DateTimeFormat;
            if(d == null || d.ConditionFormulas.Count != 0 ||
               (!dateOnly && (dt == null || dt.ConditionFormulas.Count != 0 ||
               dt.DateTimeOrder != Cr.CrDateTimeOrderEnum.crDateTimeOrderDateOnly)) ||
               d.CalendarType != Cr.CrDateCalendarTypeEnum.crDateCalendarTypeGregorianCalendar ||
               d.EraType != Cr.CrDateEraTypeEnum.crDateEraTypeNoEra ||
               d.DayOfWeekType != Cr.CrDayOfWeekTypeEnum.crDayOfWeekTypeNoDayOfWeek) {
                reason = "date/time, conditional, calendar, era or weekday formatting is not supported";
                return false;
            }
            bool shortDefault = d.SystemDefaultType == Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeUseShortDate;
            bool longDefault = d.SystemDefaultType == Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeUseLongDate;
            bool explicitFormat = d.SystemDefaultType == Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeNotUsingDefaults;
            if((!shortDefault && !longDefault && !explicitFormat) ||
               (format.CommonFormat.EnableSystemDefault && explicitFormat)) {
                reason = "ambiguous system-default date formatting flags";
                return false;
            }
            if(format.CommonFormat.EnableSystemDefault ||
               d.SystemDefaultType != Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeNotUsingDefaults) {
                if(culture == null || !(culture.DateTimeFormat.Calendar is GregorianCalendar)) {
                    reason = "system date formatting requires a known Gregorian source culture";
                    return false;
                }
                string pattern = longDefault
                    ? culture.DateTimeFormat.LongDatePattern : culture.DateTimeFormat.ShortDatePattern;
                return TryDatePattern(pattern, value, culture, out expression, out reason);
            }
            string year = d.YearFormat == Cr.CrYearFormatEnum.crYearFormatLongYear ? "yyyy" :
                d.YearFormat == Cr.CrYearFormatEnum.crYearFormatShortYear ? "yy" : "";
            string[] months = { "M", "MM", "MMM", "MMMM", "" };
            string[] days = { "d", "dd", "" };
            int mi = (int)d.MonthFormat, di = (int)d.DayFormat;
            if(mi < 0 || mi >= months.Length || di < 0 || di >= days.Length) {
                reason = "unknown date component format";
                return false;
            }
            var parts = d.DateOrder == Cr.CrDateOrderEnum.crDateOrderDayMonthYear ? new[] { days[di], months[mi], year } :
                d.DateOrder == Cr.CrDateOrderEnum.crDateOrderMonthDayYear ? new[] { months[mi], days[di], year } :
                d.DateOrder == Cr.CrDateOrderEnum.crDateOrderYearMonthDay ? new[] { year, months[mi], days[di] } : null;
            if(parts == null || parts.Any(string.IsNullOrEmpty)) {
                reason = "omitted date components or unknown date order are not supported";
                return false;
            }
            string patternText = DateLiteral(d.DatePrefixSeparator) + parts[0] + DateLiteral(d.DateFirstSeparator) +
                parts[1] + DateLiteral(d.DateSecondSeparator) + parts[2] + DateLiteral(d.DateSuffixSeparator);
            return TryDatePattern(patternText, value, culture, out expression, out reason);
        }

        static string DateLiteral(string text) {
            return string.Concat((text ?? "").Select(x => "\\" + x));
        }

        static bool TryDatePattern(string pattern, string value, CultureInfo culture,
            out string expression, out string reason) {
            expression = null;
            reason = null;
            var terms = new List<string>();
            bool genitiveMonth = HasDayToken(pattern);
            for(int i = 0; i < pattern.Length;) {
                char c = pattern[i++];
                if(c == '\\') {
                    if(i == pattern.Length) { reason = "invalid date escape"; return false; }
                    terms.Add(Quote(pattern[i++].ToString()));
                } else if(c == '\'' || c == '"') {
                    var literal = new StringBuilder();
                    while(i < pattern.Length && pattern[i] != c) {
                        if(pattern[i] == '\\' && i + 1 < pattern.Length) i++;
                        literal.Append(pattern[i++]);
                    }
                    if(i == pattern.Length) { reason = "unterminated date literal"; return false; }
                    i++;
                    terms.Add(Quote(literal.ToString()));
                } else if(c == 'd' || c == 'M' || c == 'y') {
                    int count = 1;
                    while(i < pattern.Length && pattern[i] == c) { count++; i++; }
                    string part = c == 'd' ? "GetDay(" + value + ")" :
                        c == 'M' ? "GetMonth(" + value + ")" : "GetYear(" + value + ")";
                    if((c == 'd' && count > 2) || count > 4) {
                        reason = "weekday or unsupported date token";
                        return false;
                    }
                    if(c == 'M' && count >= 3) {
                        if(culture == null) { reason = "month names require a known source culture"; return false; }
                        string[] names = count == 3
                            ? (genitiveMonth ? culture.DateTimeFormat.AbbreviatedMonthGenitiveNames : culture.DateTimeFormat.AbbreviatedMonthNames)
                            : (genitiveMonth ? culture.DateTimeFormat.MonthGenitiveNames : culture.DateTimeFormat.MonthNames);
                        string lookup = Quote(names[11]);
                        for(int month = 11; month >= 1; month--)
                            lookup = "Iif(" + part + " = " + month + ", " + Quote(names[month - 1]) + ", " + lookup + ")";
                        terms.Add(lookup);
                    } else {
                        if(c == 'y' && count <= 2)
                            part = "(" + part + " % 100)";
                        terms.Add(Format(new string('0', count == 1 ? 1 : count), part));
                    }
                } else if(char.IsLetter(c) || c == '%') {
                    reason = "unsupported date token '" + c + "'";
                    return false;
                } else {
                    terms.Add(Quote(c == '/' && culture != null ? culture.DateTimeFormat.DateSeparator : c.ToString()));
                }
            }
            expression = "(" + string.Join(" + ", terms) + ")";
            return true;
        }

        static bool HasDayToken(string pattern) {
            char quote = '\0';
            for(int i = 0; i < pattern.Length; i++) {
                char c = pattern[i];
                if(c == '\\') { i++; continue; }
                if(quote != '\0') {
                    if(c == quote) quote = '\0';
                } else if(c == '\'' || c == '"')
                    quote = c;
                else if(c == 'd')
                    return true;
            }
            return false;
        }

        static string Format(string pattern, string value) {
            return "FormatString(" + Quote("{0:" + pattern + "}") + ", " + value + ")";
        }

        static string Quote(string value) {
            return "'" + (value ?? "").Replace("'", "''") + "'";
        }
    }
}
#endif
