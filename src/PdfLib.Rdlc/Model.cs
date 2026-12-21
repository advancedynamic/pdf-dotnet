using System.Collections.Generic;
using PdfLib.Layout;
using PdfLib.Rdlc.Expressions;

namespace PdfLib.Rdlc
{
    // The parsed report. Immutable after loading, so one instance can render on several threads.

    internal sealed class BorderSide
    {
        public Expression? Color;
        public Expression? Style;
        public Expression? Width;
    }

    internal sealed class StyleDef
    {
        /// <summary>Simple properties such as FontSize or TextAlign, by element name.</summary>
        public readonly Dictionary<string, Expression> Values = new Dictionary<string, Expression>();

        /// <summary>All, left, right, top, bottom.</summary>
        public readonly BorderSide?[] Borders = new BorderSide?[5];
    }

    internal abstract class Item
    {
        public string Name = "";
        public double Top, Left, Width, Height;
        public int ZIndex;
        public StyleDef Style = new StyleDef();
        public Expression? Hidden;
        public bool HiddenByToggle;
        public bool KeepTogether;
    }

    internal sealed class Run
    {
        public Expression Value = null!;
        public StyleDef Style = new StyleDef();
        public bool Html;
    }

    internal sealed class Paragraph
    {
        public readonly List<Run> Runs = new List<Run>();
        public StyleDef Style = new StyleDef();
        public Expression? SpaceBefore, SpaceAfter, LeftIndent;
    }

    internal sealed class TextboxItem : Item
    {
        public readonly List<Paragraph> Paragraphs = new List<Paragraph>();
        public bool CanGrow, CanShrink;
    }

    internal sealed class ImageItem : Item
    {
        public Expression Value = null!;
        public string Sizing = "AutoSize";
    }

    internal sealed class LineItem : Item
    {
    }

    internal sealed class RectangleItem : Item
    {
        public List<Item> Items = new List<Item>();
    }

    internal sealed class SortRule
    {
        public Expression Value = null!;
        public bool Descending;
    }

    internal sealed class FilterRule
    {
        public Expression Value = null!;
        public string Operator = "Equal";
        public readonly List<Expression> Operands = new List<Expression>();
    }

    internal sealed class Member
    {
        public string? GroupName;
        public bool HasGroup;
        public readonly List<Expression> GroupBy = new List<Expression>();

        /// <summary>Set for a recursive group: the key of the parent instance.</summary>
        public Expression? ParentKey;
        public readonly List<FilterRule> Filters = new List<FilterRule>();
        public readonly List<SortRule> Sort = new List<SortRule>();
        public Item? Header;
        public double HeaderSize;
        public readonly List<Member> Members = new List<Member>();
        public Expression? Hidden;
        public bool HiddenByToggle;
        public bool RepeatOnNewPage, KeepTogether;
        public string KeepWithGroup = "None";

        /// <summary>Body row or column index of a member without children.</summary>
        public int Leaf = -1;
    }

    internal sealed class Cell
    {
        public Item? Content;
        public int ColSpan = 1, RowSpan = 1;
    }

    internal sealed class CornerCell
    {
        public Item? Content;
        public int Row, Column, RowSpan = 1, ColSpan = 1;
    }

    internal sealed class TablixItem : Item
    {
        public readonly List<double> Columns = new List<double>();
        public readonly List<double> RowHeights = new List<double>();
        public readonly List<List<Cell>> Rows = new List<List<Cell>>();
        public readonly List<Member> ColumnMembers = new List<Member>();
        public readonly List<Member> RowMembers = new List<Member>();
        public readonly List<CornerCell> Corner = new List<CornerCell>();
        public readonly List<FilterRule> Filters = new List<FilterRule>();
        public readonly List<SortRule> Sort = new List<SortRule>();
        public string? DataSetName;
        public bool RepeatColumnHeaders, RepeatRowHeaders;
        public Expression? NoRowsMessage;
    }

    internal sealed class FieldDef
    {
        public string Name = "";
        public string? Column;
        public Expression? Calculated;
    }

    internal sealed class DataSetDef
    {
        public string Name = "";
        public readonly List<FieldDef> Fields = new List<FieldDef>();
        public readonly List<FilterRule> Filters = new List<FilterRule>();
    }

    internal sealed class ParameterDef
    {
        public string Name = "";
        public string DataType = "String";
        public bool Nullable, MultiValue;
        public readonly List<Expression> Defaults = new List<Expression>();
    }

    internal sealed class Band
    {
        public double Height;
        public List<Item> Items = new List<Item>();
        public StyleDef Style = new StyleDef();
        public bool OnFirstPage = true, OnLastPage = true;
    }

    internal sealed class ReportDefinition
    {
        public string Name = "";
        public Band Body = new Band();
        public Band? Header, Footer;
        public double PageWidth = 612, PageHeight = 792, Left, Right, Top, Bottom;
        public StyleDef PageStyle = new StyleDef();
        public Expression? Language;
        public bool ConsumeContainerWhitespace;
        public readonly List<DataSetDef> DataSets = new List<DataSetDef>();
        public readonly List<ParameterDef> Parameters = new List<ParameterDef>();
        public readonly Dictionary<string, PngImage> Images = new Dictionary<string, PngImage>(System.StringComparer.OrdinalIgnoreCase);
    }
}
