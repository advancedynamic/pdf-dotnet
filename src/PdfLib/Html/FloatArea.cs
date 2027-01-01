using System;
using System.Collections.Generic;
using PdfLib.Exception;

namespace PdfLib.Html
{
    /// <summary>
    /// Places the boxes with "float" of one area, and finds the room that they leave for lines. Y increases downwards.
    /// Calls for lines must come from top to bottom.
    /// </summary>
    internal sealed class FloatArea
    {
        private const double Epsilon = 0.001;
        private const long MaxSteps = 50_000_000;

        /// <summary>The boxes next to which there can be lines.</summary>
        private readonly List<Box> _boxes = new List<Box>();

        /// <summary>The boxes next to which another one can be placed.</summary>
        private readonly List<Box> _recent = new List<Box>();

        private double _leftBottom = double.NegativeInfinity;
        private double _rightBottom = double.NegativeInfinity;

        /// <summary>No box may be above one that comes before it.</summary>
        private double _lastTop = double.NegativeInfinity;

        private long _steps;

        /// <summary>Gets a value indicating whether there is nothing to flow around.</summary>
        public bool IsEmpty => _boxes.Count == 0;

        /// <summary>Gets the left and right end of the room at a height.</summary>
        public (double Left, double Right) GetRoom(double y, double left, double right)
        {
            RemoveAbove(_boxes, y);
            return FindRoom(_boxes, left, right);
        }

        /// <summary>Gets the next height at which there is more room, or null if there is none.</summary>
        public double? GetNext(double y)
        {
            RemoveAbove(_boxes, y);
            return _boxes.Count == 0 ? (double?)null : GetFirstBottom(_boxes);
        }

        /// <summary>Places a box as high as possible.</summary>
        public (double X, double Top) Place(bool isLeft, double width, double height, double y, double left, double right)
        {
            var top = Math.Max(y, _lastTop);
            double start, end;
            while (true)
            {
                RemoveAbove(_recent, top);
                (start, end) = FindRoom(_recent, left, right);
                if (_recent.Count == 0 || end - start >= width - Epsilon)
                    break;
                top = GetFirstBottom(_recent);
            }

            var x = isLeft ? start : Math.Max(start, end - width);
            _lastTop = top;
            if (width > Epsilon && height > Epsilon)
            {
                var box = new Box(isLeft, x, x + width, top + height);
                _boxes.Add(box);
                _recent.Add(box);
                if (isLeft)
                    _leftBottom = Math.Max(_leftBottom, box.Bottom);
                else
                    _rightBottom = Math.Max(_rightBottom, box.Bottom);
            }

            return (x, top);
        }

        /// <summary>Gets the height below the boxes on a side.</summary>
        /// <param name="side">Value of "clear".</param>
        public double GetBottom(string side)
        {
            switch (side)
            {
                case "left": return _leftBottom;
                case "right": return _rightBottom;
                case "both": return Math.Max(_leftBottom, _rightBottom);
                default: return double.NegativeInfinity;
            }
        }

        private void RemoveAbove(List<Box> boxes, double y)
        {
            _steps += boxes.Count;
            if (_steps > MaxSteps)
                throw new ConversionException("There are too many boxes with \"float\" next to each other");
            boxes.RemoveAll(box => box.Bottom <= y + Epsilon);
        }

        private static double GetFirstBottom(List<Box> boxes)
        {
            var bottom = double.MaxValue;
            foreach (var box in boxes)
                bottom = Math.Min(bottom, box.Bottom);
            return bottom;
        }

        private static (double Left, double Right) FindRoom(List<Box> boxes, double left, double right)
        {
            var (start, end) = (left, right);
            foreach (var box in boxes)
            {
                if (box.Left >= right - Epsilon || box.Right <= left + Epsilon)
                    continue;
                if (box.IsLeft)
                    start = Math.Max(start, box.Right);
                else
                    end = Math.Min(end, box.Left);
            }

            return (start, Math.Max(start, end));
        }

        private readonly struct Box
        {
            public Box(bool isLeft, double left, double right, double bottom)
            {
                IsLeft = isLeft;
                Left = left;
                Right = right;
                Bottom = bottom;
            }

            public bool IsLeft { get; }

            public double Left { get; }

            public double Right { get; }

            public double Bottom { get; }
        }
    }
}
