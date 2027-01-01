using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PdfLib.Exception;
using PdfLib.Parser.Objects;

namespace PdfLib.Extraction
{
    /// <summary>Runs the operators of a page that matter for text and collects the words with their positions.</summary>
    internal sealed class ContentInterpreter
    {
        /// <summary>Largest size of the content of a page with its forms.</summary>
        public const int MaxBytes = 64 * 1024 * 1024;

        private const int MaxFormDepth = 20;
        private const int MaxStates = 1000;
        private const int MaxOperations = 5_000_000;

        /// <summary>Number of operations that drawing a form counts for.</summary>
        private const int FormCost = 100;

        private const int MaxTextBytes = 1_000_000;

        /// <summary>A code can stand for a long text, so the result has a limit of its own.</summary>
        private const int MaxTextLength = 10_000_000;

        private const int MaxWords = 100_000;

        /// <summary>Distance between two characters that ends a word, in parts of the font size.</summary>
        private const double WordGap = 0.15;

        /// <summary>Text further away or larger than this is ignored.</summary>
        private const double Limit = 1e7;

        private readonly ObjectResolver _resolver;
        private readonly Func<PdfDictionary, TextFont> _loadFont;
        private readonly TextFont _fallback = TextFont.CreateFallback();
        private readonly List<State> _states = new List<State>();
        private readonly List<(string? Text, int First)> _marks = new List<(string?, int)>();
        private readonly HashSet<PdfStream> _activeForms = new HashSet<PdfStream>();
        private readonly List<TextPiece> _pieces = new List<TextPiece>();

        private State _state;
        private Matrix _textMatrix = Matrix.Identity;
        private Matrix _lineMatrix = Matrix.Identity;
        private TextPiece? _word;
        private double _endX;
        private double _endY;
        private bool _hasSpace;
        private long _byteCount;
        private int _operationCount;
        private int _textByteCount;
        private int _textLength;

        /// <param name="resolver">Access to the document.</param>
        /// <param name="loadFont">Gets the font of a dictionary.</param>
        /// <param name="matrix">From user space to the page as displayed.</param>
        public ContentInterpreter(ObjectResolver resolver, Func<PdfDictionary, TextFont> loadFont, Matrix matrix)
        {
            _resolver = resolver;
            _loadFont = loadFont;
            _state = new State { Matrix = matrix, Scale = 1 };
        }

        public List<TextPiece> Run(byte[] content, PdfDictionary? resources)
        {
            Execute(content, resources);
            EndWord();
            while (_marks.Count > 0)
                EndMark();
            return _pieces;
        }

        private void Execute(byte[] content, PdfDictionary? resources)
        {
            _byteCount += content.Length;
            if (_byteCount > MaxBytes)
                throw ParserException.CorruptedFile("The content of a page is too large");

            var tokenizer = new ContentTokenizer(content);
            var stateCount = _states.Count;
            var markCount = _marks.Count;
            while (tokenizer.Next() is string name)
            {
                if (++_operationCount > MaxOperations)
                    throw ParserException.CorruptedFile("The content of a page has too many operations");
                Operate(name, tokenizer.Operands, resources, stateCount, markCount);
            }

            // Content has to leave the stacks as it found them.
            if (_states.Count > stateCount)
            {
                _state = _states[stateCount];
                _states.RemoveRange(stateCount, _states.Count - stateCount);
            }
            while (_marks.Count > markCount)
                EndMark();
        }

        private void Operate(string name, List<object?> operands, PdfDictionary? resources, int stateCount, int markCount)
        {
            object? Get(int index) => index < operands.Count ? operands[index] : null;
            switch (name)
            {
                case "Tj":
                    Show(Get(0));
                    break;
                case "TJ":
                    ShowWithAdjustments(Get(0));
                    break;
                case "'":
                    NextLine(0, -_state.Leading);
                    Show(Get(0));
                    break;
                case "\"":
                    _state.WordSpacing = ToNumber(Get(0));
                    _state.CharSpacing = ToNumber(Get(1));
                    NextLine(0, -_state.Leading);
                    Show(Get(2));
                    break;
                case "Td":
                    NextLine(ToNumber(Get(0)), ToNumber(Get(1)));
                    break;
                case "TD":
                    _state.Leading = -ToNumber(Get(1));
                    NextLine(ToNumber(Get(0)), -_state.Leading);
                    break;
                case "T*":
                    NextLine(0, -_state.Leading);
                    break;
                case "Tm":
                    if (ToMatrix(operands) is Matrix text)
                        _textMatrix = _lineMatrix = text;
                    break;
                case "BT":
                    _textMatrix = _lineMatrix = Matrix.Identity;
                    break;
                case "Tf":
                    SelectFont(Get(0) as PdfName, resources);
                    _state.Size = ToNumber(Get(1));
                    break;
                case "Tc":
                    _state.CharSpacing = ToNumber(Get(0));
                    break;
                case "Tw":
                    _state.WordSpacing = ToNumber(Get(0));
                    break;
                case "Tz":
                    _state.Scale = operands.Count > 0 ? ToNumber(Get(0)) / 100 : 1;
                    break;
                case "TL":
                    _state.Leading = ToNumber(Get(0));
                    break;
                case "Ts":
                    _state.Rise = ToNumber(Get(0));
                    break;
                case "q":
                    if (_states.Count >= MaxStates)
                        throw ParserException.CorruptedFile("Graphics states are nested too deeply");
                    _states.Add(_state);
                    break;
                case "Q":
                    if (_states.Count > stateCount)
                    {
                        _state = _states[_states.Count - 1];
                        _states.RemoveAt(_states.Count - 1);
                    }
                    break;
                case "cm":
                    if (ToMatrix(operands) is Matrix matrix)
                        _state.Matrix = matrix.Multiply(_state.Matrix);
                    break;
                case "gs":
                    ApplyGraphicsState(Get(0) as PdfName, resources);
                    break;
                case "Do":
                    DrawForm(Get(0) as PdfName, resources);
                    break;
                case "BMC":
                case "BDC":
                    if (_marks.Count >= MaxStates)
                        throw ParserException.CorruptedFile("Marked content is nested too deeply");
                    var replacement = GetActualText(Get(1), resources);
                    if (replacement != null)
                        EndWord();
                    _marks.Add((replacement, _pieces.Count));
                    break;
                case "EMC":
                    if (_marks.Count > markCount)
                        EndMark();
                    break;
            }
        }

        private void Show(object? operand)
        {
            var font = _state.Font;
            var fontSize = _state.Size;
            if (!(operand is PdfString text) || font == null || fontSize == 0)
                return;

            _textByteCount += text.Bytes.Length;
            if (_textByteCount > MaxTextBytes)
                throw ParserException.CorruptedFile("The text of a page is too large");

            var matrix = _textMatrix.Multiply(_state.Matrix);
            var isVertical = font.IsVertical;
            var size = Math.Abs(fontSize) * font.SizeFactor * GetLength(matrix.C, matrix.D);

            // The direction in which the text advances, and the length of one text unit.
            var directionX = isVertical ? -matrix.C * fontSize : matrix.A * fontSize * _state.Scale;
            var directionY = isVertical ? -matrix.D * fontSize : matrix.B * fontSize * _state.Scale;
            var length = GetLength(directionX, directionY);
            var isVisible = length > 1e-6 && size > 1e-3 && size < Limit && length < Limit;
            var unitX = isVisible ? directionX / length : 1;
            var unitY = isVisible ? directionY / length : 0;
            var angle = Math.Atan2(unitY, unitX) * 180 / Math.PI;

            double tx = 0, ty = 0;
            foreach (var glyph in font.Decode(text.Value))
            {
                var spacing = _state.CharSpacing + (glyph.IsSpace ? _state.WordSpacing : 0);
                var x = tx;
                var y = isVertical ? ty : _state.Rise;
                var extent = isVertical ? length : glyph.Width / 1000 * length;
                if (isVertical)
                    ty += -fontSize + spacing;
                else
                    tx += (glyph.Width / 1000 * fontSize + spacing) * _state.Scale;
                if (!isVisible)
                    continue;

                var (pageX, pageY) = matrix.Apply(x, y);
                if (Math.Abs(pageX) < Limit && Math.Abs(pageY) < Limit && extent < Limit)
                {
                    var (nextX, nextY) = matrix.Apply(tx, isVertical ? ty : y);
                    AddGlyph(glyph.Text, pageX, pageY, extent, size, angle, unitX, unitY, nextX, nextY);
                }
            }

            _textMatrix = _textMatrix.Move(tx, ty);
        }

        /// <summary>Appends a character to the current word or starts a new one.</summary>
        private void AddGlyph(
            string text, double x, double y, double extent, double size, double angle,
            double unitX, double unitY, double nextX, double nextY)
        {
            if (text.Length == 0)
                return;
            if (text.All(IsSpace))
            {
                EndWord();
                _hasSpace = true;
                return;
            }

            var font = _state.Font ?? _fallback;
            if (_word != null)
            {
                var along = (x - _endX) * unitX + (y - _endY) * unitY;
                var across = (y - _endY) * unitX - (x - _endX) * unitY;
                if (_word.Font != font || Math.Abs(_word.Angle - angle) > 0.5 ||
                    Math.Abs(_word.Size - size) > 0.02 * size || Math.Abs(across) > 0.05 * size ||
                    along > WordGap * size || along < -0.3 * size)
                    EndWord();
            }

            if (_word == null)
            {
                if (_pieces.Count >= MaxWords)
                    throw ParserException.CorruptedFile("A page has too many words");
                _word = new TextPiece(x, y, size, angle, font, _pieces.Count) { IsAfterSpace = _hasSpace };
                _hasSpace = false;
            }

            CountText(text);
            _word.Append(text);
            _word.Width = (x - _word.X) * unitX + (y - _word.Y) * unitY + extent;

            // Small letter spacing belongs to the word. Wide spacing separates its letters.
            var advance = (nextX - x) * unitX + (nextY - y) * unitY;
            if (advance > extent + 0.5 * size)
                advance = extent;
            _endX = x + advance * unitX;
            _endY = y + advance * unitY;
        }

        private void CountText(string text)
        {
            _textLength += text.Length;
            if (_textLength > MaxTextLength)
                throw ParserException.CorruptedFile("The text of a page is too large");
        }

        private static bool IsSpace(char c) => char.IsWhiteSpace(c) || c == '\u200B' || c == '\u180E';

        private void EndWord()
        {
            if (_word != null)
                _pieces.Add(_word);
            _word = null;
        }

        private void ShowWithAdjustments(object? operand)
        {
            if (!(operand is List<object?> items))
                return;

            foreach (var item in items)
            {
                if (item is PdfString)
                {
                    Show(item);
                }
                else if (item is long || item is double)
                {
                    var distance = -Convert.ToDouble(item) / 1000 * _state.Size;
                    _textMatrix = _state.Font?.IsVertical == true
                        ? _textMatrix.Move(0, distance)
                        : _textMatrix.Move(distance * _state.Scale, 0);
                }
            }
        }

        private void NextLine(double x, double y) => _textMatrix = _lineMatrix = _lineMatrix.Move(x, y);

        private void SelectFont(PdfName? name, PdfDictionary? resources)
        {
            var dictionary = name == null ? null : _resolver.GetDictionary(_resolver.GetDictionary(resources, "Font"), name.Value);
            _state.Font = dictionary == null ? _fallback : _loadFont(dictionary);
        }

        private void ApplyGraphicsState(PdfName? name, PdfDictionary? resources)
        {
            if (name == null)
                return;

            var state = _resolver.GetDictionary(_resolver.GetDictionary(resources, "ExtGState"), name.Value);
            var items = _resolver.GetItems(state?.Get("Font"));
            if (items != null && items.Count > 1 && ObjectResolver.AsDictionary(items[0]) is PdfDictionary font &&
                items[1] is PdfNumber size)
            {
                _state.Font = _loadFont(font);
                _state.Size = Matrix.Clamp(size.Value);
            }
        }

        private void DrawForm(PdfName? name, PdfDictionary? resources)
        {
            var form = name == null ? null : _resolver.GetStream(_resolver.GetDictionary(resources, "XObject"), name.Value);
            if (form == null || _resolver.GetName(form, "Subtype") != "Form" || _activeForms.Contains(form))
                return; // An image, or a form that draws itself.
            if (_activeForms.Count >= MaxFormDepth)
                throw ParserException.CorruptedFile("Form XObjects are nested too deeply");

            _operationCount += FormCost;
            var (state, textMatrix, lineMatrix) = (_state, _textMatrix, _lineMatrix);
            if (_resolver.GetNumbers(form, "Matrix", 6) is double[] matrix)
                _state.Matrix = Matrix.FromValues(matrix).Multiply(_state.Matrix);

            _activeForms.Add(form);
            // A form without resources of its own uses those of the page.
            Execute(_resolver.Decode(form), _resolver.GetDictionary(form, "Resources") ?? resources);
            _activeForms.Remove(form);

            (_state, _textMatrix, _lineMatrix) = (state, textMatrix, lineMatrix);
        }

        /// <summary>Gets the replacement text of marked content.</summary>
        private string? GetActualText(object? properties, PdfDictionary? resources)
        {
            object? value = null;
            if (properties is Dictionary<string, object?> entries)
                entries.TryGetValue("ActualText", out value);
            else if (properties is PdfName name)
                value = _resolver.Resolve(
                    _resolver.GetDictionary(_resolver.GetDictionary(resources, "Properties"), name.Value)?.Get("ActualText"));
            if (!(value is PdfString text))
                return null;

            var bytes = text.Bytes;
            string result;
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                result = bytes.Length == 3 ? "" : Encodings.FromUtf16(text.Value.Substring(2));
            }
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                try
                {
                    result = new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }
            else
            {
                result = PdfDocEncoding.Decode(bytes);
            }

            var clean = new StringBuilder(result.Length);
            foreach (var c in result)
            {
                if (c == '\t' || c == '\n' || c == '\r')
                    clean.Append(' ');
                else if (c >= ' ' && c != 0x7F)
                    clean.Append(c);
            }

            return clean.ToString();
        }

        /// <summary>Closes marked content and puts its replacement text in place of what was drawn.</summary>
        private void EndMark()
        {
            var (text, first) = _marks[_marks.Count - 1];
            _marks.RemoveAt(_marks.Count - 1);
            if (text == null)
                return;

            EndWord();
            var replacement = text.Trim(' ');
            first = Math.Min(first, _pieces.Count);
            if (first == _pieces.Count || replacement.Length == 0)
            {
                _pieces.RemoveRange(first, _pieces.Count - first);
                _hasSpace |= text.Length > 0;
                return;
            }

            CountText(replacement);
            var piece = _pieces[first];
            var last = _pieces[_pieces.Count - 1];
            _pieces.RemoveRange(first + 1, _pieces.Count - first - 1);
            piece.Text = replacement;
            piece.Width = Math.Max(piece.Width, GetLength(last.X - piece.X, last.Y - piece.Y) + last.Width);
        }

        private static double GetLength(double x, double y) => Math.Sqrt(x * x + y * y);

        private static Matrix? ToMatrix(List<object?> operands) =>
            operands.Count < 6 ? (Matrix?)null : Matrix.FromValues(operands.Take(6).Select(ToNumber).ToArray());

        private static double ToNumber(object? value) =>
            value is long integer ? Matrix.Clamp(integer) : value is double real ? Matrix.Clamp(real) : 0;

        /// <summary>The part of the graphics state that matters for text.</summary>
        private struct State
        {
            public Matrix Matrix;
            public TextFont? Font;
            public double Size;
            public double CharSpacing;
            public double WordSpacing;
            public double Scale;
            public double Leading;
            public double Rise;
        }
    }
}
