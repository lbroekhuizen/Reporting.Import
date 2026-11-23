param(
    [Parameter(Mandatory = $true)][string]$RuntimeDirectory,
    [Parameter(Mandatory = $true)][string]$WorkDirectory
)

$ErrorActionPreference = 'Stop'
$runtime = (Resolve-Path -LiteralPath $RuntimeDirectory).Path
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'Import\CrystalEmbeddedText.cs'
$compiler = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw "C# compiler not found: $compiler" }
New-Item -ItemType Directory -Force -Path $WorkDirectory | Out-Null
$work = (Resolve-Path -LiteralPath $WorkDirectory).Path
$harnessPath = Join-Path $work 'EmbeddedFormattingHarness.cs'
$executable = Join-Path $work 'EmbeddedFormattingHarness.exe'
$harness = @'
using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using DevExpress.Data.Filtering.Helpers;
using DevExpress.XtraReports.Import;
using DevExpress.XtraReports.UI;
using Cr = CrystalDecisions.ReportAppServer.ReportDefModel;

class EmbeddedFormattingHarness {
    static int checks;
    static System.Collections.Generic.ICollection<DevExpress.Data.Filtering.ICustomFunctionOperator> functions;
    static DataTable data;

    static void Check(bool success, string message) {
        checks++;
        if(!success) throw new Exception(message);
    }

    static Cr.ISCRFieldFormat Format() {
        var format = new Cr.FieldFormatClass();
        format.CommonFormat.EnableSystemDefault = false;
        format.CommonFormat.EnableSuppressIfDuplicated = false;
        return format;
    }

    static CrystalEmbeddedTextBinding Binding(Type type, string name, bool dateOnly = false) {
        return new CrystalEmbeddedTextBinding {
            Expression = "[" + name + "]", MailMergeName = name, ValueType = type, IsDateOnly = dateOnly
        };
    }

    static string Build(Cr.ISCRFieldFormat format, CrystalEmbeddedTextBinding binding, CultureInfo culture) {
        string expression, reason;
        Check(CrystalEmbeddedText.TryFormat(format, binding, culture, out expression, out reason), reason);
        return expression;
    }

    static object Eval(string expression) {
        var properties = ((System.ComponentModel.ITypedList)data.DefaultView).GetItemProperties(null);
        return new ExpressionEvaluator(properties, expression, functions).Evaluate(data.DefaultView[0]);
    }

    static void Equal(string expression, string expected, string message) {
        string actual = Convert.ToString(Eval(expression));
        Check(actual == expected, message + ": expected '" + expected + "', got '" + actual + "'");
    }

    static void Reject(Cr.ISCRFieldFormat format, CrystalEmbeddedTextBinding binding, string fragment) {
        string expression, reason;
        Check(!CrystalEmbeddedText.TryFormat(format, binding, CultureInfo.GetCultureInfo("nl-NL"), out expression, out reason)
            && reason != null && reason.Contains(fragment), "Expected explicit fallback: " + fragment);
    }

    static void RejectText(Cr.ISCRTextObject text, string source, string fragment, Type type = null) {
        var result = CrystalEmbeddedText.Build(text, source, reference => Binding(type ?? typeof(double), "contract"), null);
        Check(result.Strategy == CrystalEmbeddedTextStrategy.Fallback && result.HasFields &&
            result.Text == source && result.Reason != null && result.Reason.Contains(fragment),
            "Expected source-preserving text fallback: " + fragment + "; actual: " + result.Reason);
    }

    static Cr.FontColor CopyFont(Cr.ISCRFontColor source, short? charset = null, decimal? size = null) {
        var original = source.Font;
        var font = new Cr.FontClass {
            Name = original.Name, Size = size ?? original.Size, Charset = charset ?? original.Charset,
            Weight = original.Weight, Bold = original.Bold, Italic = original.Italic,
            Underline = original.Underline, Strikethrough = original.Strikethrough
        };
        return new Cr.FontColorClass { Font = font, Color = source.Color };
    }

    static Cr.ISCRFieldFormat Number(int decimals) {
        var f = Format();
        var n = f.NumericFormat;
        n.NDecimalPlaces = decimals;
        n.RoundingFormat = decimals == 0 ? Cr.CrRoundingTypeEnum.crRoundingTypeRoundToUnit :
            Cr.CrRoundingTypeEnum.crRoundingTypeRoundToHundredth;
        n.EnableUseLeadZero = true;
        n.NegativeFormat = Cr.CrNegativeTypeEnum.crNegativeTypeLeadingMinus;
        n.ThousandsSeparator = true;
        n.ThousandSymbol = ".";
        n.DecimalSymbol = ",";
        n.CurrencySymbolFormat = Cr.CrCurrencySymbolTypeEnum.crCurrencySymbolTypeNoSymbol;
        n.OneCurrencySymbolPerPage = false;
        n.DisplayReverseSign = false;
        n.ZeroValueString = "<Default Format>";
        return f;
    }

    static Cr.ISCRFieldFormat Date() {
        var f = Format();
        var d = f.DateFormat;
        d.YearFormat = Cr.CrYearFormatEnum.crYearFormatLongYear;
        d.MonthFormat = Cr.CrMonthFormatEnum.crMonthFormatLeadingZeroNumericMonth;
        d.DayFormat = Cr.CrDayFormatEnum.crDayFormatLeadingZeroNumericDay;
        d.SystemDefaultType = Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeNotUsingDefaults;
        d.DateOrder = Cr.CrDateOrderEnum.crDateOrderDayMonthYear;
        d.DateFirstSeparator = "-";
        d.DateSecondSeparator = "-";
        d.DatePrefixSeparator = "";
        d.DateSuffixSeparator = "";
        d.EraType = Cr.CrDateEraTypeEnum.crDateEraTypeNoEra;
        d.CalendarType = Cr.CrDateCalendarTypeEnum.crDateCalendarTypeGregorianCalendar;
        d.DayOfWeekType = Cr.CrDayOfWeekTypeEnum.crDayOfWeekTypeNoDayOfWeek;
        return f;
    }

    static void NumericAndDates() {
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var n = Number(2);
        string numeric = Build(n, Binding(typeof(decimal), "amount"), nl);
        var d = Date();
        string date = Build(d, Binding(typeof(DateTime), "date", true), nl);
        foreach(string evaluatorCulture in new[] { "en-US", "nl-NL", "fr-FR", "hi-IN" }) {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(evaluatorCulture);
            data.Rows[0]["amount"] = 1234.5m;
            data.Rows[0]["date"] = new DateTime(2026, 11, 10, 15, 30, 0);
            Equal(numeric, "1.234,50", "Dutch separators under " + evaluatorCulture);
            Equal(date, "10-11-2026", "Explicit date under " + evaluatorCulture);
            data.Rows[0]["amount"] = -1234.5m;
            Equal(numeric, "-1.234,50", "Negative numeric");
            data.Rows[0]["amount"] = 12345678.5m;
            Equal(numeric, "12.345.678,50", "Fixed three-digit source grouping under " + evaluatorCulture);
            data.Rows[0]["amount"] = DBNull.Value;
            data.Rows[0]["date"] = DBNull.Value;
            Equal(numeric, "", "Null numeric");
            Equal(date, "", "Null date");
        }
        data.Rows[0]["amount"] = -1234.5m;
        n.NumericFormat.NegativeFormat = Cr.CrNegativeTypeEnum.crNegativeTypeBracketed;
        Equal(Build(n, Binding(typeof(decimal), "amount"), nl), "(1.234,50)", "Parenthesized negative");
        n.NumericFormat.EnableSuppressIfZero = true;
        data.Rows[0]["amount"] = 0m;
        Equal(Build(n, Binding(typeof(decimal), "amount"), nl), "", "Suppressed zero");
        n.NumericFormat.EnableSuppressIfZero = false;
        n.NumericFormat.EnableUseLeadZero = false;
        data.Rows[0]["amount"] = 0.5m;
        Equal(Build(n, Binding(typeof(decimal), "amount"), nl), ",50", "Omitted leading zero");
        foreach(decimal needsRounding in new[] { 2.345m, -2.345m, -0.004m, 1.234m }) {
            data.Rows[0]["amount"] = needsRounding;
            Equal(numeric, "[amount]", "Unverified fractional rounding must retain a visible reference");
        }
        string integerDouble = Build(Number(0), Binding(typeof(double), "contract"), nl);
        data.Rows[0]["contract"] = 123456d;
        Equal(integerDouble, "123.456", "Integral NumberField doubles remain supported");
        data.Rows[0]["contract"] = 2.5d;
        Equal(integerDouble, "[contract]", "Fractional NumberField cannot silently round to integer");
        data.Rows[0]["contract"] = -0.5d;
        Equal(integerDouble, "[contract]", "Negative midpoint cannot silently round to zero");
        string decimalDouble = Build(Number(2), Binding(typeof(double), "contract"), nl);
        data.Rows[0]["contract"] = 1234.5d;
        Equal(decimalDouble, "1.234,50", "Exactly representable fractional NumberField doubles remain supported");
        data.Rows[0]["contract"] = 2.345d;
        Equal(decimalDouble, "[contract]", "Fractional Double rounding must preserve the reference");
        data.Rows[0]["contract"] = DBNull.Value;
        Equal(decimalDouble, "", "Double rounding guards preserve null handling");
        n.NumericFormat.RoundingFormat = Cr.CrRoundingTypeEnum.crRoundingTypeRoundToTen;
        Reject(n, Binding(typeof(decimal), "amount"), "rounding");
        n = Number(2);
        n.NumericFormat.CurrencySymbolFormat = Cr.CrCurrencySymbolTypeEnum.crCurrencySymbolTypeFixedSymbol;
        Reject(n, Binding(typeof(decimal), "amount"), "currency");
        d.DateFormat.MonthFormat = Cr.CrMonthFormatEnum.crMonthFormatLongMonth;
        d.DateFormat.DateFirstSeparator = " ";
        d.DateFormat.DateSecondSeparator = " ";
        data.Rows[0]["date"] = new DateTime(2026, 3, 5);
        string namedMonth = Build(d, Binding(typeof(DateTime), "date", true), nl);
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        Equal(namedMonth, "05 maart 2026", "Source month names survive evaluator culture");
        Equal(Build(d, Binding(typeof(DateTime), "date", true), CultureInfo.GetCultureInfo("pl-PL")),
            "05 marca 2026", "Source genitive month names");
        d.DateFormat.SystemDefaultType = Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeUseShortDate;
        string systemDate = Build(d, Binding(typeof(DateTime), "date", true), nl);
        Equal(systemDate, "5-3-2026", "System date uses explicit source culture");
        string expression, reason;
        Check(!CrystalEmbeddedText.TryFormat(d, Binding(typeof(DateTime), "date", true), null, out expression, out reason)
            && reason.Contains("source culture"), "Unknown date culture must fall back");
        d.DateFormat.SystemDefaultType = Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeNotUsingDefaults;
        d.CommonFormat.EnableSystemDefault = true;
        Reject(d, Binding(typeof(DateTime), "date", true), "ambiguous");
        d.DateFormat.SystemDefaultType = Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeUseShortDate;
        Equal(Build(d, Binding(typeof(DateTime), "date", true), nl), "5-3-2026",
            "Unambiguous system-short date remains supported");
        d.CommonFormat.EnableSystemDefault = false;
        d.DateFormat.SystemDefaultType = Cr.CrDateSystemDefaultTypeEnum.crDateSystemDefaultTypeNotUsingDefaults;
        d.DateFormat.CalendarType = Cr.CrDateCalendarTypeEnum.crDateCalendarTypeHijriCalendar;
        Reject(d, Binding(typeof(DateTime), "date", true), "calendar");
        var s = Format();
        s.StringFormat.MaxNumberOfLines = 1;
        Reject(s, Binding(typeof(string), "name"), "clipping");
    }

    static void ActualMetadata(string input) {
        var ras = typeof(CrystalDecisions.CrystalReports.Engine.EngineObjectBase).GetProperty(
            "RasObject", BindingFlags.Instance | BindingFlags.NonPublic);
        using(var report = new CrystalDecisions.CrystalReports.Engine.ReportDocument()) {
            report.Load(input, CrystalDecisions.Shared.OpenReportMethod.OpenReportByTempCopy);
            var source = (CrystalDecisions.CrystalReports.Engine.TextObject)report.ReportDefinition.ReportObjects["Text63"];
            var text = (Cr.ISCRTextObject)ras.GetValue(source, null);
            var result = CrystalEmbeddedText.Build(text, source.Text,
                reference => Binding(typeof(double), "contract"), CultureInfo.GetCultureInfo("nl-NL"));
            Check(result.Strategy == CrystalEmbeddedTextStrategy.Expression, "Actual numeric metadata: " + result.Reason);
            Check(result.ReviewReason != null && result.ReviewReason.Contains("fractional rounding"),
                "Runtime numeric fallbacks must expose a conversion-time review warning");
            data.Rows[0]["contract"] = 123456;
            Equal(result.Expression, "Bij correspondentie altijd het leasecontractnummer 123456 vermelden.",
                "Actual numeric embedded field");
            data.Rows[0]["contract"] = 123456.5d;
            Equal(result.Expression, source.Text, "Rounding fallback must preserve the original Crystal field reference");
            data.Rows[0]["contract"] = 123456d;
            int maxLines = text.MaxNumberOfLines;
            text.MaxNumberOfLines = 1;
            RejectText(text, source.Text, "line clipping");
            text.MaxNumberOfLines = maxLines;
            var readingOrder = text.ReadingOrder;
            text.ReadingOrder = Cr.CrReadingOrderEnum.crReadingOrderRightToLeft;
            RejectText(text, source.Text, "reading order");
            text.ReadingOrder = readingOrder;
            var originalFont = text.Paragraphs[0].ParagraphElements[0].FontColor;
            text.Paragraphs[0].ParagraphElements[0].FontColor = CopyFont(originalFont, charset: 2);
            RejectText(text, source.Text, "charsets");
            text.Paragraphs[0].ParagraphElements[0].FontColor = originalFont;
            var missing = CrystalEmbeddedText.Build(text, source.Text,
                reference => new CrystalEmbeddedTextBinding { Reason = "not in report data member" }, null);
            Check(missing.Strategy == CrystalEmbeddedTextStrategy.Fallback &&
                missing.Text == source.Text && missing.Reason.Contains("not in report data member"),
                "Unresolved fields must retain original source and reason");
            var stringSource = (CrystalDecisions.CrystalReports.Engine.TextObject)report.ReportDefinition.ReportObjects["Text231"];
            var stringText = (Cr.ISCRTextObject)ras.GetValue(stringSource, null);
            if(stringText.MaxNumberOfLines != 0) {
                var clipped = CrystalEmbeddedText.Build(stringText, stringSource.Text,
                    reference => Binding(typeof(string), "name"), null);
                Check(clipped.Strategy == CrystalEmbeddedTextStrategy.Fallback &&
                    clipped.Text == stringSource.Text && clipped.Reason.Contains("line clipping"),
                    "Actual clipped string text object must not silently become unrestricted mail merge");
                stringText.MaxNumberOfLines = 0;
            }
            var stringResult = CrystalEmbeddedText.Build(stringText, stringSource.Text,
                reference => Binding(typeof(string), "name"), null);
            Check(stringResult.Strategy == CrystalEmbeddedTextStrategy.MailMerge &&
                stringResult.Text == "[name]", "Existing default string mail merge must be preserved: " + stringResult.Reason);

            var paragraph = text.Paragraphs[0];
            var literal = (Cr.ISCRParagraphTextElement)paragraph.ParagraphElements[0];
            literal.Text = "[letterlijk] O'Brien \\pad {tekst}\n";
            string reconstructed = literal.Text;
            for(int i = 1; i < paragraph.ParagraphElements.Count; i++) {
                var part = paragraph.ParagraphElements[i];
                var t = part as Cr.ISCRParagraphTextElement;
                reconstructed += t != null ? t.Text : ((Cr.ISCRParagraphFieldElement)part).DataSource;
            }
            result = CrystalEmbeddedText.Build(text, reconstructed, reference => Binding(typeof(double), "contract"), null);
            Check(result.Strategy == CrystalEmbeddedTextStrategy.Expression, "Bracket literal needs expression: " + result.Reason);
            string expected = reconstructed.Replace("{LeaseContract.leaseContractNr}", "123456");
            Equal(result.Expression, expected, "Brackets, apostrophe and newline remain literal");
            using(var target = new XtraReport()) {
                target.DataSource = data;
                var band = new DetailBand();
                var label = new XRLabel { WidthF = 700, HeightF = 80, Multiline = true };
                label.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", "Text", result.Expression));
                band.Controls.Add(label);
                target.Bands.Add(band);
                using(var layout = new MemoryStream()) {
                    target.DataSource = null;
                    target.SaveLayoutToXml(layout);
                    layout.Position = 0;
                    using(var reloaded = new XtraReport()) {
                        reloaded.LoadLayoutFromXml(layout);
                        reloaded.DataSource = data;
                        reloaded.CreateDocument();
                        using(var output = new MemoryStream()) {
                            reloaded.ExportToText(output);
                            string rendered = System.Text.Encoding.UTF8.GetString(output.ToArray());
                            Check(rendered.Contains("[letterlijk] O'Brien") && rendered.Contains("123456"),
                                "Serialized Text expression must render brackets literally and bind values");
                        }
                    }
                }
            }
        }
    }

    static void MultipleParagraphs(string input) {
        var ras = typeof(CrystalDecisions.CrystalReports.Engine.EngineObjectBase).GetProperty(
            "RasObject", BindingFlags.Instance | BindingFlags.NonPublic);
        using(var report = new CrystalDecisions.CrystalReports.Engine.ReportDocument()) {
            report.Load(input, CrystalDecisions.Shared.OpenReportMethod.OpenReportByTempCopy);
            var source = (CrystalDecisions.CrystalReports.Engine.TextObject)report.ReportDefinition.ReportObjects["Text76"];
            var text = (Cr.ISCRTextObject)ras.GetValue(source, null);
            var result = CrystalEmbeddedText.Build(text, source.Text, reference => Binding(typeof(string), "name"), null);
            Check(result.Strategy == CrystalEmbeddedTextStrategy.MarkupExpression, "Multiple paragraphs: " + result.Reason);
            var blankFont = text.Paragraphs[1].FontColor;
            text.Paragraphs[1].FontColor = CopyFont(blankFont, size: blankFont.Font.Size + 2);
            RejectText(text, source.Text, "blank paragraphs with mixed font sizes", typeof(string));
            text.Paragraphs[1].FontColor = blankFont;
            data.Rows[0]["name"] = "Testnaam";
            string markup = Convert.ToString(Eval(result.Expression));
            Check(markup.Contains("<i>") && markup.Contains("<b>"), "Actual paragraph italic and bold formatting must survive");
            Check(System.Text.RegularExpressions.Regex.Replace(markup, "<[^>]*>", "") ==
                source.Text.Replace("{VERT.omschrijving}", "Testnaam"), "Every source paragraph and blank line must survive");
            data.Rows[0]["name"] = DBNull.Value;
            Check(System.Text.RegularExpressions.Regex.Replace(Convert.ToString(Eval(result.Expression)), "<[^>]*>", "") ==
                source.Text.Replace("{VERT.omschrijving}", ""), "Null string does not null out surrounding paragraphs");
            data.Rows[0]["name"] = "[naam] <b>letterlijk</b> & O'Brien";
            using(var target = new XtraReport()) {
                target.DataSource = data;
                var band = new DetailBand();
                var label = new XRLabel { WidthF = 700, HeightF = 600, Multiline = true, AllowMarkupText = true };
                label.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", "Text", result.Expression));
                band.Controls.Add(label);
                target.Bands.Add(band);
                target.CreateDocument();
                using(var output = new MemoryStream()) {
                    target.ExportToText(output);
                    string rendered = System.Text.Encoding.UTF8.GetString(output.ToArray());
                    Check(rendered.Contains("[naam] <b>letterlijk</b> & O'Brien"),
                        "Dynamic markup-like field values must render literally, never as tags");
                }
            }
        }
    }

    static int Main(string[] args) {
        try {
            functions = (System.Collections.Generic.ICollection<DevExpress.Data.Filtering.ICustomFunctionOperator>)
                typeof(XtraReport).Assembly.GetType("DevExpress.XtraReports.Expressions.CustomFunctions")
                .GetMethod("Get", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            data = new DataTable();
            data.Columns.Add("amount", typeof(decimal));
            data.Columns.Add("date", typeof(DateTime));
            data.Columns.Add("contract", typeof(double));
            data.Columns.Add("name", typeof(string));
            data.Rows.Add(data.NewRow());
            NumericAndDates();
            ActualMetadata(args[0]);
            MultipleParagraphs(args[1]);
            Console.WriteLine("Embedded formatting tests passed (" + checks + " assertions).");
            return 0;
        } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
'@
Set-Content -LiteralPath $harnessPath -Value $harness -Encoding UTF8
$references = @('System.dll', 'System.Core.dll', 'System.Data.dll', 'System.Drawing.dll')
$references += Get-ChildItem -LiteralPath $runtime -Filter 'Crystal*.dll' | ForEach-Object { $_.FullName }
$references += @('DevExpress.Data.v25.2.dll', 'DevExpress.XtraReports.v25.2.dll', 'DevExpress.Printing.v25.2.Core.dll',
    'DevExpress.Drawing.v25.2.dll') | ForEach-Object { Join-Path $runtime $_ }
$arguments = @('/nologo', '/target:exe', '/platform:x64', '/langversion:6', '/define:Crystal', "/out:$executable")
$arguments += $references | ForEach-Object { "/reference:$_" }
$arguments += @($source, $harnessPath)
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw 'Embedded formatting harness compilation failed.' }
Get-ChildItem -LiteralPath $runtime -Filter '*.dll' | ForEach-Object {
    $destination = Join-Path $work $_.Name
    if (-not (Test-Path -LiteralPath $destination)) { Copy-Item -LiteralPath $_.FullName -Destination $destination }
}
$inputReport = Join-Path (Split-Path -Parent $PSScriptRoot) 'Reports\Input\SuperLease\Wlebauto.0SuperLease.rpt'
$paragraphReport = Join-Path (Split-Path -Parent $PSScriptRoot) 'Reports\Input\SuperLease\Wlemoff-gesloten.0SuperLease-FinancialLease.RPT'
& $executable $inputReport $paragraphReport
if ($LASTEXITCODE -ne 0) { throw 'Embedded formatting tests failed.' }
