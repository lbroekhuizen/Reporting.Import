using System;
using System.Collections.Generic;
using DevExpress.Data.Filtering;
using DevExpress.XtraReports.Parameters;
using DevExpress.XtraReports.UI;

namespace DevExpress.XtraReports.Design.Import.CrystalFormula {
    class FormulaConverter : DevExpress.Data.Filtering.Helpers.ClientCriteriaVisitorBase {
        readonly CalculatedField currentCalculatedField;
        readonly List<OperandProperty> formulae;
        readonly Func<string, CalculatedField> getCalculatedField;
        readonly Dictionary<string, string> map;
        readonly string dataMember;
        readonly Dictionary<string, Parameter> parametersByOriginalNames;
        readonly string originalFormulaName;

        public FormulaConverter(CalculatedField currentCalculatedField, List<OperandProperty> formulae, Func<string, CalculatedField> getCalculatedField, Dictionary<string, string> map, Dictionary<string, Parameter> parametersByOriginalNames, string originalFormulaName = null) {
            this.currentCalculatedField = currentCalculatedField;
            this.formulae = formulae;
            this.getCalculatedField = getCalculatedField;
            this.map = map;
            if(!string.IsNullOrEmpty(currentCalculatedField.DataMember))
                dataMember = currentCalculatedField.DataMember + ".";
            this.parametersByOriginalNames = parametersByOriginalNames;
            this.originalFormulaName = originalFormulaName ?? currentCalculatedField.Name;
        }
        protected override CriteriaOperator Visit(OperandProperty theOperand) {
            if(formulae.Contains(theOperand)) {
                CalculatedField calculatedField = getCalculatedField(theOperand.PropertyName);
                System.Diagnostics.Debug.Assert(calculatedField != null, string.Format(Messages.Warning_CalculatedField_FormulaNotFound_Format, theOperand.PropertyName, currentCalculatedField.Name));
                System.Diagnostics.Debug.Assert(calculatedField.DataMember.StartsWith(currentCalculatedField.DataMember), $"CalculatedField '{currentCalculatedField.Name}' can not use the '{calculatedField.Name}' with '{calculatedField.DataMember}' DataMember.");
                return new OperandProperty(calculatedField?.Name ?? theOperand.PropertyName);
            }
            string mapPropertyName;
            if(map.TryGetValue(theOperand.PropertyName, out mapPropertyName))
                return new OperandProperty(CleanDataMember(mapPropertyName));
            if(!string.IsNullOrEmpty(theOperand.PropertyName) && theOperand.PropertyName.IndexOf('.') >= 0)
                return new OperandValue(null);
            return base.Visit(theOperand);
        }
        protected override CriteriaOperator Visit(OperandValue theOperand) {
            var operandParameter = theOperand as OperandParameter;
            if(!ReferenceEquals(operandParameter, null)) {
                Parameter parameter;
                if(parametersByOriginalNames.TryGetValue(operandParameter.ParameterName, out parameter))
                    return new OperandParameter(parameter.Name);
                else
                    throw new InvalidOperationException(string.Format(Messages.Warning_CalculatedField_ParameterNotFound_Format, operandParameter.ParameterName, originalFormulaName));
            }
            return base.Visit(theOperand);
        }
        string CleanDataMember(string propertyName) {
            if(string.IsNullOrEmpty(dataMember))
                return propertyName;
            if(propertyName.StartsWith(dataMember, StringComparison.Ordinal))
                return propertyName.Substring(dataMember.Length);
            return propertyName;
        }
    }
}
