using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using DevExpress.XtraReports.Parameters;
using DevExpress.XtraReports.UI;

namespace DevExpress.XtraReports.Import {
    class Program {
        static int Main(string[] args) {
            try {
                if(args.Length == 1 && args[0] == "--supports-skip-existing") {
                    Console.WriteLine("skip-existing-v1");
                    Console.WriteLine("conversion-status-v1");
                    return 0;
                }
                Dictionary<string, string> argDictionary = CreateArgDictionary(args);
                string inputFile;
                string outputFile;
                if(!argDictionary.TryGetValue("/in", out inputFile) || !argDictionary.TryGetValue("/out", out outputFile)) {
                    WriteInfo();
                    return 1;
                }
                string path = Path.GetFullPath(inputFile);
                if(!File.Exists(path)) {
                    Console.WriteLine($"File '{path}' doesn't exist." + Environment.NewLine);
                    WriteInfo();
                    return 1;
                }
                string skipExistingValue;
                bool skipExisting = argDictionary.TryGetValue("/skipExisting", out skipExistingValue) && bool.Parse(skipExistingValue);
                if(skipExisting && File.Exists(outputFile)) {
                    Console.WriteLine($"File '{outputFile}' already exists; skipping.");
                    return 0;
                }
                ConversionTraceListener diagnostics = ConfigureTracer(Path.GetFileName(path));

                ConverterBase converter = CreateConverter(Path.GetExtension(path), argDictionary, outputFile, skipExisting);
                ConversionResult conversionResult = converter.Convert(path);
                SaveReport(conversionResult.TargetReport, outputFile, skipExisting);
                bool hasIssues = diagnostics.Errors > 0 || diagnostics.Warnings > 0;
                Console.WriteLine("Layout written; status: {0}; errors: {1}; warnings: {2}.",
                    hasIssues ? "with issues" : "no reported issues", diagnostics.Errors, diagnostics.Warnings);
                return hasIssues ? 2 : 0;
            } catch(Exception ex) {
                Console.WriteLine(ex.GetBaseException().Message + Environment.NewLine);
                Console.WriteLine();
                if(!(ex is ArgumentCommandLineException)) {
                    Console.WriteLine("As an alternative, you can create this layout in the Report Designer. See https://docs.devexpress.com/XtraReports/14651/get-started-with-devexpress-reporting for more information.");
                    Console.WriteLine();
                }
                WriteInfo();
                return 1;
            }
        }
        static void WriteInfo() {
            string[] infos = new string[] {
                    "Imports report files of different types into an XtaReport class file.\r\n",
                    "Usage:",
                    "ReportsImport /in:path1 /out:path2\r\n",
                    "              path1 Specifies the input file's location and type.",
#if Access
                    "                    *.mdb or *.mde file matches MS Access reports.",
                    "              /access:ReportIndex=[Number]",
                    "              /access:ReportName=[String]",
#endif
#if Active
                    "                    *.rpx file matches ActiveReports.",
#endif
#if Crystal
                    "                    *.rpt file matches Crystal Reports.",
                    "              /crystal:UnrecognizedFunctionBehavior=Ignore",
#endif
                    "                    *.rdl or *.rdlc file matches MS SQL Server Reporting Services.",
                    "              /ssrs:UnrecognizedFunctionBehavior=Ignore",
                    "",
                    "              path2 Specifies the output file's location.\r\n",
                    "              /skipExisting:true Preserves existing output and subreport files.",
                    @"For more information, see https://github.com/DevExpress/Reporting.Import"
                };
            foreach(string s in infos)
                Console.WriteLine(s);
        }
        static ConverterBase CreateConverter(string extension, Dictionary<string, string> argDictionary, string outputPath, bool skipExisting) {

            Func<string, bool> ExtensionEquals = (extensionCompare)
                => string.Equals(extension, extensionCompare, StringComparison.InvariantCultureIgnoreCase);

#if Access
            if(ExtensionEquals(".mdb") || ExtensionEquals(".mde")) {
                AccessReportSelectionForm.AccessIconResourceName = typeof(AccessConverter).Namespace + ".Import.AccessReport.bmp";
                Dictionary<string, string> accessProperties = CreateSubArg(argDictionary, "/access");
                string reportName;
                accessProperties.TryGetValue("ReportName", out reportName);
                string reportIndexStr;
                int? reportIndex = null;
                if(accessProperties.TryGetValue("ReportIndex", out reportIndexStr)) {
                    int reportIndexLocal;
                    if(int.TryParse(reportIndexStr, out reportIndexLocal))
                        reportIndex = reportIndexLocal;
                }
                return new AccessConverter(reportName, reportIndex);
            }
#endif
#if Active
            if(ExtensionEquals(".rpx"))
                return new ActiveReportsConverter();
#endif
#if Crystal
            if(ExtensionEquals(".rpt")) {
                Dictionary<string, string> crystalProperties = CreateSubArg(argDictionary, "/crystal");
                string unrecognizedFunctionBehavior;
                if(crystalProperties.TryGetValue("UnrecognizedFunctionBehavior", out unrecognizedFunctionBehavior)) {
                    CrystalConverter.UnrecognizedFunctionBehavior = string.Equals(unrecognizedFunctionBehavior, nameof(UnrecognizedFunctionBehavior.Ignore))
                        ? UnrecognizedFunctionBehavior.Ignore
                        : UnrecognizedFunctionBehavior.InsertWarning;
                }
                var crystalConverter = new CrystalConverter();
                var subreportFiles = new Dictionary<string, string>(StringComparer.Ordinal);
                crystalConverter.SubreportGenerated += (_, e) => Converter_SubreportGenerated(outputPath, e, skipExisting, subreportFiles);
                return crystalConverter;
            }
#endif
            if(ExtensionEquals(".rdl") || ExtensionEquals(".rdlc")) {
                Dictionary<string, string> ssrsProperties = CreateSubArg(argDictionary, "/ssrs");
                string unrecognizedFunctionBehavior;
                var reportingServicesConverter = new ReportingServicesConverter();
                if(ssrsProperties.TryGetValue("UnrecognizedFunctionBehavior", out unrecognizedFunctionBehavior)) {
                    reportingServicesConverter.UnrecognizedFunctionBehavior = string.Equals(unrecognizedFunctionBehavior, nameof(UnrecognizedFunctionBehavior.Ignore))
                        ? UnrecognizedFunctionBehavior.Ignore
                        : UnrecognizedFunctionBehavior.InsertWarning;
                }
                string ignoreQueryValidation;
                if(ssrsProperties.TryGetValue("IgnoreQueryValidation", out ignoreQueryValidation)) {
                    reportingServicesConverter.IgnoreQueryValidation = bool.Parse(ignoreQueryValidation);
                }
                string useTablixStaticGroups;
                if(ssrsProperties.TryGetValue("UseTablixStaticGroups", out useTablixStaticGroups)) {
                    reportingServicesConverter.UseTablixStaticGroups = bool.Parse(useTablixStaticGroups);
                }
                string saveTablixGroups;
                if(ssrsProperties.TryGetValue("SaveTablixGroups", out saveTablixGroups)) {
                    reportingServicesConverter.SaveTablixGroups = bool.Parse(saveTablixGroups);
                }
                return reportingServicesConverter;
            }
            throw new ArgumentCommandLineException($"File extension '{extension}' is not supported.");
        }

        static Dictionary<string, string> CreateArgDictionary(string[] args) {
            if(args.Length < 2)
                throw new ArgumentCommandLineException("Expected two or more aguments.");
            Dictionary<string, string> argDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach(string arg in args) {
                string[] items = arg.Split(new char[] { ':' }, 2);
                if(items.Length < 2)
                    throw new ArgumentCommandLineException("A value should be specified after the colon.");
                argDictionary.Add(items[0], items[1]);
            }
            return argDictionary;
        }
        static Dictionary<string, string> CreateSubArg(Dictionary<string, string> argDictionary, string key) {
            string subArgumentsString;
            if(!argDictionary.TryGetValue(key, out subArgumentsString))
                return new Dictionary<string, string>();
            Dictionary<string, string> subArgDictionary = subArgumentsString
                .Split(';')
                .Select(x => x.Split(new[] { '=' }, 2))
                .ToDictionary(x => x[0], x => x.Length == 2 ? x[1] : null, StringComparer.OrdinalIgnoreCase);
            return subArgDictionary;
        }
        sealed class ConversionTraceListener : ConsoleTraceListener {
            readonly string reportName;
            public int Errors { get; private set; }
            public int Warnings { get; private set; }

            public ConversionTraceListener(string reportName) {
                this.reportName = reportName;
            }

            public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string message) {
                if(eventType == TraceEventType.Error || eventType == TraceEventType.Critical)
                    Errors++;
                if(eventType == TraceEventType.Warning)
                    Warnings++;
                string context = reportName;
#if Crystal
                context = CrystalConverter.CurrentReportContext ?? context;
#endif
                context = context.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029")
                    .Replace("[", "\\[").Replace("]", "\\]");
                context = string.Concat(context.Select(c => char.IsControl(c) ? "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture) : c.ToString()));
                bool first = true;
                foreach(string line in (message ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u0085', '\n').Replace('\u2028', '\n').Replace('\u2029', '\n').Split('\n')) {
                    WriteLine(first
                        ? string.Format(CultureInfo.InvariantCulture, "[Report: {0}] {1} {2}: {3} : {4}", context, source, eventType, id, line)
                        : string.Format(CultureInfo.InvariantCulture, "[Report: {0}] {1}", context, line));
                    first = false;
                }
            }

            public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string format, params object[] args) {
                TraceEvent(eventCache, source, eventType, id, args == null ? format : string.Format(CultureInfo.InvariantCulture, format, args));
            }

            public override void TraceData(TraceEventCache eventCache, string source, TraceEventType eventType, int id, object data) {
                TraceEvent(eventCache, source, eventType, id, data?.ToString());
            }

            public override void TraceData(TraceEventCache eventCache, string source, TraceEventType eventType, int id, params object[] data) {
                TraceEvent(eventCache, source, eventType, id, data == null ? null : string.Join(", ", data.Select(x => x?.ToString())));
            }
        }

        static ConversionTraceListener ConfigureTracer(string reportName) {
            var traceSource = XtraPrinting.Tracer.GetSource("DXperience.Reporting", SourceLevels.Error | SourceLevels.Warning);
            var listener = new ConversionTraceListener(reportName);
            traceSource.Listeners.Add(listener);
            return listener;
        }
        static void Converter_SubreportGenerated(string outputFile, CrystalConverterSubreportGeneratedEventArgs e, bool skipExisting, Dictionary<string, string> subreportFiles) {
            string subreportFile = GetSubreportFileName(outputFile, e.OriginalSubreportName, subreportFiles);
            SaveReport(e.SubReport, subreportFile, skipExisting);
            e.SubreportControl.ReportSourceUrl = subreportFile;
        }
        static string GetSubreportFileName(string outputFile, string originalName, Dictionary<string, string> subreportFiles) {
            outputFile = Path.GetFullPath(outputFile);
            string file;
            if(subreportFiles.TryGetValue(originalName, out file))
                return file;
            string baseName = Path.GetFileNameWithoutExtension(outputFile) + "_" + EscapeFileName(originalName);
            string directory = Path.GetDirectoryName(outputFile);
            string extension = Path.GetExtension(outputFile);
            file = Path.Combine(directory, baseName + extension);
            int suffix = 2;
            while(subreportFiles.Values.Contains(file, StringComparer.OrdinalIgnoreCase) || string.Equals(file, outputFile, StringComparison.OrdinalIgnoreCase))
                file = Path.Combine(directory, baseName + "_" + suffix++ + extension);
            subreportFiles.Add(originalName, file);
            return file;
        }
        static void SaveReport(XtraReport report, string outputFile, bool skipExisting) {
            if(skipExisting && File.Exists(outputFile))
                return;
            AddCarWiseMetadata(report);
            if(!skipExisting) {
                report.SaveLayoutToXml(outputFile);
                return;
            }
            string directory = Path.GetDirectoryName(Path.GetFullPath(outputFile));
            string tempFile = Path.Combine(directory, Path.GetRandomFileName());
            bool tempCreated = false;
            try {
                using(var stream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    tempCreated = true;
                    report.SaveLayoutToXml(stream);
                }
                try {
                    File.Move(tempFile, outputFile);
                } catch(IOException) {
                    if(!File.Exists(outputFile))
                        throw;
                }
            } finally {
                if(tempCreated && File.Exists(tempFile))
                    File.Delete(tempFile);
            }
        }
        static void AddCarWiseMetadata(XtraReport report) {
            var menuInfo = report.Parameters.Cast<Parameter>()
                .FirstOrDefault(x => string.Equals(x.Name, "MenuInfo", StringComparison.OrdinalIgnoreCase));
            if(menuInfo == null) {
                report.Parameters.Add(new Parameter {
                    Name = "MenuInfo",
                    Type = typeof(object),
                    Visible = false
                });
            } else {
                if(menuInfo.Name != "MenuInfo" || menuInfo.Type != typeof(object))
                    throw new InvalidOperationException("The existing MenuInfo parameter must be named 'MenuInfo' and have type System.Object.");
                menuInfo.Visible = false;
            }
            var references = report.ScriptReferences ?? new string[0];
            if(!references.Any(x => string.Equals(Path.GetFileName(x), "CarWise.DevCommon.dll", StringComparison.OrdinalIgnoreCase)))
                report.ScriptReferences = references.Concat(new[] { "CarWise.DevCommon.dll" }).ToArray();
        }
        static string EscapeFileName(string originalSubreportName) {
            foreach(char invalidChar in Path.GetInvalidFileNameChars())
                originalSubreportName = originalSubreportName.Replace(invalidChar, '_');
            return originalSubreportName;
        }
    }
    class ArgumentCommandLineException : ArgumentException {
        public ArgumentCommandLineException(string message)
            : base(message) {
        }
    }
}
