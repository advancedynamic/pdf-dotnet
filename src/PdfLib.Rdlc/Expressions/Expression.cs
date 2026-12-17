using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PdfLib.Rdlc.Expressions
{
    internal delegate object? Node(Context context);

    /// <summary>A report value: a constant, or a VB expression compiled to delegates.</summary>
    internal sealed class Expression
    {
        private readonly Node? _node;
        private readonly string? _constant;

        private Expression(string source, string element, Node? node)
        {
            Source = source;
            Element = element;
            _node = node;
            _constant = node == null ? source : null;
        }

        public string Source { get; }
        public string Element { get; }
        public bool IsConstant => _node == null;

        public static Expression Parse(string source, string reportName, string element, RdlcFunctions? functions)
        {
            if (!source.StartsWith("=", StringComparison.Ordinal)) return new Expression(source, element, null);
            try
            {
                return new Expression(source, element, new Parser(source.Substring(1), functions).ParseAll());
            }
            catch (FormatException ex)
            {
                throw new RdlcException(reportName, element, ex.Message + " Expression: " + Short(source), ex);
            }
        }

        public object? Evaluate(Context context)
        {
            if (_node == null) return _constant;
            try
            {
                return _node(context);
            }
            catch (System.Exception ex) when (ex is not RdlcException && context.Session.Mark)
            {
                context.Session.Warn(Element, context, Describe(ex) + " Expression: " + Short(Source));
                return CellError.Value;
            }
            catch (System.Exception ex) when (ex is not RdlcException)
            {
                throw new RdlcException(context.Session.ReportName, Element,
                    ex.Message + " Expression: " + Short(Source), ex);
            }
        }

        /// <summary>A description that cannot leak data: exception messages often quote the value.</summary>
        public static string Describe(System.Exception ex) => ex switch
        {
            FormatException => "A value has the wrong format, for example text where a number or date is expected.",
            InvalidCastException => "A value has the wrong type.",
            DivideByZeroException => "Division by zero.",
            OverflowException => "A number is out of range.",
            ArgumentException or IndexOutOfRangeException => "An argument is out of range.",
            _ => "Evaluation failed (" + ex.GetType().Name + ")."
        };

        private static string Short(string s) => s.Length > 200 ? s.Substring(0, 200) + "..." : s;
    }
}
