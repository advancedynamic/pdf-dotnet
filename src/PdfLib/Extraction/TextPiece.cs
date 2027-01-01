using System.Text;

namespace PdfLib.Extraction
{
    /// <summary>A word as it was drawn.</summary>
    internal sealed class TextPiece
    {
        private readonly StringBuilder _builder = new StringBuilder();
        private string? _text;

        public TextPiece(double x, double y, double size, double angle, TextFont font, int sequence)
        {
            X = x;
            Y = y;
            Size = size;
            Angle = angle;
            Font = font;
            Sequence = sequence;
        }

        public string Text
        {
            get => _text ??= _builder.ToString();
            set => _text = value;
        }

        public double X { get; }

        public double Y { get; }

        public double Size { get; }

        public double Angle { get; }

        public TextFont Font { get; }

        public int Sequence { get; }

        public double Width { get; set; }

        /// <summary>Gets or sets whether a space character was drawn directly before.</summary>
        public bool IsAfterSpace { get; set; }

        /// <summary>Gets or sets the position along the writing direction. The layout sets it.</summary>
        public double Start { get; set; }

        /// <summary>Gets or sets the position across the writing direction, growing towards the first line.</summary>
        public double Baseline { get; set; }

        public double End => Start + Width;

        public void Append(string text)
        {
            _builder.Append(text);
            _text = null;
        }
    }
}
