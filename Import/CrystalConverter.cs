#region DEMO_REMOVE

#if Crystal
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CrystalDecisions.CrystalReports.Engine;
using CrystalDecisions.ReportAppServer.CommonObjectModel;
using CrystalDecisions.Shared;
using DevExpress.Data.Filtering;
using DevExpress.DataAccess.ConnectionParameters;
using DevExpress.DataAccess.Sql;
using DevExpress.Drawing;
using DevExpress.Drawing.Internal;
using DevExpress.Drawing.Printing;
using DevExpress.XtraPrinting;
using DevExpress.XtraPrinting.Native;
using DevExpress.XtraReports.Design.Import.CrystalFormula;
using DevExpress.XtraReports.Native;
using DevExpress.XtraReports.Parameters;
using DevExpress.XtraReports.UI;
using Cr = CrystalDecisions.CrystalReports.Engine;
using CrData = CrystalDecisions.ReportAppServer.DataDefModel;
using CrReport = CrystalDecisions.ReportAppServer.ReportDefModel;

namespace DevExpress.XtraReports.Import {
    public class CrystalConverter : ExternalConverterBase {
        static readonly Regex integerDateFormulaPattern = new Regex(
            @"\A\s*(?:numberVar\s+(?<remainder>[a-z_]\w*)\s*:=\s*\{(?<column>[a-z_]\w*(?:\.[a-z_]\w*)+)\}" +
            @"|\(\s*if\s*\{(?<condition>[a-z_]\w*(?:\.[a-z_]\w*)+)\}\s*=\s*0\s*then\s*" +
            @"numberVar\s+(?<remainder>[a-z_]\w*)\s*:=\s*\{(?<column>[a-z_]\w*(?:\.[a-z_]\w*)+)\}\s*else\s*" +
            @"numberVar\s+\k<remainder>\s*:=\s*\{(?<elseColumn>[a-z_]\w*(?:\.[a-z_]\w*)+)\}\s*\))\s*;" +
            @"\s*numberVar\s+(?<year>[a-z_]\w*)\s*:=\s*Truncate\s*\(\s*\k<remainder>\s*/\s*10000\s*\)\s*;" +
            @"\s*\k<remainder>\s*:=\s*Truncate\s*\(\s*\k<remainder>\s*-\s*\k<year>\s*\*\s*10000\s*\)\s*;" +
            @"\s*numberVar\s+(?<month>[a-z_]\w*)\s*:=\s*Truncate\s*\(\s*\k<remainder>\s*/\s*100\s*\)\s*;" +
            @"\s*numberVar\s+(?<day>[a-z_]\w*)\s*:=\s*Truncate\s*\(\s*\k<remainder>\s*-\s*\(\s*\k<month>\s*\*\s*100\s*\)\s*\)\s*;" +
            @"\s*(?:if\s*\k<year>\s*=\s*0\s*then\s*date\s*\(\s*0\s*,\s*0\s*,\s*0\s*\)\s*else\s*" +
            @"if\s*\(\s*\k<month>\s*>\s*12\s*or\s*\k<month>\s*<\s*1\s*\)\s*then\s*date\s*\(\s*0\s*,\s*0\s*,\s*0\s*\)\s*else\s*" +
            @"if\s*\(\s*\k<day>\s*<\s*1\s*or\s*\k<day>\s*>\s*31\s*\)\s*then\s*date\s*\(\s*0\s*,\s*0\s*,\s*0\s*\)\s*else\s*)?" +
            @"date\s*\(\s*\k<year>\s*,\s*\k<month>\s*,\s*\k<day>\s*\)\s*;?\s*\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        static readonly Regex safeColumnNamePattern = new Regex(
            @"\A[a-zA-Z_][a-zA-Z0-9_.]*\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        static readonly Regex safeScriptNamePattern = new Regex(
            @"\A[a-zA-Z_][a-zA-Z0-9_]*\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        #region inner types
        class CrystalConnectionInfoEqualityComparer : IEqualityComparer<ConnectionInfo> {
            public static readonly CrystalConnectionInfoEqualityComparer Instance = new CrystalConnectionInfoEqualityComparer();

            public bool Equals(ConnectionInfo x, ConnectionInfo y) {
                return NameValuePairs2Equals(x.Attributes.Collection, y.Attributes.Collection);
            }

            public int GetHashCode(ConnectionInfo obj) {
                return 0;
            }

            static bool NameValuePairs2Equals(NameValuePairs2 x, NameValuePairs2 y) {
                if(x.Count != y.Count) {
                    return false;
                }
                foreach(NameValuePair2 xItem in x) {
                    var value = y.Lookup(xItem.Name);
                    var xDbConnectionAttributes = xItem.Value as DbConnectionAttributes;
                    var yDbConnectionAttributes = value as DbConnectionAttributes;

                    if(xDbConnectionAttributes != null && yDbConnectionAttributes != null) {
                        if(NameValuePairs2Equals(xDbConnectionAttributes.Collection, yDbConnectionAttributes.Collection)) {
                            continue;
                        } else {
                            return false;
                        }
                    }
                    if(value == null || !value.Equals(xItem.Value)) {
                        return false;
                    }
                }
                return true;
            }
        }

        static class CrystalTypeConverter {
            public static TextAlignment GetTextAlignment(Alignment align) {
                switch(align) {
                    case Alignment.HorizontalCenterAlign:
                        return TextAlignment.TopCenter;
                    case Alignment.Justified:
                        return TextAlignment.TopJustify;
                    case Alignment.RightAlign:
                        return TextAlignment.TopRight;
                    default:
                        return TextAlignment.TopLeft;
                }
            }

            public static DXPaperKind GetPaperKind(CrystalDecisions.Shared.PaperSize paperSize) {
                switch(paperSize) {
                    case CrystalDecisions.Shared.PaperSize.Paper10x14:
                        return DXPaperKind.Standard10x14;
                    case CrystalDecisions.Shared.PaperSize.Paper11x17:
                        return DXPaperKind.Standard11x17;
                    case CrystalDecisions.Shared.PaperSize.PaperA4:
                        return DXPaperKind.A4;
                    case CrystalDecisions.Shared.PaperSize.PaperA4Small:
                        return DXPaperKind.A4Small;
                    case CrystalDecisions.Shared.PaperSize.PaperA5:
                        return DXPaperKind.A5;
                    case CrystalDecisions.Shared.PaperSize.PaperB4:
                        return DXPaperKind.B4;
                    case CrystalDecisions.Shared.PaperSize.PaperB5:
                        return DXPaperKind.B5;
                    case CrystalDecisions.Shared.PaperSize.PaperCsheet:
                        return DXPaperKind.CSheet;
                    case CrystalDecisions.Shared.PaperSize.PaperDsheet:
                        return DXPaperKind.DSheet;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelope10:
                        return DXPaperKind.Number10Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelope11:
                        return DXPaperKind.Number11Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelope12:
                        return DXPaperKind.Number12Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelope14:
                        return DXPaperKind.Number14Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelope9:
                        return DXPaperKind.Number9Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeB4:
                        return DXPaperKind.B4Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeB5:
                        return DXPaperKind.B5Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeB6:
                        return DXPaperKind.B6Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeC3:
                        return DXPaperKind.C3Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeC4:
                        return DXPaperKind.C4Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeC5:
                        return DXPaperKind.C5Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeC6:
                        return DXPaperKind.C6Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeC65:
                        return DXPaperKind.C65Envelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeDL:
                        return DXPaperKind.DLEnvelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeItaly:
                        return DXPaperKind.ItalyEnvelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEnvelopeMonarch:
                        return DXPaperKind.MonarchEnvelope;
                    case CrystalDecisions.Shared.PaperSize.PaperEsheet:
                        return DXPaperKind.ESheet;
                    case CrystalDecisions.Shared.PaperSize.PaperExecutive:
                        return DXPaperKind.Executive;
                    case CrystalDecisions.Shared.PaperSize.PaperFanfoldLegalGerman:
                        return DXPaperKind.GermanLegalFanfold;
                    case CrystalDecisions.Shared.PaperSize.PaperFanfoldStdGerman:
                        return DXPaperKind.GermanStandardFanfold;
                    case CrystalDecisions.Shared.PaperSize.PaperFanfoldUS:
                        return DXPaperKind.USStandardFanfold;
                    case CrystalDecisions.Shared.PaperSize.PaperFolio:
                        return DXPaperKind.Folio;
                    case CrystalDecisions.Shared.PaperSize.PaperLedger:
                        return DXPaperKind.Ledger;
                    case CrystalDecisions.Shared.PaperSize.PaperLegal:
                        return DXPaperKind.Legal;
                    case CrystalDecisions.Shared.PaperSize.PaperLetter:
                        return DXPaperKind.Letter;
                    case CrystalDecisions.Shared.PaperSize.PaperLetterSmall:
                        return DXPaperKind.LetterSmall;
                    case CrystalDecisions.Shared.PaperSize.PaperNote:
                        return DXPaperKind.Note;
                    case CrystalDecisions.Shared.PaperSize.PaperQuarto:
                        return DXPaperKind.Quarto;
                    case CrystalDecisions.Shared.PaperSize.PaperStatement:
                        return DXPaperKind.Statement;
                    case CrystalDecisions.Shared.PaperSize.PaperTabloid:
                        return DXPaperKind.Tabloid;
                    default:
                        return DXPaperKind.Custom;
                };
            }

            public static Type GetBandTypeByAreaSectionKind(AreaSectionKind areaSectionKind, bool excludeGroups = false) {
                switch(areaSectionKind) {
                    case AreaSectionKind.ReportHeader:
                        return typeof(ReportHeaderBand);
                    case AreaSectionKind.PageHeader:
                        return typeof(PageHeaderBand);
                    case AreaSectionKind.GroupHeader:
                        return excludeGroups ? null : typeof(GroupHeaderBand);
                    case AreaSectionKind.Detail:
                        return typeof(DetailBand);
                    case AreaSectionKind.GroupFooter:
                        return excludeGroups ? null : typeof(GroupFooterBand);
                    case AreaSectionKind.PageFooter:
                        return typeof(PageFooterBand);
                    case AreaSectionKind.ReportFooter:
                        return typeof(ReportFooterBand);
                    default:
                        return null;
                };
            }

            public static DXDashStyle GetLineStyle(LineStyle style) {
                switch(style) {
                    case LineStyle.DotLine:
                        return DXDashStyle.DashDot;
                    case LineStyle.DashLine:
                        return DXDashStyle.Dash;
                    default:
                        return DXDashStyle.Solid;
                }
            }

            public static Type GetXRParameterType(FieldValueType kind, string parameterName) {
                switch(kind) {
                    case FieldValueType.BooleanField:
                        return typeof(bool);
                    case FieldValueType.CurrencyField:
                        return typeof(decimal);
                    case FieldValueType.DateField:
                    case FieldValueType.DateTimeField:
                    case FieldValueType.TimeField:
                        return typeof(DateTime);
                    case FieldValueType.NumberField:
                        return typeof(double);
                    case FieldValueType.StringField:
                        return typeof(string);
                    default:
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_ParameterType_NotSupported_Format, parameterName));
                        return typeof(string);
                }
            }

            public static bool TryConvertSummaryFunc(SummaryOperation crystalSummaryOperation, bool useRunningSummary, out SummaryFunc summaryFunc) {
                summaryFunc = default(SummaryFunc);
                switch(crystalSummaryOperation) {
                    case SummaryOperation.Average:
                        summaryFunc = SummaryFunc.Avg;
                        break;
                    case SummaryOperation.Count:
                        summaryFunc = SummaryFunc.Count;
                        break;
                    case SummaryOperation.DistinctCount:
                        summaryFunc = SummaryFunc.DCount;
                        break;
                    case SummaryOperation.Maximum:
                        summaryFunc = SummaryFunc.Max;
                        break;
                    case SummaryOperation.Median:
                        summaryFunc = SummaryFunc.Median;
                        break;
                    case SummaryOperation.Minimum:
                        summaryFunc = SummaryFunc.Min;
                        break;
                    case SummaryOperation.PopStandardDeviation:
                        summaryFunc = SummaryFunc.StdDevP;
                        break;
                    case SummaryOperation.PopVariance:
                        summaryFunc = SummaryFunc.VarP;
                        break;
                    case SummaryOperation.SampleVariance:
                        summaryFunc = SummaryFunc.Var;
                        break;
                    case SummaryOperation.SampleStandardDeviation:
                        summaryFunc = SummaryFunc.StdDev;
                        break;
                    case SummaryOperation.Sum:
                        summaryFunc = useRunningSummary ? SummaryFunc.RunningSum : SummaryFunc.Sum;
                        break;
                    default:
                        return false;
                }
                return true;
            }

            public static FieldType ConvertToFieldType(FieldValueType crystalFieldValueType) {
                switch(crystalFieldValueType) {
                    case FieldValueType.BitmapField:
                    case FieldValueType.BlobField:
                    case FieldValueType.IconField:
                    case FieldValueType.PictureField:
                        return FieldType.Byte;
                    case FieldValueType.BooleanField:
                        return FieldType.Boolean;
                    case FieldValueType.CurrencyField:
                        return FieldType.Decimal;
                    case FieldValueType.DateField:
                    case FieldValueType.DateTimeField:
                    case FieldValueType.TimeField:
                        return FieldType.DateTime;
                    case FieldValueType.Int16sField:
                    case FieldValueType.Int16uField:
                        return FieldType.Int16;
                    case FieldValueType.Int32sField:
                    case FieldValueType.Int32uField:
                        return FieldType.Int32;
                    case FieldValueType.NumberField:
                        return FieldType.Double;
                    case FieldValueType.Int8sField:
                    case FieldValueType.Int8uField:
                        return FieldType.Byte;
                    case FieldValueType.PersistentMemoField:
                    case FieldValueType.StringField:
                    case FieldValueType.TransientMemoField:
                        return FieldType.String;
                    case FieldValueType.UnknownField:
                    case FieldValueType.SameAsInputField:
                    case FieldValueType.ChartField:
                    case FieldValueType.OleField:
                    default:
                        return FieldType.None;
                }
            }

            public static Type ConvertToType(FieldValueType crystalFieldValueType) {
                switch(crystalFieldValueType) {
                    case FieldValueType.BitmapField:
                    case FieldValueType.BlobField:
                    case FieldValueType.IconField:
                    case FieldValueType.PictureField:
                        return typeof(byte[]);
                    case FieldValueType.BooleanField:
                        return typeof(bool);
                    case FieldValueType.CurrencyField:
                        return typeof(decimal);
                    case FieldValueType.DateField:
                    case FieldValueType.DateTimeField:
                    case FieldValueType.TimeField:
                        return typeof(DateTime);
                    case FieldValueType.Int16sField:
                        return typeof(short);
                    case FieldValueType.Int16uField:
                        return typeof(ushort);
                    case FieldValueType.Int32sField:
                        return typeof(int);
                    case FieldValueType.Int32uField:
                        return typeof(uint);
                    case FieldValueType.NumberField:
                        return typeof(double);
                    case FieldValueType.Int8sField:
                        return typeof(sbyte);
                    case FieldValueType.Int8uField:
                        return typeof(byte);
                    case FieldValueType.PersistentMemoField:
                    case FieldValueType.StringField:
                    case FieldValueType.TransientMemoField:
                        return typeof(string);
                    case FieldValueType.UnknownField:
                    case FieldValueType.SameAsInputField:
                    case FieldValueType.ChartField:
                    case FieldValueType.OleField:
                    default:
                        return typeof(string);
                }
            }

            public static ConditionType ConvertToConditionType(CrData.CrTableJoinTypeEnum joinType) {
                switch(joinType) {
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeEqualJoin:
                        return ConditionType.Equal;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeGreaterOrEqualJoin:
                        return ConditionType.GreaterOrEqual;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeGreaterThanJoin:
                        return ConditionType.Greater;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeLessOrEqualJoin:
                        return ConditionType.LessOrEqual;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeLessThanJoin:
                        return ConditionType.Less;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeNotEqualJoin:
                        return ConditionType.NotEqual;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeOuterJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeAdvance:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeLeftOuterJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeRightOuterJoin:
                    default:
                        return ConditionType.Equal;
                }
            }
            public static SqlJoinType ConvertToJoinType(CrData.CrTableJoinTypeEnum joinType) {
                switch(joinType) {
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeLeftOuterJoin:
                        return SqlJoinType.LeftOuter;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeEqualJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeGreaterOrEqualJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeGreaterThanJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeLessOrEqualJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeLessThanJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeNotEqualJoin:
                        return SqlJoinType.Inner;
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeOuterJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeRightOuterJoin:
                    case CrData.CrTableJoinTypeEnum.crTableJoinTypeAdvance:
                    default:
                        return SqlJoinType.Inner;
                }
            }
        }

        static class Interop {
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct PictureObjectStruct {
                public short StructSize;
                public short Unknown2;
                public IntPtr Handle;
                public int Length;
            }

            [DllImport("crpe32.dll", EntryPoint = "PEOpenPrintJob")]
            public static extern short OpenPrintJob(string name);

            [DllImport("crpe32.dll", EntryPoint = "PEGetNthObjectInSection")]
            public static extern int GetNthObjectInSection(short reportId, short sectionCode, short elementIndex);

            [DllImport("crpe32.dll", EntryPoint = "PEClosePrintJob")]
            public static extern void ClosePrintJob(short reportId);

            [DllImport("crpe32.dll", CharSet = CharSet.Unicode, EntryPoint = "PEGetPictureObjectInfo")]
            public static extern bool GetPictureObjectInfo(short reportId, int pictureId, ref PictureObjectStruct info);
        }

        static class PrintHelper {
            public static byte[] GetPrintedBmp(string crystalReportFileName, CrReport.ISCRReportObject pictureObject, short indexOnSection) {
                short reportId = Interop.OpenPrintJob(crystalReportFileName);
                if(reportId == 0)
                    return null;
                try {
                    int nthObjectInSection = Interop.GetNthObjectInSection(reportId, (short)pictureObject.SectionCode, indexOnSection);
                    var pictureObjectStruct = new Interop.PictureObjectStruct {
                        StructSize = (short)Marshal.SizeOf<Interop.PictureObjectStruct>()
                    };
                    if(!Interop.GetPictureObjectInfo(reportId, nthObjectInSection, ref pictureObjectStruct) ||
                        pictureObjectStruct.Handle == IntPtr.Zero || pictureObjectStruct.Length < 40 ||
                        pictureObjectStruct.Length > 64 * 1024 * 1024)
                        return null;
                    const int bmpHeaderSize = 14;
                    byte[] bmpArray = new byte[bmpHeaderSize + pictureObjectStruct.Length];
                    Marshal.Copy(pictureObjectStruct.Handle, bmpArray, bmpHeaderSize, pictureObjectStruct.Length);
                    PopulateBmpData(bmpArray, bmpHeaderSize);
                    return bmpArray;
                } finally {
                    Interop.ClosePrintJob(reportId);
                }
            }

            static void PopulateBmpData(byte[] bmpData, int bmpHeaderSize) {
                int index = 0;
                bmpData[index++] = (byte)'B';
                bmpData[index++] = (byte)'M';
                index = WriteInt32(bmpData, index, bmpData.Length);
                index += 4;
                int size = BitConverter.ToInt32(bmpData, bmpHeaderSize);
                WriteInt32(bmpData, index, bmpHeaderSize + size);
            }

            public static int WriteInt32(byte[] data, int offset, int value) {
                data[offset] = (byte)value;
                data[offset + 1] = (byte)(value >> 8);
                data[offset + 2] = (byte)(value >> 16);
                data[offset + 3] = (byte)(value >> 24);
                return offset + 4;
            }
        }

        internal static class ExpressionFactory {
            public static string CreateExpression(string crystalFormula, Dictionary<string, string> columnsMap, Func<string, CalculatedField> getCalculatedFieldByFormula, string calculatedFieldName, string dataMember, out Formula formula, Action stringVariablesRewritten = null, ICollection<string> sharedNumberVars = null) {
                formula = null;
                crystalFormula = crystalFormula?.Trim();
                if(string.IsNullOrEmpty(crystalFormula))
                    return string.Empty;
                string result;
                if(TryGetSimpleBindingPath(crystalFormula, columnsMap, getCalculatedFieldByFormula, calculatedFieldName, dataMember, out result))
                    return result;
                if(FormulaVariables.HasSharedNumberVar(crystalFormula, sharedNumberVars)) {
                    formula = null;
                    return CreateNotSupportedExpression(crystalFormula);
                }
                string rewritten = FormulaVariables.Rewrite(crystalFormula, sharedNumberVars);
                if(rewritten != null) {
                    List<string> columns = FormulaVariables.GetColumns(rewritten);
                    if(columns == null)
                        rewritten = null;
                    else
                        stringVariablesRewritten?.Invoke();
                }
                formula = ParseFormula(rewritten ?? crystalFormula, calculatedFieldName);
                return CreateNotSupportedExpression(crystalFormula);
            }
            static string CreateNotSupportedExpression(string crystalFormula) {
                return string.Format("Iif(True, '{0}', '{1}')", FormulaParser.NotSupportedStub, crystalFormula.Replace("'", "''"));
            }
            static bool StringHasSingleChar(string value, char searchChar) {
                return CountChars(value, searchChar) == 1;
            }
            static bool IsSimpleBindingPath(string crystalFormula) {
                return crystalFormula.Length > 2
                    && crystalFormula[0] == '{'
                    && crystalFormula[crystalFormula.Length - 1] == '}'
                    && StringHasSingleChar(crystalFormula, '{')
                    && StringHasSingleChar(crystalFormula, '}');
            }
            static bool TryGetSimpleBindingPath(string crystalFormula, Dictionary<string, string> columnsMap, Func<string, CalculatedField> getCalculatedFieldByFormula, string calculatedFieldName, string dataMember, out string result) {
                if(!IsSimpleBindingPath(crystalFormula)) {
                    result = null;
                    return false;
                }
                result = crystalFormula.Substring(1, crystalFormula.Length - 2);
                string mappedColumn;
                if(columnsMap.TryGetValue(result, out mappedColumn))
                    result = mappedColumn;
                else if(result.Length > 1 && result[0] == '@') {
                    string formulaName = result.Substring(1);
                    CalculatedField calculatedField = getCalculatedFieldByFormula(result.Substring(1));
                    if(calculatedField == null)
                        throw new FormulaParserException(string.Format(Messages.Warning_CalculatedField_FormulaNotFound_Format, formulaName, calculatedFieldName));
                    result = calculatedField.Name;
                }
                if(result.StartsWith(dataMember + "."))
                    result = result.Substring(dataMember.Length + 1);
                return true;
            }
            static Formula ParseFormula(string crystalFormula, string calculatedFieldName) {
                using(var reader = new StringReader(crystalFormula)) {
                    var lexer = new FormulaLexer(reader);
                    try {
                        var comparison = IsCaseInsensitiveDriveFormula(crystalFormula) ?
                            StringMembershipComparison.CaseInsensitive : StringMembershipComparison.Unknown;
                        Formula formula = FormulaParser.ParseWithStringMembershipComparison(
                            lexer,
                            comparison,
                            CrystalConverter.UnrecognizedFunctionBehavior == UnrecognizedFunctionBehavior.Ignore,
                            x => Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_CalculatedField_UncategorizedFunction_Format, x, calculatedFieldName)));
                        return formula;
                    } catch(Exception e) {
                        string message = AugmentExceptionText(calculatedFieldName, e.Message, crystalFormula, lexer.Line, lexer.Col, lexer.Position);
                        if(!(e is FormulaParserException))
                            message += Environment.NewLine + e.ToString();
                        Tracer.TraceError(NativeSR.TraceSource, message);
                        return null;
                    }
                }
            }
            static bool IsCaseInsensitiveDriveFormula(string text) {
                return Regex.IsMatch(text,
                    @"\A\s*If\s+' aut'\s+in\s+\{LeaseOfferteAuto\.cAutoOmschrijving\}\s+then\s+'Automaat'\s*else\s+'Handgeschakeld'\s*;?\s*\z",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }
            static string AugmentExceptionText(string calculatedFieldName, string exceptionMessage, string failedQuery, int failedLine, int failedCol, int failedPosition) {
                string grammarCatchAllErrorMessage = "Parser error at calculated field '{0}' line {1}, character {2}: '{3}'" + Environment.NewLine + "{4}" + Environment.NewLine;
                string malformedQuery = failedQuery;
                try {
                    malformedQuery = malformedQuery.Substring(0, failedPosition) + DevExpress.Data.Filtering.Exceptions.FilteringExceptionsText.ErrorPointer + malformedQuery.Substring(failedPosition);
                } catch { }
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, grammarCatchAllErrorMessage, calculatedFieldName, failedLine, failedCol, exceptionMessage, malformedQuery);
            }
            internal static int CountChars(string text, char ch) {
                int result = 0;
                foreach(char textChar in text)
                    if(textChar == ch)
                        result++;
                return result;
            }
        }
        #endregion

        public static UnrecognizedFunctionBehavior UnrecognizedFunctionBehavior { get; set; } = UnrecognizedFunctionBehavior.InsertWarning;
        public static bool DefaultSelectFullTableSchema { get; set; } = false;
        public static string FilterString { get { return "Crystal Reports (*.rpt)|*.rpt"; } }
        static readonly char[] DotSeparator = { '.' };
        [ThreadStatic]
        static string currentReportContext;
        internal static string CurrentReportContext { get { return currentReportContext; } }
        bool convertNullFieldToDefault;
        bool convertOtherNullsToDefault;
        bool nullOptionsKnown;
        bool warnedAboutStringNullDefaults;

        static CrystalConverter() {
            SubscribeAssemblyResolveEventStatic("CrystalDecisions.");
        }

        public CrystalConverter() {
        }

        public bool? SelectFullTableSchema { get; set; }
        public event CrystalConverterSubreportGeneratedHandler SubreportGenerated;

        readonly Dictionary<string, Band> bandsByOriginalNames = new Dictionary<string, Band>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Parameter> parametersByOriginalNames = new Dictionary<string, Parameter>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Tuple<SqlDataSource, SqlQuery>> sqlQueriesByCrystalTableNames = new Dictionary<string, Tuple<SqlDataSource, SqlQuery>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Tuple<CalculatedField, Formula>> calculatedFieldsByFormulae = new Dictionary<string, Tuple<CalculatedField, Formula>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> sqlSelectQueryColumnsByCrystalTableColumns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> formulaColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> sharedNumberVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<SqlQuery, object> crystalStoredProceduresByStoredProcQueries = new Dictionary<SqlQuery, object>(); // Value=CrData.ISCRProcedure; do not use types from CrystalDecisions.*.dll assemblies in the class fields
        readonly List<Action> onEnd = new List<Action>();
        readonly Dictionary<string, string> dateGroupingFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        sealed class SubreportLink {
            public string MainReportFieldName;
            public string LinkedParameterName;
        }
        readonly Dictionary<string, List<SubreportLink>> subreportLinks = new Dictionary<string, List<SubreportLink>>(StringComparer.Ordinal);
        readonly Dictionary<string, FieldValueType> embeddedFieldTypes = new Dictionary<string, FieldValueType>(StringComparer.OrdinalIgnoreCase);
        CultureInfo sourceCulture;

        ConversionResult Convert(ReportDocument crystalReport) {
            PerformConversion(() => ConvertInternalCore(crystalReport));
            return new ConversionResult(TargetReport, SourceReport);
        }

        protected override void ConvertInternal(string fileName) {
            var crystalReport = new ReportDocument();
            try {
                crystalReport.Load(fileName);
            } catch {
                Tracer.TraceInformation(NativeSR.TraceSource, Messages.Information_CompletedWithError);
                throw;
            }
            ConvertInternalCore(crystalReport);
        }

        void ConvertInternalCore(ReportDocument crystalReport) {
            string previousContext = currentReportContext;
            string reportName = crystalReport.IsSubreport ? crystalReport.Name : Path.GetFileName(crystalReport.FilePath);
            currentReportContext = previousContext == null ? reportName : previousContext + " > " + reportName;
            bool hasException = false;
            try {
                Tracer.TraceInformation(NativeSR.TraceSource, Messages.Information_Started);
                nullOptionsKnown = !crystalReport.IsSubreport;
                if(nullOptionsKnown) {
                    convertNullFieldToDefault = crystalReport.ReportOptions.ConvertNullFieldToDefault;
                    convertOtherNullsToDefault = crystalReport.ReportOptions.ConvertOtherNullsToDefault;
                }
                warnedAboutStringNullDefaults = false;
                bandsByOriginalNames.Clear();
                parametersByOriginalNames.Clear();
                sqlQueriesByCrystalTableNames.Clear();
                calculatedFieldsByFormulae.Clear();
                sqlSelectQueryColumnsByCrystalTableColumns.Clear();
                formulaColumns.Clear();
                sharedNumberVars.Clear();
                dateGroupingFields.Clear();
                subreportLinks.Clear();
                embeddedFieldTypes.Clear();
                crystalStoredProceduresByStoredProcQueries.Clear();
                onEnd.Clear();

                string filePath = !crystalReport.IsSubreport ? crystalReport.FilePath : string.Empty;
                if(!crystalReport.IsSubreport) {
                    sourceCulture = null;
                    int locale = (int)crystalReport.ReportClientDocument.PreferredViewingLocaleID;
                    if(locale != 1024 && locale != 2048) {
                        try { sourceCulture = CultureInfo.GetCultureInfo(locale); } catch(CultureNotFoundException) { }
                    }
                }
                TargetReport.ReportUnit = ReportUnit.HundredthsOfAnInch;
                TargetReport.Name = crystalReport.Name;

                CollectSharedNumberVars(crystalReport.DataDefinition.FormulaFields);
                CollectFormulaColumns(crystalReport.DataDefinition.FormulaFields);
                CollectLinkColumns(crystalReport);
                CollectTextColumns(crystalReport);
                GenerateDataSources(crystalReport.Database, filePath);
                IEnumerable<ParameterFieldDefinition> crystalParameters = crystalReport.DataDefinition.ParameterFields.Cast<ParameterFieldDefinition>();
                if(!crystalReport.IsSubreport) {
                    List<string> subReportNames = crystalReport.Subreports.Cast<ReportDocument>().Select(x => x.Name).ToList();
                    crystalParameters = crystalParameters.Where(x => !subReportNames.Contains(x.ReportName)).ToList();
                }
                ConvertReportParameters(crystalParameters, crystalReport.Database.Tables);
                AddApplicationParameters(crystalReport.DataDefinition.FormulaFields.Cast<FormulaFieldDefinition>().Select(x => x.Text));
                AssignStoredProcedureParameters();
                ConvertCalculatedFields(crystalReport.DataDefinition.FormulaFields);
                PostConvertCalculatedFields();
                if(crystalReport.IsSubreport)
                    ConvertSubreportSelection(crystalReport.RecordSelectionFormula);
                ConvertGroups(crystalReport);
                if(!crystalReport.IsSubreport)
                    ConvertPageSettings(crystalReport.PrintOptions);
                ISupportInitialize supportInit = TargetReport;
                supportInit.BeginInit();
                try {
                    ConvertAreas(crystalReport.ReportDefinition.Areas, filePath);
                    onEnd.ForEach(x => x());
                } finally {
                    supportInit.EndInit();
                }
            } catch(Exception ex) {
                hasException = true;
                Tracer.TraceError(NativeSR.TraceSource, "Report conversion failed: " + ex);
                throw;
            } finally {
                try {
                    Tracer.TraceInformation(NativeSR.TraceSource, hasException ? Messages.Information_CompletedWithError : Messages.Information_Completed);
                } finally {
                    currentReportContext = previousContext;
                }
            }
        }

        void GenerateDataSources(Database crystalDatabase, string originalReportPath = null) {
            SqlDataSource[] sqlDataSources = crystalDatabase.Tables
                .Cast<Cr.Table>()
                .GroupBy(x => x.LogOnInfo.ConnectionInfo, CrystalConnectionInfoEqualityComparer.Instance)
                .Select(x => GenerateSqlDataSource(x.Key, x, crystalDatabase.Links, originalReportPath))
                .Where(x => x != null)
                .ToArray();
            TargetReport.ComponentStorage.AddRange(sqlDataSources);
            SqlDataSource firstDataSource = sqlDataSources.FirstOrDefault();
            if(sqlDataSources.Length > 1)
                Tracer.TraceWarning(NativeSR.TraceSource, Messages.Warning_DataSource_Limitation);
            TargetReport.DataSource = firstDataSource;
            TargetReport.DataMember = firstDataSource?.Queries.FirstOrDefault()?.Name ?? string.Empty;
        }

        SqlDataSource GenerateSqlDataSource(ConnectionInfo connection, IEnumerable<Cr.Table> crystalTables, TableLinks crystalTableLinks, string originalReportPath = null) {
            DataConnectionParametersBase dataConnectionParameters = GenerateConnectionParameters(connection, originalReportPath);
            if(dataConnectionParameters == null)
                return null;
            var sqlDataSource = new SqlDataSource(dataConnectionParameters);
            NamingMapper.GenerateAndAssignXRControlName(sqlDataSource, connection.DatabaseName);
            var schemaProvider = new FieldListResultSchemaProvider(sqlDataSource.Name);
            var crystalTablesList = crystalTables.ToList();
            foreach(Cr.Table crystalTable in crystalTablesList)
                sqlQueriesByCrystalTableNames[crystalTable.Name] = Tuple.Create(sqlDataSource, (SqlQuery)null);
            Dictionary<SqlQuery, Tuple<Dictionary<string, Type>, Cr.Table>> queryDefinitions = GenerateQueryDefinitions(crystalTablesList, crystalTableLinks);
            foreach(KeyValuePair<SqlQuery, Tuple<Dictionary<string, Type>, Cr.Table>> queryDefinition in queryDefinitions) {
                Tuple<Dictionary<string, Type>, Cr.Table> dataSourceQueryDefinition = queryDefinition.Value;
                SqlQuery sqlQuery = queryDefinition.Key;
                if(dataSourceQueryDefinition.Item2 != null)
                    sqlQueriesByCrystalTableNames[dataSourceQueryDefinition.Item2.Name] = Tuple.Create(sqlDataSource, sqlQuery);
                schemaProvider.AddView(sqlQuery.Name, dataSourceQueryDefinition.Item1);
                sqlDataSource.Queries.Add(sqlQuery);
            }
            sqlDataSource.ResultSchemaSerializable = schemaProvider.GetResultSchemaSerializable();
            return sqlDataSource;
        }

        Dictionary<SqlQuery, Tuple<Dictionary<string, Type>, Cr.Table>> GenerateQueryDefinitions(List<Cr.Table> crystalTables, TableLinks crystalTableLinks = null, Func<Cr.Table, DatabaseFieldDefinition, bool> columnsFilter = null) {
            var result = new Dictionary<SqlQuery, Tuple<Dictionary<string, Type>, Cr.Table>>();
            Cr.Table singleCrystalTable = crystalTables.Count == 1 ? crystalTables[0] : null;
            string singleCrystalTableOriginalName = singleCrystalTable?.Location;
            var selectQuery = new SelectQuery {
                Name = NamingMapper.GenerateSafeName<SelectQuery>(singleCrystalTableOriginalName)
            };
            var selectQueryColumns = new Dictionary<string, Type>();
            var selectQueryDisplayColumnNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var selectQueryCrystalTableList = new List<Cr.Table>();
            foreach(Cr.Table crystalTable in crystalTables) {
                var rasTable = GetRasObject<CrystalDecisions.ReportAppServer.DataDefModel.ISCRTable>(crystalTable);
                if(rasTable.ClassName == "CrystalReports.Procedure" || rasTable.ClassName == "CrystalReports.CommandTable") {
                    if(singleCrystalTable == null)
                        Tracer.TraceWarning(NativeSR.TraceSource, Messages.Warning_DataSourceSP_Limitation);
                    Tuple<SqlQuery, Dictionary<string, Type>> spQueryDefinition = GenerateStoredProcQueryDefinition(crystalTable, columnsFilter);
                    result.Add(spQueryDefinition.Item1, Tuple.Create(spQueryDefinition.Item2, crystalTable));
                } else {
                    FillSelectQueryDefinition(selectQuery, selectQueryColumns, selectQueryDisplayColumnNames, crystalTable, columnsFilter);
                    selectQueryCrystalTableList.Add(crystalTable);
                }
            }
            if(selectQuery.Tables.Count > 0) {
                if(crystalTableLinks != null) {
                    foreach(TableLink crystalTableLink in crystalTableLinks) {
                        DataAccess.Sql.Table parentTable = selectQuery.Tables.FirstOrDefault(x => x.ActualName == crystalTableLink.SourceTable.Name);
                        DataAccess.Sql.Table nestedTable = selectQuery.Tables.FirstOrDefault(x => x.ActualName == crystalTableLink.DestinationTable.Name);
                        if(parentTable != null && nestedTable != null) {
                            var rasTableLink = GetRasObject<CrystalDecisions.ReportAppServer.DataDefModel.ISCRTableLink>(crystalTableLink);
                            SqlJoinType joinType = CrystalTypeConverter.ConvertToJoinType(rasTableLink.JoinType);
                            RelationColumnInfo[] relationColumnInfo = GenerateRelationColumnInfo(
                                crystalTableLink.SourceFields,
                                crystalTableLink.DestinationFields,
                                CrystalTypeConverter.ConvertToConditionType(rasTableLink.JoinType));
                            selectQuery.AddRelation(parentTable, nestedTable, joinType, relationColumnInfo);
                        }
                    }
                }
                Cr.Table singleSelectQueryCrystalTable = selectQueryCrystalTableList.Count == 1 ? selectQueryCrystalTableList[0] : null;
                result.Add(selectQuery, Tuple.Create(selectQueryColumns, singleSelectQueryCrystalTable));
            }
            return result;
        }

        void FillSelectQueryDefinition(SelectQuery selectQuery, Dictionary<string, Type> selectQueryColumns, HashSet<string> selectQueryDisplayColumnNames, Cr.Table crystalTable, Func<Cr.Table, DatabaseFieldDefinition, bool> columnsFilter = null) {
            DataAccess.Sql.Table table = selectQuery.AddTable(crystalTable.Location);
            table.Alias = crystalTable.Name;
            foreach(DatabaseFieldDefinition crystalTableColumn in crystalTable.Fields) {
                if(columnsFilter?.Invoke(crystalTable, crystalTableColumn) == false
                    || (columnsFilter == null && !SelectFullTableSchema.GetValueOrDefault(DefaultSelectFullTableSchema)
                        && crystalTableColumn.UseCount == 0 && !formulaColumns.Contains(crystalTable.Name + "." + crystalTableColumn.Name)))
                    continue;
                string dispayColumnName = crystalTableColumn.Name;
                string crystalColumnAlias = null;
                if(selectQueryDisplayColumnNames.Contains(dispayColumnName)) {
                    string baseAlias = crystalTableColumn.TableName + "_" + crystalTableColumn.Name;
                    crystalColumnAlias = baseAlias;
                    int suffix = 2;
                    while(selectQueryDisplayColumnNames.Contains(crystalColumnAlias))
                        crystalColumnAlias = baseAlias + suffix++;
                    dispayColumnName = crystalColumnAlias;
                }
                selectQuery.SelectColumn(table, crystalTableColumn.Name, crystalColumnAlias);
                selectQueryColumns.Add(dispayColumnName, CrystalTypeConverter.ConvertToType(crystalTableColumn.ValueType));
                selectQueryDisplayColumnNames.Add(dispayColumnName);
                string crystalBindingPath = crystalTable.Name + "." + crystalTableColumn.Name;
                if(!sqlSelectQueryColumnsByCrystalTableColumns.ContainsKey(crystalBindingPath))
                    sqlSelectQueryColumnsByCrystalTableColumns.Add(crystalBindingPath, selectQuery.Name + "." + dispayColumnName);
            }
        }

        Tuple<SqlQuery, Dictionary<string, Type>> GenerateStoredProcQueryDefinition(Cr.Table crystalTable, Func<Cr.Table, DatabaseFieldDefinition, bool> columnsFilter = null) {
            var rasProcedure = GetRasObject<CrData.ISCRProcedure>(crystalTable);
            SqlQuery result = rasProcedure.ClassName == "CrystalReports.CommandTable"
                ? (SqlQuery)new CustomSqlQuery {
                    Sql = ((CrData.ISCRCommandTable)rasProcedure).CommandText
                }
                : new StoredProcQuery {
                    StoredProcName = crystalTable.Location.Split(new[] { ';' }, 2)[0]
                };
            result.Name = NamingMapper.GenerateSafeName<SqlQuery>(crystalTable.Name);
            crystalStoredProceduresByStoredProcQueries.Add(result, rasProcedure);
            var columns = new Dictionary<string, Type>();
            foreach(DatabaseFieldDefinition crystalTableColumn in crystalTable.Fields) {
                if(columnsFilter != null && !columnsFilter(crystalTable, crystalTableColumn))
                    continue;
                string dispayColumnName = crystalTableColumn.Name;
                columns.Add(dispayColumnName, CrystalTypeConverter.ConvertToType(crystalTableColumn.ValueType));
                sqlSelectQueryColumnsByCrystalTableColumns[crystalTable.Name + "." + crystalTableColumn.Name] = result.Name + "." + dispayColumnName;
            }
            return Tuple.Create(result, columns);
        }

        string GenerateDataMember(SqlDataSource sqlDataSource, Cr.Tables crystalTables, string crystalTableName, string[] crystalColumnNames) {
            Cr.Table crystalTable = crystalTables[crystalTableName];
            KeyValuePair<SqlQuery, Tuple<Dictionary<string, Type>, Cr.Table>> dataSourceQueryDefinition = GenerateQueryDefinitions(
                    new List<Cr.Table> { crystalTable },
                    columnsFilter: (_, x) => crystalColumnNames.Contains(x.Name, StringComparer.OrdinalIgnoreCase))
                .FirstOrDefault();
            System.Diagnostics.Debug.Assert(dataSourceQueryDefinition.Key != null);
            SqlQuery sqlQuery = dataSourceQueryDefinition.Key;
            if(dataSourceQueryDefinition.Value.Item2 != null)
                sqlQueriesByCrystalTableNames[dataSourceQueryDefinition.Value.Item2.Name] = Tuple.Create(sqlDataSource, sqlQuery);
            FieldListResultSchemaProvider.AppendViewToSchema(sqlDataSource, sqlQuery.Name, dataSourceQueryDefinition.Value.Item1);
            sqlDataSource.Queries.Add(sqlQuery);
            return sqlQuery.Name;
        }

        static RelationColumnInfo[] GenerateRelationColumnInfo(DatabaseFieldDefinitions sourceFields, DatabaseFieldDefinitions destinationFields, ConditionType conditionType) {
            var result = sourceFields
                .Cast<DatabaseFieldDefinition>()
                .Zip(destinationFields.Cast<DatabaseFieldDefinition>(), (s, d) => new RelationColumnInfo(s.Name, d.Name, conditionType))
                .ToArray();
            return result;
        }

        static DataConnectionParametersBase GenerateConnectionParameters(ConnectionInfo connectionInfo, string originalReportPath = null) {
            NameValuePairs2 attributes = connectionInfo.Attributes.Collection;
            var databaseDll = attributes.Lookup(DbConnectionAttributes.CONNINFO_DATABASE_DLL) as string;
            NameValuePairs2 logonProperties = connectionInfo.LogonProperties;
            if(databaseDll == DbConnectionAttributes.DATABASE_DLL_CRDB_ADO || databaseDll == DbConnectionAttributes.DATABASE_DLL_CRDB_ADOPLUS) {
                var oledbProvider = logonProperties.Lookup("Provider") as string;
                var msSqlProviders = new[] { "SQLOLEDB", "SQLNCLI", "SQLNCLI10", "SQLNCLI11" };
                if(Array.IndexOf(msSqlProviders, oledbProvider) >= 0) {
                    return new MsSqlConnectionParameters(connectionInfo.ServerName, connectionInfo.DatabaseName, connectionInfo.UserID, connectionInfo.Password, connectionInfo.IntegratedSecurity ? MsSqlAuthorizationType.Windows : MsSqlAuthorizationType.SqlServer);
                } else if(oledbProvider == "MSDAORA") {
                    return new OracleConnectionParameters(connectionInfo.ServerName, connectionInfo.UserID, connectionInfo.Password);
                } else if(oledbProvider == null) {
                    string filePath = logonProperties.Lookup("File Path") as string ?? logonProperties.Lookup("File Path ") as string;
                    if(string.Equals(Path.GetExtension(filePath), ".xml", StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetExtension(filePath), ".xsd", StringComparison.OrdinalIgnoreCase)) {
                        return new XmlFileConnectionParameters(filePath);
                    } else {
                        Tracer.TraceWarning(NativeSR.TraceSource, Messages.Warning_Connection_OleDbProviderNotSpecified);
                    }
                } else {
                    Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_Connection_OleDbProviderNotSupported_Format, oledbProvider));
                }
            } else if(databaseDll == "crdb_oracle.dll") {
                return new OracleConnectionParameters(connectionInfo.ServerName, connectionInfo.UserID, connectionInfo.Password);
            } else if(databaseDll == "crdb_fielddef.dll") {
                string optionalSearchDirectory = !string.IsNullOrEmpty(originalReportPath) ? Path.GetDirectoryName(originalReportPath) : null;
                string ttxXmlFilePath = GenerateTtxXmlFilePath(connectionInfo.ServerName, optionalSearchDirectory);
                if(!string.IsNullOrEmpty(ttxXmlFilePath))
                    return new XmlFileConnectionParameters(ttxXmlFilePath);
            } else if(databaseDll == DbConnectionAttributes.DATABASE_DLL_CRDB_ODBC) {
                var odbcDsnName = logonProperties.Lookup("UseDSNProperties") as string;
                object useDSNPropertiesObj = logonProperties.Lookup("UseDSNProperties");
                if(useDSNPropertiesObj is bool && (bool)useDSNPropertiesObj)
                    Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_Connection_DatabaseOdbcDsnNotSupported_Format, odbcDsnName));
                return new MsSqlConnectionParameters(
                    connectionInfo.ServerName,
                    connectionInfo.DatabaseName,
                    connectionInfo.UserID,
                    connectionInfo.Password,
                    connectionInfo.IntegratedSecurity ? MsSqlAuthorizationType.Windows : MsSqlAuthorizationType.SqlServer);
            } else if(databaseDll == DbConnectionAttributes.DATABASE_DLL_CRDB_ADOPLUS) {
                var className = logonProperties.Lookup("Class Name") as string;
                // todo: try to find DataSet class in project
            }
            Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_Connection_DatabaseDllNotSupported_Format, databaseDll));
            return null;
        }

        static string GenerateTtxXmlFilePath(string originalFilePath, string optionalSearchDirectory = null) {
            if(string.IsNullOrEmpty(originalFilePath))
                return null;
            const string TtxFileExt = ".ttx";
            if(!originalFilePath.EndsWith(TtxFileExt, StringComparison.OrdinalIgnoreCase))
                return null;
            originalFilePath = originalFilePath.Substring(0, originalFilePath.Length - TtxFileExt.Length) + "_ttx.xml";
            if(File.Exists(originalFilePath))
                return originalFilePath;
            if(!string.IsNullOrEmpty(optionalSearchDirectory)) {
                string fileName = Path.GetFileName(originalFilePath);
                string optionalSearchFilePath = Path.Combine(optionalSearchDirectory, fileName);
                if(File.Exists(optionalSearchFilePath))
                    return optionalSearchFilePath;
            }
            return originalFilePath;
        }

        void ConvertCalculatedFields(FormulaFieldDefinitions crystalFormulae) {
            List<SqlQuery> allQueries = TargetReport.ComponentStorage
                .OfType<SqlDataSource>()
                .SelectMany(x => x.Queries)
                .ToList();
            string dataMember = allQueries.Count == 1 ? allQueries[0].Name : string.Empty;
            foreach(FormulaFieldDefinition crystalFormula in crystalFormulae) {
                var result = new CalculatedField {
                    DataMember = dataMember,
                    FieldType = CrystalTypeConverter.ConvertToFieldType(crystalFormula.ValueType)
                };
                GenerateName(result, crystalFormula.Name);
                Formula formula = null;
                if(!TryConvertIntegerDateFormula(crystalFormula.Text, result, dataMember))
                    result.Expression = CreateExpression(crystalFormula.Text, crystalFormula.Name, dataMember, out formula);
                calculatedFieldsByFormulae[crystalFormula.Name] = Tuple.Create(result, formula);
                TargetReport.CalculatedFields.Add(result);
            }
        }

        static bool TryMatchIntegerDateFormula(string text, out Match match) {
            match = null;
            if(string.IsNullOrEmpty(text))
                return false;
            try {
                match = integerDateFormulaPattern.Match(text);
            } catch(RegexMatchTimeoutException) {
                return false;
            }
            if(!match.Success)
                return false;
            var variables = new[] {
                match.Groups["remainder"].Value, match.Groups["year"].Value,
                match.Groups["month"].Value, match.Groups["day"].Value
            };
            return variables.Distinct(StringComparer.OrdinalIgnoreCase).Count() == variables.Length;
        }

        void CollectSharedNumberVars(FormulaFieldDefinitions crystalFormulae) {
            var formulas = new List<Tuple<string, string>>();
            foreach(FormulaFieldDefinition formula in crystalFormulae) {
                formulas.Add(Tuple.Create(formula.Name, formula.Text));
            }
            foreach(string name in FormulaVariables.GetSharedNumberVarNames(formulas))
                sharedNumberVars.Add(name);
            if(sharedNumberVars.Count > 0)
                Tracer.TraceWarning(NativeSR.TraceSource,
                    "Repeated Crystal NumberVar declarations may share state across formulas. That shared state and its evaluation order are not modeled by independent DevExpress calculated fields; affected formulas remain unsupported.");
        }

        void CollectFormulaColumns(FormulaFieldDefinitions crystalFormulae) {
            foreach(FormulaFieldDefinition formula in crystalFormulae) {
                string rewritten = FormulaVariables.Rewrite(formula.Text, sharedNumberVars);
                if(rewritten != null) {
                    List<string> columns = FormulaVariables.GetColumns(rewritten);
                    if(columns != null)
                        foreach(string column in columns)
                            formulaColumns.Add(column);
                }
                Match match;
                if(CrystalTypeConverter.ConvertToFieldType(formula.ValueType) != FieldType.DateTime ||
                    !TryMatchIntegerDateFormula(formula.Text, out match))
                    continue;
                formulaColumns.Add(match.Groups["column"].Value);
                if(match.Groups["condition"].Success) {
                    formulaColumns.Add(match.Groups["condition"].Value);
                    formulaColumns.Add(match.Groups["elseColumn"].Value);
                }
            }
        }

        void CollectLinkColumns(ReportDocument report) {
            if(report.IsSubreport) {
                var columns = FormulaVariables.GetColumns(report.RecordSelectionFormula);
                if(columns != null)
                    foreach(string column in columns)
                        formulaColumns.Add(column);
                return;
            }
            var subreportNames = report.Subreports.Cast<ReportDocument>().Select(x => x.Name).ToList();
            var controller = report.ReportClientDocument.SubreportController;
            foreach(string subreportName in subreportNames) {
                var links = new List<SubreportLink>();
                foreach(CrReport.ISCRSubreportLink link in controller.GetSubreportLinks(subreportName)) {
                    links.Add(new SubreportLink { MainReportFieldName = link.MainReportFieldName, LinkedParameterName = link.LinkedParameterName });
                    string name;
                    if(TryGetTextFieldName(link.MainReportFieldName, out name) && !name.StartsWith("@", StringComparison.Ordinal) &&
                        !name.StartsWith("?", StringComparison.Ordinal))
                        formulaColumns.Add(name);
                }
                subreportLinks[subreportName] = links;
            }
        }

        void ConvertSubreportSelection(string selection) {
            if(string.IsNullOrWhiteSpace(selection))
                return;
            Formula formula;
            CreateExpression(selection, "(subreport record selection)", TargetReport.DataMember, out formula);
            if(formula == null) {
                TargetReport.FilterString = "False";
                Tracer.TraceError(NativeSR.TraceSource, "Subreport selection could not be preserved; its output is suppressed rather than showing unrelated rows.");
                return;
            }
            try {
                var field = new CalculatedField { DataMember = TargetReport.DataMember, Name = "SubreportSelection" };
                CriteriaOperator converted = formula.Statement.Accept(new FormulaConverter(field, formula.Formulae,
                    GetCalculatedFieldByFormula, sqlSelectQueryColumnsByCrystalTableColumns, parametersByOriginalNames, "(subreport record selection)"));
                string expression = converted.ToString();
                if(expression.Contains(FormulaParser.NotSupportedStub)) {
                    TargetReport.FilterString = "False";
                    Tracer.TraceError(NativeSR.TraceSource, "Subreport record selection contains unsupported expressions; its output is suppressed rather than applying a partial filter.");
                    return;
                }
                TargetReport.FilterString = expression;
            } catch(Exception ex) {
                TargetReport.FilterString = "False";
                Tracer.TraceError(NativeSR.TraceSource, "Subreport record selection could not be preserved: " + ex.Message);
            }
        }

        void CollectTextColumns(ReportDocument report) {
            foreach(Cr.Table table in report.Database.Tables) {
                foreach(DatabaseFieldDefinition field in table.Fields) {
                    embeddedFieldTypes[table.Name + "." + field.Name] = field.ValueType;
                }
            }
            foreach(FormulaFieldDefinition formula in report.DataDefinition.FormulaFields)
                embeddedFieldTypes["@" + formula.Name] = formula.ValueType;
            foreach(ReportObject reportObject in report.ReportDefinition.ReportObjects) {
                var text = reportObject as TextObject;
                if(text == null)
                    continue;
                foreach(string reference in CrystalEmbeddedText.GetFieldReferences(GetRasObject<CrReport.ISCRTextObject>(text))) {
                    string name;
                    if(TryGetTextFieldName(reference, out name) && embeddedFieldTypes.ContainsKey(name) && !name.StartsWith("@", StringComparison.Ordinal))
                        formulaColumns.Add(name);
                }
            }
        }

        CrystalEmbeddedTextBinding ResolveEmbeddedBinding(string reference) {
            string name;
            if(!TryGetTextFieldName(reference, out name))
                return new CrystalEmbeddedTextBinding { Reason = "special field '" + reference + "' requires distinct print/data/pagination context" };
            Type type;
            string expression;
            string mergeName = null;
            bool dateOnly = false;
            if(name.StartsWith("?", StringComparison.Ordinal)) {
                Parameter parameter;
                if(!parametersByOriginalNames.TryGetValue(name.Substring(1), out parameter) || parameter.MultiValue)
                    return new CrystalEmbeddedTextBinding { Reason = "parameter '" + name + "' is missing or multivalued" };
                type = parameter.Type;
                expression = new OperandParameter(parameter.Name).ToString();
                mergeName = "?" + parameter.Name;
            } else {
                FieldValueType sourceType;
                if(!embeddedFieldTypes.TryGetValue(name, out sourceType))
                    return new CrystalEmbeddedTextBinding { Reason = "field '" + name + "' was not found" };
                if(sourceType == FieldValueType.TimeField)
                    return new CrystalEmbeddedTextBinding { Reason = "time-only embedded fields require explicit temporal formatting" };
                string path = ResolveReportField(reference);
                string prefix = TargetReport.DataMember + ".";
                if(path == null || string.IsNullOrEmpty(TargetReport.DataMember) || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return new CrystalEmbeddedTextBinding { Reason = "field '" + name + "' has no binding in the report data member" };
                mergeName = path.Substring(prefix.Length);
                type = CrystalTypeConverter.ConvertToType(sourceType);
                dateOnly = sourceType == FieldValueType.DateField;
                expression = new OperandProperty(mergeName).ToString();
            }
            if(type != typeof(string))
                mergeName = null;
            return new CrystalEmbeddedTextBinding { Expression = expression, MailMergeName = mergeName, ValueType = type, IsDateOnly = dateOnly };
        }

        static bool TryGetTextFieldName(string text, out string name) {
            name = null;
            if(string.IsNullOrEmpty(text) || text.Length < 3 || text[0] != '{' || text[text.Length - 1] != '}')
                return false;
            name = text.Substring(1, text.Length - 2);
            return name.Length > 0;
        }

        bool TryConvertIntegerDateFormula(string text, CalculatedField field, string dataMember) {
            Match match;
            if(field.FieldType != FieldType.DateTime || !TryMatchIntegerDateFormula(text, out match))
                return false;
            string column, condition = null, elseColumn = null;
            if(!TryGetScriptColumn(match.Groups["column"].Value, dataMember, out column))
                return false;
            if(match.Groups["condition"].Success &&
                (!TryGetScriptColumn(match.Groups["condition"].Value, dataMember, out condition) ||
                 !TryGetScriptColumn(match.Groups["elseColumn"].Value, dataMember, out elseColumn)))
                return false;
            if(!safeScriptNamePattern.IsMatch(field.Name))
                return false;
            if(!string.IsNullOrEmpty(TargetReport.ScriptsSource) && TargetReport.ScriptLanguage != ScriptLanguage.CSharp)
                return false;

            string methodName = field.Name + "_GetValue";
            if((TargetReport.ScriptsSource ?? string.Empty).Contains(methodName))
                return false;
            TargetReport.ScriptLanguage = ScriptLanguage.CSharp;
            string readValue = condition == null
                ? "    object value = e.GetColumnValue(\"" + column + "\");"
                : "    object condition = e.GetColumnValue(\"" + condition + "\");" +
                  Environment.NewLine + "    if (condition == null || condition == System.DBNull.Value) { e.Value = null; return; }" +
                  Environment.NewLine + "    object value = e.GetColumnValue(System.Convert.ToInt32(condition) == 0 ? \"" + column + "\" : \"" + elseColumn + "\");";
            field.Scripts.OnGetValue =
                Environment.NewLine + "private void " + methodName + "(object sender, DevExpress.XtraReports.UI.GetValueEventArgs e) {" +
                Environment.NewLine + readValue +
                Environment.NewLine + "    if (value == null || value == System.DBNull.Value) { e.Value = null; return; }" +
                Environment.NewLine + "    e.Value = CarWise.DevCommon.Functions.GetDateTimeFromInteger(e.Report.Parameters[\"MenuInfo\"].Value, System.Convert.ToInt32(value));" +
                Environment.NewLine + "}" + Environment.NewLine;
            return true;
        }

        bool TryGetScriptColumn(string crystalColumn, string dataMember, out string column) {
            if(!sqlSelectQueryColumnsByCrystalTableColumns.TryGetValue(crystalColumn, out column))
                return false;
            if(!string.IsNullOrEmpty(dataMember) && column.StartsWith(dataMember + ".", StringComparison.Ordinal))
                column = column.Substring(dataMember.Length + 1);
            return !string.IsNullOrEmpty(column) && safeColumnNamePattern.IsMatch(column);
        }

        string CreateExpression(string crystalFormula, string currentName, string dataMember, out Formula formula) {
            return ExpressionFactory.CreateExpression(
                    crystalFormula,
                    sqlSelectQueryColumnsByCrystalTableColumns,
                    GetCalculatedFieldByFormula,
                    currentName,
                    dataMember,
                    out formula,
                    WarnAboutStringNullDefaults,
                    sharedNumberVars);
        }

        void WarnAboutStringNullDefaults() {
            if(!warnedAboutStringNullDefaults && (!nullOptionsKnown || !convertNullFieldToDefault || convertOtherNullsToDefault)) {
                string options = nullOptionsKnown ? string.Format(
                    "String-variable expressions preserve explicit null checks; implicit Crystal null defaults require review (ConvertNullFieldToDefault={0}, ConvertOtherNullsToDefault={1}).",
                    convertNullFieldToDefault, convertOtherNullsToDefault)
                    : "Crystal null-handling options are unavailable for this subreport; rewritten string-variable expressions preserve explicit null checks, but implicit defaults require review.";
                Tracer.TraceWarning(NativeSR.TraceSource, options);
                warnedAboutStringNullDefaults = true;
            }
        }

        void GenerateName(CalculatedField calculatedField, string formulaName) {
            string name = NamingMapper.GenerateSafeName<CalculatedField>(
                formulaName,
                x => DictionaryContainsValueIgnoreCase(sqlSelectQueryColumnsByCrystalTableColumns, EmbeddedFieldsHelper.GetDataMember(calculatedField.DataMember, x)));
            NamingMapper.GenerateAndAssignXRControlName(calculatedField, name);
        }

        static bool DictionaryContainsValueIgnoreCase<T>(IDictionary<T, string> dictionary, string value) {
            foreach(var dictioanaryValue in dictionary.Values)
                if(string.Equals(dictioanaryValue, value, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        void ConvertReportParameters(IEnumerable<ParameterFieldDefinition> parameterFields, Tables crystalDatabaseTables) {
            IEnumerable<KeyValuePair<string, Parameter>> parametersByName = parameterFields
                .Cast<ParameterFieldDefinition>()
                .Where(x => x.ParameterType == CrystalDecisions.Shared.ParameterType.ReportParameter || x.ParameterType == CrystalDecisions.Shared.ParameterType.StoreProcedureParameter)
                .Select(x => ConvertParameter(x, crystalDatabaseTables));
            foreach(KeyValuePair<string, Parameter> pair in parametersByName) {
                parametersByOriginalNames[pair.Key] = pair.Value;
                TargetReport.Parameters.Add(pair.Value);
            }
        }

        void AddApplicationParameters(IEnumerable<string> formulas) {
            foreach(string text in formulas) {
                if(string.IsNullOrEmpty(text))
                    continue;
                var lexer = new FormulaLexer(new StringReader(text), true);
                try {
                    while(lexer.Advance()) {
                        if(lexer.CurrentToken != Token.PARAM)
                            continue;
                        string name = (string)lexer.CurrentValue;
                        if(parametersByOriginalNames.ContainsKey(name))
                            continue;
                        string canonicalName = string.Equals(name, "Afleverpakket", StringComparison.OrdinalIgnoreCase) ? "Afleverpakket" :
                            string.Equals(name, "Brandstof", StringComparison.OrdinalIgnoreCase) ? "Brandstof" : null;
                        if(canonicalName == null)
                            continue;
                        var parameter = new Parameter {
                            Name = canonicalName,
                            Description = canonicalName + " (ex btw; ingevuld door de applicatie)",
                            Type = typeof(double),
                            Visible = false
                        };
                        parametersByOriginalNames.Add(canonicalName, parameter);
                        TargetReport.Parameters.Add(parameter);
                    }
                } catch(FormulaParserException) {
                    // Unsupported formula syntax is diagnosed during formula conversion.
                }
            }
        }

        void AssignStoredProcedureParameters() {
            foreach(KeyValuePair<SqlQuery, object> pair in crystalStoredProceduresByStoredProcQueries) {
                SqlQuery query = pair.Key;
                var rasProcedure = (CrData.ISCRProcedure)pair.Value;

                var customSqlQuery = query as CustomSqlQuery;
                if(customSqlQuery != null)
                    customSqlQuery.Sql = UpdateSqlParameterNames(customSqlQuery.Sql);
                foreach(CrData.ISCRField crystalParameter in rasProcedure.Parameters) {
                    Parameter parameter;
                    if(!parametersByOriginalNames.TryGetValue(crystalParameter.Name, out parameter)) {
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_DataSourceSP_ParameterNotFound_Format, crystalParameter.Name, query.Name));
                        continue;
                    }
                    query.Parameters.Add(new QueryParameter(
                        crystalParameter.Name,
                        typeof(DataAccess.Expression),
                        new DataAccess.Expression("?" + parameter.Name, parameter.Type)));
                }
            }
        }
        string UpdateSqlParameterNames(string sql) {
            // 'where ID = {?p1}' should be replaced by 'where ID = @p1'
            System.Text.RegularExpressions.MatchCollection matches = System.Text.RegularExpressions.Regex.Matches(sql, @"\{\?(\w+)\}");
            foreach(System.Text.RegularExpressions.Match match in matches) {
                if(match.Groups.Count == 2) {
                    Parameter parameter;
                    if(parametersByOriginalNames.TryGetValue(match.Groups[1].Value, out parameter))
                        sql = sql.Replace(match.Groups[0].Value, "@" + parameter.Name);
                }
            }
            return sql;
        }

        void PostConvertCalculatedFields() {
            foreach(KeyValuePair<string, Tuple<CalculatedField, Formula>> pair in calculatedFieldsByFormulae) {
                Formula formula = pair.Value.Item2;
                if(formula == null || ReferenceEquals(formula.Statement, null))
                    continue;
                CalculatedField calculatedField = pair.Value.Item1;
                try {
                    CriteriaOperator convertedStatement = formula.Statement.Accept(new FormulaConverter(
                        calculatedField,
                        formula.Formulae,
                        GetCalculatedFieldByFormula,
                        sqlSelectQueryColumnsByCrystalTableColumns,
                        parametersByOriginalNames,
                        pair.Key));
                    calculatedField.Expression = convertedStatement.ToString();
                } catch(Exception e) {
                    Tracer.TraceError(NativeSR.TraceSource, e);
                }
            }
        }

        CalculatedField GetCalculatedFieldByFormula(string formula) {
            Tuple<CalculatedField, Formula> value;
            if(calculatedFieldsByFormulae.TryGetValue(formula, out value))
                return value.Item1;
            return null;
        }

        void ConvertGroups(ReportDocument crystalReport) {
            var filePath = !crystalReport.IsSubreport
                ? crystalReport.FilePath
                : string.Empty;
            PrepareDateGrouping(crystalReport.DataDefinition.Groups);
            ConvertGroupHeaderBands(crystalReport.DataDefinition, GenerateGroupHeaderBands(crystalReport.ReportDefinition.Areas, filePath));
            ConvertGroupFooterBands(crystalReport.ReportDefinition.Areas, filePath);
        }

        void ConvertGroupHeaderBands(DataDefinition dataDefinition, IList<GroupHeaderBand> reportBands) {
            Groups groups = dataDefinition.Groups;
            if(reportBands.Count == 0 || groups.Count != reportBands.Count) {
                return;
            }
            for(int i = reportBands.Count - 1; i >= 0; i--) {
                Cr.Group crystalGroup = groups[i];
                string crystalConditionFieldName = crystalGroup.ConditionField.Name;
                string groupedField;
                var options = crystalGroup.GroupOptions as DateTimeGroupOptions;
                if(options != null && dateGroupingFields.TryGetValue(GetDateGroupingKey(crystalGroup.ConditionField.FormulaName, options.DateTimeCondition.ToString()), out groupedField))
                    groupedField = groupedField.Substring(TargetReport.DataMember.Length + 1);
                else {
                    groupedField = ResolveReportField(crystalGroup.ConditionField.FormulaName);
                    if(groupedField != null && groupedField.StartsWith(TargetReport.DataMember + ".", StringComparison.OrdinalIgnoreCase))
                        groupedField = groupedField.Substring(TargetReport.DataMember.Length + 1);
                }
                if(groupedField == null) {
                    Tracer.TraceError(NativeSR.TraceSource, "Cannot resolve group field '" + crystalGroup.ConditionField.FormulaName + "'.");
                    continue;
                }
                GroupField groupField = new GroupField(groupedField);
                foreach(SortField field in dataDefinition.SortFields) {
                    if(field.Field.Name == crystalConditionFieldName) {
                        groupField.SortOrder = field.SortDirection == SortDirection.AscendingOrder
                            ? XRColumnSortOrder.Ascending
                            : XRColumnSortOrder.Descending;
                        break;
                    }
                }
                reportBands[i].GroupFields.Add(groupField);
                reportBands[i].Level = reportBands.Count - i - 1;
                TargetReport.Bands.Add(reportBands[i]);
            }
        }

        static string GetDateGroupingKey(string field, string interval) {
            return field.Trim() + "|" + interval.Trim().Trim('"', '\'');
        }

        string ResolveReportField(string crystalField) {
            string name = crystalField.Trim().Trim('{', '}');
            if(name.StartsWith("@", StringComparison.Ordinal)) {
                var field = GetCalculatedFieldByFormula(name.Substring(1));
                return field == null ? null : EmbeddedFieldsHelper.GetDataMember(field.DataMember, field.Name);
            }
            string mapped;
            return sqlSelectQueryColumnsByCrystalTableColumns.TryGetValue(name, out mapped) ? mapped : null;
        }

        void PrepareDateGrouping(Groups groups) {
            foreach(Cr.Group group in groups) {
                var options = group.GroupOptions as DateTimeGroupOptions;
                if(options == null)
                    continue;
                if(options.DateTimeCondition != DateTimeCondition.Daily) {
                    Tracer.TraceWarning(NativeSR.TraceSource, "Date grouping interval '" + options.DateTimeCondition + "' requires manual conversion.");
                    continue;
                }
                string source = ResolveReportField(group.ConditionField.FormulaName);
                string prefix = TargetReport.DataMember + ".";
                if(source == null || string.IsNullOrEmpty(TargetReport.DataMember) || !source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                var field = new CalculatedField {
                    DataMember = TargetReport.DataMember,
                    FieldType = FieldType.DateTime,
                    Expression = new FunctionOperator(FunctionOperatorType.GetDate, new OperandProperty(source.Substring(prefix.Length))).ToString()
                };
                NamingMapper.GenerateAndAssignXRControlName(field, group.ConditionField.Name + "_Daily");
                TargetReport.CalculatedFields.Add(field);
                dateGroupingFields[GetDateGroupingKey(group.ConditionField.FormulaName, "Daily")] = EmbeddedFieldsHelper.GetDataMember(field.DataMember, field.Name);
            }
        }

        List<GroupHeaderBand> GenerateGroupHeaderBands(Areas crystalAreas, string crystalReportFileName) {
            var bands = crystalAreas
                .Cast<Area>()
                .Where(x => CrystalTypeConverter.GetBandTypeByAreaSectionKind(x.Kind) == typeof(GroupHeaderBand))
                .Select(x => ConvertAreaSections(GetOrCreateBandByType<GroupHeaderBand>(), x, crystalReportFileName))
                .ToList();
            return bands;
        }

        void ConvertGroupFooterBands(Areas crystalAreas, string crystalReportFileName) {
            var groupFooters = crystalAreas
                .Cast<Area>()
                .Where(x => CrystalTypeConverter.GetBandTypeByAreaSectionKind(x.Kind) == typeof(GroupFooterBand))
                .Select(x => ConvertAreaSections(GetOrCreateBandByType<GroupFooterBand>(), x, crystalReportFileName))
                .ToArray();
            for(int i = 0; i < groupFooters.Length; i++)
                groupFooters[i].Level = groupFooters.Length - i - 1;
            TargetReport.Bands.AddRange(groupFooters);
        }

        static DXMargins MakePageMargins(PageMargins pageMargins) {
            return new DXMargins(
                TwipsToHOI(pageMargins.leftMargin),
                TwipsToHOI(pageMargins.rightMargin),
                TwipsToHOI(pageMargins.topMargin),
                TwipsToHOI(pageMargins.bottomMargin));
        }

        void ConvertPageSettings(PrintOptions printOptions) {
            TargetReport.PaperKind = CrystalTypeConverter.GetPaperKind(printOptions.PaperSize);
            if(TargetReport.PaperKind == DXPaperKind.Custom) {
                TargetReport.PageHeight = TwipsToHOI(printOptions.PageContentHeight) + TwipsToHOI(printOptions.PageMargins.topMargin) + TwipsToHOI(printOptions.PageMargins.bottomMargin);
                TargetReport.PageWidth = TwipsToHOI(printOptions.PageContentWidth) + TwipsToHOI(printOptions.PageMargins.leftMargin) + TwipsToHOI(printOptions.PageMargins.rightMargin);
            }
            TargetReport.Margins = MakePageMargins(printOptions.PageMargins);
            TargetReport.Landscape = printOptions.PaperOrientation == PaperOrientation.Landscape;
        }

        void ConvertAreas(Areas crystalAreas, string crystalReportFileName) {
            var pairs = crystalAreas
                .Cast<Area>()
                .Select(x => new { Area = x, BandType = CrystalTypeConverter.GetBandTypeByAreaSectionKind(x.Kind, excludeGroups: true) })
                .Where(x => x.BandType != null);
            foreach(var pair in pairs) {
                ConvertAreaSections(GetOrCreateBandByType(pair.BandType), pair.Area, crystalReportFileName);
            }
        }

        static int TwipsToHOI(int val) {
            return 100 * val / 1440;
        }

        static float TwipsToHOIF(int val) {
            return 100f * val / 1440f;
        }

        void ConfigureCrossBandControl(XRCrossBandControl control, DrawingObject drawingObject) {
            control.StartPointF = new PointF(TwipsToHOIF(drawingObject.Left), TwipsToHOIF(drawingObject.Top));
            onEnd.Add(() => {
                Band endBand;
                if(bandsByOriginalNames.TryGetValue(drawingObject.EndSectionName, out endBand)) {
                    control.EndBand = endBand;
                }
                control.EndPointF = new PointF(control.EndPointF.X, TwipsToHOIF(drawingObject.Bottom));
            });
        }

        void ConvertSectionControls(Band band, Section section, string crystalReportFileName) {
            for(short i = 0; i < section.ReportObjects.Count; i++) {
                ReportObject reportObject = section.ReportObjects[i];
                XRControl control = null;
                switch(reportObject.Kind) {
                    case ReportObjectKind.FieldObject:
                        control = ConvertFieldObject(band, (FieldObject)reportObject);
                        break;
                    case ReportObjectKind.FieldHeadingObject:
                    case ReportObjectKind.TextObject:
                        control = ConvertTextObject(band, (TextObject)reportObject);
                        break;
                    case ReportObjectKind.BlobFieldObject:
                        control = ConvertBlobFieldObject(band, (BlobFieldObject)reportObject);
                        break;
                    case ReportObjectKind.PictureObject:
                        control = CreatePictureObject(band, (PictureObject)reportObject, crystalReportFileName, i);
                        break;
                    case ReportObjectKind.LineObject:
                        control = ConvertLine(section, band, (LineObject)reportObject);
                        break;
                    case ReportObjectKind.BoxObject:
                        control = ConvertBoxObject(band, (BoxObject)reportObject);
                        break;
                    case ReportObjectKind.SubreportObject:
                        control = ConvertSubreport(band, (SubreportObject)reportObject);
                        break;
                    case ReportObjectKind.ChartObject:
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_Chart_NotSupported_Format, reportObject.Name));
                        control = CreateXRControl<XRChart>(band, reportObject.Name);
                        break;
                    case ReportObjectKind.CrossTabObject:
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(
                            "CrossTabObject '{0}' cannot be converted: the installed Crystal API exposes its style but not row/column definitions or summary fields; the grid is an unbound placeholder, not a converted cross-tab.",
                            reportObject.Name));
                        control = CreateXRControl<XRPivotGrid>(band, reportObject.Name);
                        break;
                    default:
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_ReportObjectKind_NotSupported_Format, reportObject.Name, reportObject.Kind));
                        break;
                }
                if(control == null) {
                    control = CreateXRControl<XRLabel>(band, reportObject.Name);
                    control.Text = Messages.Control_Untranslated;
                }
                ConvertReportObjectProperties(control, reportObject);
            }
        }

        TBand ConvertAreaSections<TBand>(TBand band, Area area, string crystalReportFileName)
            where TBand : Band {
            NamingMapper.GenerateAndAssignXRControlName(band, area.Name);
            bandsByOriginalNames[area.Name] = band;
            if(area.Sections.Count == 1) {
                ConfigureBand(band, area.Sections[0], crystalReportFileName);
            } else {
                band.Height = 0;
                foreach(Section section in area.Sections) {
                    SubBand subBand = CreateXRControl<SubBand>(band, section.Name);
                    ConfigureBand(subBand, section, crystalReportFileName);
                }
            }
            return band;
        }

        void ConfigureBand(Band band, Section section, string crystalReportFileName) {
            bandsByOriginalNames[section.Name] = band;
            band.Height = TwipsToHOI(section.Height);
            if(section.SectionFormat.EnableNewPageAfter)
                band.PageBreak = PageBreak.AfterBand;
            if(section.SectionFormat.EnableNewPageBefore)
                band.PageBreak = PageBreak.BeforeBand;
            if(section.SectionFormat.EnableKeepTogether)
                band.KeepTogether = true;
            band.Visible = !section.SectionFormat.EnableSuppress;
            band.PrintAcrossBands = section.SectionFormat.EnableUnderlaySection;
            ConvertSectionControls(band, section, crystalReportFileName);
        }

        XRControl ConvertFieldObject(Band band, FieldObject fieldObject) {
            XRControl control;
            if(HasAccessToDataSource(fieldObject))
                control = ConvertFieldObjectCore(band, fieldObject);
            else
                control = ConvertFieldObjectFallback(band, GetRasObject<CrReport.ISCRFieldObject>(fieldObject));
            if(control == null) {
                control = CreateXRControl<XRLabel>(band, fieldObject.Name);
                control.Text = Messages.Control_Untranslated;
            }

            control.ForeColor = fieldObject.Color;
            control.Font = SystemDrawingConverter.CreateDXFont((Font)fieldObject.Font.Clone());
            return control;
        }

        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        static bool HasAccessToDataSource(FieldObject fieldObject) {
            try {
                var ignore = fieldObject.DataSource;
                return true;
            } catch(AccessViolationException) {
                return false;
            }
        }

        XRLabel ConvertFieldObjectFallback(Band band, CrReport.ISCRFieldObject fieldObject) {
            Formula ignore;
            string expression = CreateExpression(
                    fieldObject.DataSource,
                    "Expression",
                    band.Report.DataMember,
                    out ignore);
            var label = CreateXRControl<XRLabel>(band, fieldObject.Name);
            label.ExpressionBindings.Add(new ExpressionBinding("Text", expression));
            return label;
        }

        XRControl ConvertFieldObjectCore(Band band, FieldObject fieldObject) {
            XRControl control = null;
            FieldDefinition fieldDefinition = fieldObject.DataSource;
            if(fieldDefinition != null) {
                switch(fieldDefinition.Kind) {
                    case FieldKind.DatabaseField:
                        control = CreateXRControl<XRLabel>(band, fieldObject.Name);
                        AddDataBinding(control, "Text", fieldDefinition.FormulaName);
                        break;
                    case FieldKind.ParameterField:
                        control = CreateXRControl<XRLabel>(band, fieldObject.Name);
                        AddParameterBinding(control, fieldDefinition);
                        break;
                    case FieldKind.SpecialVarField:
                        var specialVarFieldDefinition = (SpecialVarFieldDefinition)fieldDefinition;
                        switch(specialVarFieldDefinition.SpecialVarType) {
                            case SpecialVarType.PageNumber:
                                control = CreateXRControl<XRPageInfo>(band, fieldObject.Name, x => x.PageInfo = PageInfo.Number);
                                break;
                            case SpecialVarType.PageNofM:
                                control = CreateXRControl<XRPageInfo>(band, fieldObject.Name, x => x.PageInfo = PageInfo.NumberOfTotal);
                                break;
                            case SpecialVarType.TotalPageCount:
                                control = CreateXRControl<XRPageInfo>(band, fieldObject.Name, x => x.PageInfo = PageInfo.Total);
                                break;
                            case SpecialVarType.PrintDate:
                                control = CreateXRControl<XRPageInfo>(band, fieldObject.Name, x => x.PageInfo = PageInfo.DateTime);
                                break;
                            case SpecialVarType.PrintTime:
                                control = CreateXRControl<XRPageInfo>(band, fieldObject.Name, x => {
                                    x.PageInfo = PageInfo.DateTime;
                                    x.Format = "{0:t}";
                                });
                                break;
                            default:
                                Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_FieldObject_SpecialVarType_NotSupported_Format, fieldObject.Name, specialVarFieldDefinition.SpecialVarType));
                                break;
                        }
                        break;
                    case FieldKind.GroupNameField:
                        control = CreateXRControl<XRLabel>(band, fieldObject.Name);
                        AddDataBinding(control, "Text", fieldDefinition.FormulaName, isGrouping: true);
                        break;
                    case FieldKind.SummaryField:
                        var summaryDefinition = (SummaryFieldDefinition)fieldDefinition;
                        control = GenerateSummarySafe(band, fieldObject.Name, summaryDefinition.Operation, false, SummaryRunning.Report, summaryDefinition.SummarizedField.FormulaName);
                        break;
                    case FieldKind.RunningTotalField:
                        var runningTotalField = (RunningTotalFieldDefinition)fieldDefinition;
                        SummaryRunning summaryRunning = runningTotalField.EvaluationConditionType == RunningTotalCondition.OnChangeOfGroup
                            ? SummaryRunning.Group
                            : SummaryRunning.Report;
                        control = GenerateSummarySafe(band, fieldObject.Name, runningTotalField.Operation, true, summaryRunning, runningTotalField.SummarizedField.FormulaName);
                        break;
                    case FieldKind.FormulaField:
                        control = CreateXRControl<XRLabel>(band, fieldDefinition.Name);
                        AddDataBinding(control, "Text", fieldDefinition.FormulaName, isFormula: true);
                        break;
                    default:
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_FieldObject_Kind_NotSupported_Format, fieldObject.Name, fieldDefinition.Kind));
                        break;
                }
            }
            return control;
        }

        XRControl ConvertBlobFieldObject(Band band, BlobFieldObject fieldObject) {
            XRControl control = null;
            FieldDefinition fieldDefinition = fieldObject.DataSource;
            if(fieldDefinition != null) {
                switch(fieldDefinition.Kind) {
                    case FieldKind.DatabaseField:
                        control = CreateXRControl<XRPictureBox>(band, fieldObject.Name);
                        AddDataBinding(control, "Image", fieldDefinition.FormulaName);
                        break;
                    default:
                        Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_FieldObject_Kind_NotSupported_Format, fieldObject.Name, fieldDefinition.Kind));
                        break;
                }
            }
            if(control == null)
                control = CreateXRControl<XRPictureBox>(band, fieldObject.Name);
            return control;
        }

        XRPictureBox CreatePictureObject(Band band, PictureObject fieldObject, string crystalReportFileName, short indexOnSection) {
            XRPictureBox result = CreateXRControl<XRPictureBox>(band, fieldObject.Name);
            result.Sizing = ImageSizeMode.StretchImage;
            var rasPicture = GetRasObject<CrReport.ISCRPictureObject>(fieldObject);
            byte[] bmpBytes = GetBmpBytes(rasPicture, crystalReportFileName, indexOnSection);
            if(bmpBytes != null) {
                try {
                    using(var stream = new MemoryStream(bmpBytes))
                    using(var image = Image.FromStream(stream))
                        result.Image = new Bitmap(image);
                } catch(ArgumentException) {
                    Tracer.TraceWarning(NativeSR.TraceSource, "PictureObject '" + fieldObject.Name + "' contains image data that cannot be decoded; no replacement was invented.");
                }
            } else
                Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_PictureContent_NotSupported_Format, fieldObject.Name));
            if(rasPicture?.PictureFormat != null &&
                (rasPicture.PictureFormat.LeftCropping != 0 || rasPicture.PictureFormat.TopCropping != 0 ||
                 rasPicture.PictureFormat.RightCropping != 0 || rasPicture.PictureFormat.BottomCropping != 0))
                Tracer.TraceWarning(NativeSR.TraceSource, "PictureObject '" + fieldObject.Name + "' uses cropping that requires manual verification.");
            return result;
        }

        static byte[] GetBmpBytes(CrReport.ISCRPictureObject crystalPicture, string crystalReportFileName, short indexOnSection) {
            if(crystalPicture == null)
                return null;
            ByteArray pictureData = crystalPicture.PictureData;
            if(pictureData != null && pictureData.ByteArray != null && pictureData.ByteArray.Length > 0)
                return pictureData.ByteArray;
            if(string.IsNullOrEmpty(crystalReportFileName))
                return null;
            return PrintHelper.GetPrintedBmp(crystalReportFileName, crystalPicture, indexOnSection);
        }

        XRLabel GenerateSummarySafe(Band band, string controlName, SummaryOperation crystalSummaryOperation, bool useRunningSummary, SummaryRunning summaryRunning, string crystalFormulaName) {
            XRLabel result = null;
            SummaryFunc runningSummaryFunc;
            if(CrystalTypeConverter.TryConvertSummaryFunc(crystalSummaryOperation, useRunningSummary, out runningSummaryFunc)) {
                result = CreateXRControl<XRLabel>(band, controlName, x => x.Summary = new XRSummary(summaryRunning, runningSummaryFunc, string.Empty));
                AddDataBinding(result, "Text", crystalFormulaName);
            } else {
                Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_SummaryOperation_NotSupported_Format, controlName, crystalSummaryOperation));
            }
            return result;
        }

        XRControl ConvertLine(Section section, Band band, LineObject lineObject) {
            if(section.Name == lineObject.EndSectionName) {
                XRLine line = CreateXRControl<XRLine>(band, lineObject.Name);
                line.LineStyle = CrystalTypeConverter.GetLineStyle(lineObject.LineStyle);
                line.ForeColor = lineObject.LineColor;
                line.Borders = BorderSide.None;
                int lineWidth = XRConvert.Convert(lineObject.LineThickness, GraphicsDpi.Twips, GraphicsDpi.Pixel);
                line.LineWidth = Math.Max(lineWidth, 1);
                line.LineDirection = lineObject.Width > 0
                    ? LineDirection.Horizontal
                    : LineDirection.Vertical;
                return line;
            }
            XRCrossBandLine xbandLine = CreateXRControl<XRCrossBandLine>(band, lineObject.Name);
            xbandLine.ForeColor = lineObject.LineColor;
            ConfigureCrossBandControl(xbandLine, lineObject);
            return xbandLine;
        }

        XRLabel ConvertTextObject(Band band, TextObject textObject) {
            XRLabel control = CreateXRControl<XRLabel>(band, textObject.Name);
            control.Text = textObject.Text;
            var result = CrystalEmbeddedText.Build(GetRasObject<CrReport.ISCRTextObject>(textObject), textObject.Text, ResolveEmbeddedBinding, sourceCulture);
            if(result.Strategy == CrystalEmbeddedTextStrategy.MailMerge)
                control.Text = result.Text;
            else if(result.Strategy == CrystalEmbeddedTextStrategy.Expression || result.Strategy == CrystalEmbeddedTextStrategy.MarkupExpression) {
                control.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", "Text", result.Expression));
                control.AllowMarkupText = result.Strategy == CrystalEmbeddedTextStrategy.MarkupExpression;
                control.Multiline = true;
                control.WordWrap = true;
            }
            if(result.HasFields && result.Strategy == CrystalEmbeddedTextStrategy.Fallback)
                Tracer.TraceWarning(NativeSR.TraceSource, string.Format("Control '{0}' contains unsupported or unresolved embedded fields; reason: {1}; original references were retained.",
                    safeScriptNamePattern.IsMatch(control.Name ?? string.Empty) ? control.Name : "(unnamed)",
                    result.Reason));
            else if(result.ReviewReason != null)
                Tracer.TraceWarning(NativeSR.TraceSource, "Control '" + control.Name + "' requires formatting review: " + result.ReviewReason);
            control.ForeColor = textObject.Color;
            control.Font = SystemDrawingConverter.CreateDXFont((Font)textObject.Font.Clone());
            return control;
        }

        XRCrossBandBox ConvertBoxObject(Band band, BoxObject boxObject) {
            XRCrossBandBox control = CreateXRControl<XRCrossBandBox>(band, boxObject.Name);
            control.BorderWidth = XRConvert.Convert(boxObject.LineThickness, GraphicsDpi.Twips, GraphicsDpi.Pixel);
            control.BackColor = boxObject.FillColor;
            ConfigureCrossBandControl(control, boxObject);
            return control;
        }

        XRControl ConvertSubreport(Band band, SubreportObject subreportObject) {
            var control = CreateXRControl<XRSubreport>(band, subreportObject.Name);
            string subreportName = subreportObject.SubreportName;
            ReportDocument crystalSubreport = subreportObject.OpenSubreport(subreportName);
            if(crystalSubreport != null) {
                var subCrystalConverter = new CrystalConverter();
                subCrystalConverter.sourceCulture = sourceCulture;
                ConversionResult converterResult = subCrystalConverter.Convert(crystalSubreport);
                if(converterResult.TargetReport != null) {
                    control.ReportSource = converterResult.TargetReport;
                    ConvertSubreportLinks(control, subreportName, subCrystalConverter);
                    SubreportGenerated?.Invoke(this, new CrystalConverterSubreportGeneratedEventArgs(subreportName, control, converterResult.TargetReport));
                }
            }
            return control;
        }

        void ConvertSubreportLinks(XRSubreport control, string subreportName, CrystalConverter child) {
            List<SubreportLink> links;
            if(!subreportLinks.TryGetValue(subreportName, out links))
                return;
            foreach(SubreportLink link in links) {
                string targetName;
                Parameter target;
                if(!TryGetTextFieldName(link.LinkedParameterName, out targetName) ||
                    !child.parametersByOriginalNames.TryGetValue(targetName.TrimStart('?'), out target)) {
                    child.TargetReport.FilterString = "False";
                    Tracer.TraceError(NativeSR.TraceSource, "Subreport '" + subreportName + "' has an unresolved linked parameter '" + link.LinkedParameterName + "'; its output is suppressed.");
                    continue;
                }
                string sourceName;
                Parameter sourceParameter;
                if(TryGetTextFieldName(link.MainReportFieldName, out sourceName) && sourceName.StartsWith("?", StringComparison.Ordinal) &&
                    parametersByOriginalNames.TryGetValue(sourceName.Substring(1), out sourceParameter))
                    control.ParameterBindings.Add(new ParameterBinding(target.Name, sourceParameter));
                else {
                    string source = ResolveReportField(link.MainReportFieldName);
                    if(source == null) {
                        child.TargetReport.FilterString = "False";
                        Tracer.TraceError(NativeSR.TraceSource, "Subreport '" + subreportName + "' link source '" + link.MainReportFieldName + "' could not be resolved; its output is suppressed.");
                        continue;
                    }
                    control.ParameterBindings.Add(new ParameterBinding(target.Name, TargetReport.DataSource, source));
                }
                target.Visible = false;
            }
        }

        void SetControlBorder(XRControl control, Border border) {
            if(border.BackgroundColor != Color.White)
                control.BackColor = border.BackgroundColor;
            if(border.BorderColor != Color.Black)
                control.BorderColor = border.BorderColor;

            if(border.BottomLineStyle != LineStyle.NoLine)
                control.Borders |= BorderSide.Bottom;
            if(border.TopLineStyle != LineStyle.NoLine)
                control.Borders |= BorderSide.Top;
            if(border.LeftLineStyle != LineStyle.NoLine)
                control.Borders |= BorderSide.Left;
            if(border.RightLineStyle != LineStyle.NoLine)
                control.Borders |= BorderSide.Right;
        }

        void ConvertReportObjectProperties(XRControl control, ReportObject reportObject) {
            if(string.IsNullOrEmpty(control.Name))
                SetControlName(control, reportObject.Name);
            SetParentStyleUsing(control, false);

            control.LeftF = TwipsToHOIF(reportObject.Left);
            control.TopF = TwipsToHOIF(reportObject.Top);
            if(control is XRCrossBandLine && reportObject is LineObject) {
                control.WidthF = TwipsToHOIF(((LineObject)reportObject).LineThickness);
            } else {
                control.WidthF = TwipsToHOIF(reportObject.Width);
            }
            control.HeightF = TwipsToHOIF(reportObject.Height);
            control.CanGrow = reportObject.ObjectFormat.EnableCanGrow;
            control.Visible = !reportObject.ObjectFormat.EnableSuppress;

            control.TextAlignment = CrystalTypeConverter.GetTextAlignment(reportObject.ObjectFormat.HorizontalAlignment);
            SetControlBorder(control, reportObject.Border);

            string navigationUrl;
            if(TryGetNavigationUrl(reportObject.ObjectFormat, out navigationUrl)) {
                control.NavigateUrl = navigationUrl;
            }
        }

        void AddDataBinding(XRControl control, string property, string crystalFormulaName, bool isGrouping = false, bool isFormula = false) {
            string optimizedDataMember = GetActualDataMember(crystalFormulaName, control.Name, isGrouping, isFormula);
            if(optimizedDataMember != null)
                control.DataBindings.Add(property, TargetReport.DataSource, optimizedDataMember);
        }

        string GetActualDataMember(string crystalFormulaName, string controlName, bool isGrouping = false, bool isFormula = false) {
            string dataMember = crystalFormulaName;
            if(isGrouping) {
                dataMember = dataMember.Replace("GroupName ", string.Empty).Trim('(', ')');
                int indexOfComma = dataMember.IndexOf(",");
                if(indexOfComma >= 0) {
                    string groupBy = dataMember.Substring(indexOfComma + 1).Trim(' ');
                    dataMember = dataMember.Substring(0, indexOfComma);
                    string dailyField;
                    if(dateGroupingFields.TryGetValue(GetDateGroupingKey(dataMember, groupBy), out dailyField)) {
                        Tracer.TraceWarning(NativeSR.TraceSource, "Control '" + controlName + "' uses the converted daily date group; review its displayed date format against the Crystal group label.");
                        return dailyField;
                    }
                    Tracer.TraceError(NativeSR.TraceSource, string.Format(Messages.Warning_DataBinding_GroupByKindNotSupported_Format, controlName, groupBy));
                }
                string groupField = ResolveReportField(dataMember);
                if(groupField != null)
                    return groupField;
            }
            dataMember = dataMember.Trim('{', '}');
            string resultDataMember;
            if(isFormula) {
                if(dataMember.StartsWith("%")) {
                    Tracer.TraceError(NativeSR.TraceSource, string.Format(Messages.Warning_DataBinding_SqlExpressionFieldNotSupported_Format, dataMember, controlName));
                    return null;
                }
                string formulaName = dataMember.TrimStart('@');
                CalculatedField calculatedField = GetCalculatedFieldByFormula(formulaName);
                if(calculatedField == null) {
                    Tracer.TraceError(NativeSR.TraceSource, string.Format(Messages.Warning_CalculatedField_FormulaNotFound_Format, formulaName, controlName));
                    return null;
                }
                return EmbeddedFieldsHelper.GetDataMember(calculatedField.DataMember, calculatedField.Name);
            } else if(sqlSelectQueryColumnsByCrystalTableColumns.TryGetValue(dataMember, out resultDataMember))
                return resultDataMember;
            string[] parts = dataMember.Split(DotSeparator, 2);
            resultDataMember = parts.Length == 2
                ? parts[1]
                : dataMember;
            return EmbeddedFieldsHelper.GetDataMember(TargetReport.DataMember, resultDataMember);
        }

        void AddParameterBinding(XRControl control, FieldDefinition fieldDefinition) {
            string dataMember = fieldDefinition.FormulaName.Trim('{', '?', '}');
            Parameter parameter;
            if(parametersByOriginalNames.TryGetValue(dataMember, out parameter)) {
                control.DataBindings.Add(new XRBinding(parameter, "Text", string.Empty));
            } else {
                Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_Binding_CanNotResolve_Format, fieldDefinition.Name, fieldDefinition.FormulaName));
                control.Text = Messages.Control_CantResolveBinding;
            }
        }

        KeyValuePair<string, Parameter> ConvertParameter(ParameterFieldDefinition crystalParameter, Tables crystalDatabaseTables) {
            var result = new Parameter {
                Type = CrystalTypeConverter.GetXRParameterType(crystalParameter.ValueType, crystalParameter.Name),
                Visible = crystalParameter.ParameterFieldUsage2.HasFlag(ParameterFieldUsage2.ShowOnPanel),
                Description = crystalParameter.PromptText,
                MultiValue = crystalParameter.EnableAllowMultipleValue,
                Value = GetXRParameterValue(crystalParameter),
                AllowNull = crystalParameter.EnableNullValue
            };
            string parameterName = crystalParameter.Name.TrimStart('@');
            NamingMapper.GenerateAndAssignXRControlName(result, parameterName);
            if(crystalParameter.DefaultValues != null && crystalParameter.DefaultValues.Count > 0) {
                if(crystalParameter.DefaultValues.Count == 1 && crystalParameter.DefaultValues[0] is ParameterDiscreteValue) {
                    result.Value = ((ParameterDiscreteValue)crystalParameter.DefaultValues[0]).Value;
                } else {
                    var settings = new StaticListLookUpSettings();
                    IEnumerable<LookUpValue> lookupValues = crystalParameter.DefaultValues
                        .OfType<ParameterDiscreteValue>()
                        .Select(x => new LookUpValue(x.Value, x.Description));
                    settings.LookUpValues.AddRange(lookupValues);
                    result.LookUpSettings = settings;
                }
            } else if(crystalParameter.Attributes.ContainsKey("FieldID")) {
                var fieldId = (string)crystalParameter.Attributes["FieldID"];
                string[] parts = fieldId.Split(DotSeparator, 2);
                string crystalTableName = parts[0];
                Tuple<SqlDataSource, SqlQuery> queryDefenition;
                sqlQueriesByCrystalTableNames.TryGetValue(crystalTableName, out queryDefenition);
                if(queryDefenition != null && parts.Length == 2) {
                    string dataMember = queryDefenition.Item2?.Name
                        ?? GenerateDataMember(queryDefenition.Item1, crystalDatabaseTables, crystalTableName, new[] { parts[1] });
                    string valueMember = parts[1];
                    string mappedQueryColumnName;
                    if(sqlSelectQueryColumnsByCrystalTableColumns.TryGetValue(fieldId, out mappedQueryColumnName)) {
                        string[] mappedQueryColumnNameArray = mappedQueryColumnName.Split(DotSeparator, 2);
                        if(mappedQueryColumnNameArray.Length == 2)
                            valueMember = mappedQueryColumnNameArray[1];
                    }
                    var settings = new DynamicListLookUpSettings {
                        DataSource = queryDefenition.Item1,
                        DataMember = dataMember,
                        ValueMember = valueMember,
                        DisplayMember = valueMember
                    };
                    result.LookUpSettings = settings;
                } else {
                    Tracer.TraceWarning(NativeSR.TraceSource, string.Format(Messages.Warning_ParameterLookups_CanNotFindTable_Format, crystalTableName, result));
                }
            }
            return new KeyValuePair<string, Parameter>(crystalParameter.Name, result);
        }

        static object GetXRParameterValue(ParameterFieldDefinition crystalParameter) {
            IEnumerable<object> values = crystalParameter.CurrentValues
                .OfType<ParameterDiscreteValue>()
                .Select(x => x.Value);
            return crystalParameter.EnableAllowMultipleValue
                ? values.ToArray()
                : values.FirstOrDefault();
        }

        static T GetRasObject<T>(EngineObjectBase crystalObjectBase)
            where T : class {
            var rasObjectProperty = typeof(EngineObjectBase).GetProperty("RasObject", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            T value = rasObjectProperty.GetValue(crystalObjectBase, null) as T;
            return value;
        }

        static bool TryGetNavigationUrl(EngineObjectBase objectFormat, out string navigationUrl) {
            navigationUrl = null;
            var value = GetRasObject<CrReport.ISCRObjectFormat>(objectFormat);
            if(value != null && value.HyperlinkType == CrReport.CrHyperlinkTypeEnum.crHyperlinkTypeWebsite && !string.IsNullOrEmpty(value.HyperlinkText)) {
                navigationUrl = value.HyperlinkText;
                return true;
            }
            return false;
        }
    }
}
#endif

#endregion
