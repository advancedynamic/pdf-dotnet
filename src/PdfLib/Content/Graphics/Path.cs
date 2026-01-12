using System;
using System.Collections.Generic;

namespace PdfLib.Content.Graphics
{
    /// <summary>
    /// Represents a vector path that can be stroked or filled.
    /// </summary>
    public sealed class Path
    {
        private readonly List<PathOperation> _operations = new List<PathOperation>();
        private bool _closed;

        /// <summary>
        /// Creates a new path.
        /// </summary>
        public static Path Create()
        {
            return new Path();
        }

        /// <summary>
        /// Moves to a point (starts a new subpath).
        /// </summary>
        public Path MoveTo(double x, double y)
        {
            _operations.Add(new PathOperation("m", new[] { x, y }));
            return this;
        }

        /// <summary>
        /// Draws a line to a point.
        /// </summary>
        public Path LineTo(double x, double y)
        {
            _operations.Add(new PathOperation("l", new[] { x, y }));
            return this;
        }

        /// <summary>
        /// Draws a cubic Bezier curve.
        /// </summary>
        public Path CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            _operations.Add(new PathOperation("c", new[] { x1, y1, x2, y2, x3, y3 }));
            return this;
        }

        /// <summary>
        /// Draws a quadratic Bezier curve (converted to cubic).
        /// </summary>
        public Path QuadraticCurveTo(double cpx, double cpy, double x, double y)
        {
            if (_operations.Count == 0)
            {
                throw new InvalidOperationException("Cannot draw curve without a starting point");
            }

            var lastOp = _operations[_operations.Count - 1];
            var args = lastOp.Args;
            var x0 = args[args.Length - 2];
            var y0 = args[args.Length - 1];

            var cp1x = x0 + 2.0 / 3.0 * (cpx - x0);
            var cp1y = y0 + 2.0 / 3.0 * (cpy - y0);
            var cp2x = x + 2.0 / 3.0 * (cpx - x);
            var cp2y = y + 2.0 / 3.0 * (cpy - y);

            return CurveTo(cp1x, cp1y, cp2x, cp2y, x, y);
        }

        /// <summary>
        /// Draws an arc.
        /// </summary>
        public Path Arc(double cx, double cy, double radius, double startAngle, double endAngle, bool counterClockwise = false)
        {
            return EllipticArc(cx, cy, radius, radius, startAngle, endAngle, counterClockwise);
        }

        /// <summary>
        /// Draws an elliptic arc.
        /// </summary>
        public Path EllipticArc(double cx, double cy, double rx, double ry, double startAngle, double endAngle, bool counterClockwise = false)
        {
            if (counterClockwise)
            {
                var temp = startAngle;
                startAngle = endAngle;
                endAngle = temp;
            }

            var startRad = startAngle * Math.PI / 180;
            var endRad = endAngle * Math.PI / 180;

            var x0 = cx + rx * Math.Cos(startRad);
            var y0 = cy + ry * Math.Sin(startRad);

            if (_operations.Count == 0)
            {
                MoveTo(x0, y0);
            }
            else
            {
                LineTo(x0, y0);
            }

            var angleRange = endRad - startRad;
            var numSegments = (int)Math.Ceiling(Math.Abs(angleRange) / (Math.PI / 2));
            var segmentAngle = angleRange / numSegments;

            for (var i = 0; i < numSegments; i++)
            {
                var theta1 = startRad + i * segmentAngle;
                var theta2 = theta1 + segmentAngle;
                AddArcSegment(cx, cy, rx, ry, theta1, theta2);
            }

            return this;
        }

        private void AddArcSegment(double cx, double cy, double rx, double ry, double theta1, double theta2)
        {
            var dtheta = theta2 - theta1;
            var t = Math.Tan(dtheta / 2);
            var alpha = Math.Sin(dtheta) * (Math.Sqrt(4 + 3 * t * t) - 1) / 3;

            var x1 = cx + rx * Math.Cos(theta1);
            var y1 = cy + ry * Math.Sin(theta1);
            var x2 = cx + rx * Math.Cos(theta2);
            var y2 = cy + ry * Math.Sin(theta2);

            var cp1x = x1 - alpha * rx * Math.Sin(theta1);
            var cp1y = y1 + alpha * ry * Math.Cos(theta1);
            var cp2x = x2 + alpha * rx * Math.Sin(theta2);
            var cp2y = y2 - alpha * ry * Math.Cos(theta2);

            CurveTo(cp1x, cp1y, cp2x, cp2y, x2, y2);
        }

        /// <summary>
        /// Closes the current subpath.
        /// </summary>
        public Path Close()
        {
            _closed = true;
            return this;
        }

        /// <summary>
        /// Gets whether the path is closed.
        /// </summary>
        public bool IsClosed => _closed;

        /// <summary>
        /// Gets the operations.
        /// </summary>
        public IReadOnlyList<PathOperation> Operations => _operations;

        /// <summary>
        /// Applies the path to a content stream (without stroking or filling).
        /// </summary>
        public void ApplyTo(ContentStream stream)
        {
            foreach (var operation in _operations)
            {
                switch (operation.Op)
                {
                    case "m":
                        stream.MoveTo(operation.Args[0], operation.Args[1]);
                        break;
                    case "l":
                        stream.LineTo(operation.Args[0], operation.Args[1]);
                        break;
                    case "c":
                        stream.CurveTo(
                            operation.Args[0], operation.Args[1],
                            operation.Args[2], operation.Args[3],
                            operation.Args[4], operation.Args[5]);
                        break;
                }
            }

            if (_closed)
            {
                stream.ClosePath();
            }
        }

        /// <summary>
        /// Gets the bounding box of the path.
        /// </summary>
        public BoundingBox GetBoundingBox()
        {
            if (_operations.Count == 0)
            {
                return null;
            }

            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;

            foreach (var operation in _operations)
            {
                var args = operation.Args;
                for (var i = 0; i < args.Length; i += 2)
                {
                    if (args[i] < minX) minX = args[i];
                    if (args[i] > maxX) maxX = args[i];
                    if (args[i + 1] < minY) minY = args[i + 1];
                    if (args[i + 1] > maxY) maxY = args[i + 1];
                }
            }

            return new BoundingBox(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>
        /// Translates the path.
        /// </summary>
        public Path Translate(double dx, double dy)
        {
            var clone = new Path();
            clone._closed = _closed;

            foreach (var operation in _operations)
            {
                var newArgs = new double[operation.Args.Length];
                for (var i = 0; i < operation.Args.Length; i += 2)
                {
                    newArgs[i] = operation.Args[i] + dx;
                    newArgs[i + 1] = operation.Args[i + 1] + dy;
                }
                clone._operations.Add(new PathOperation(operation.Op, newArgs));
            }

            return clone;
        }

        /// <summary>
        /// Scales the path.
        /// </summary>
        public Path Scale(double sx, double sy, double cx = 0, double cy = 0)
        {
            var clone = new Path();
            clone._closed = _closed;

            foreach (var operation in _operations)
            {
                var newArgs = new double[operation.Args.Length];
                for (var i = 0; i < operation.Args.Length; i += 2)
                {
                    newArgs[i] = cx + (operation.Args[i] - cx) * sx;
                    newArgs[i + 1] = cy + (operation.Args[i + 1] - cy) * sy;
                }
                clone._operations.Add(new PathOperation(operation.Op, newArgs));
            }

            return clone;
        }
    }

    /// <summary>
    /// Represents a path operation.
    /// </summary>
    public sealed class PathOperation
    {
        /// <summary>
        /// Gets the operation type.
        /// </summary>
        public string Op { get; }

        /// <summary>
        /// Gets the arguments.
        /// </summary>
        public double[] Args { get; }

        /// <summary>
        /// Creates a new path operation.
        /// </summary>
        public PathOperation(string op, double[] args)
        {
            Op = op;
            Args = args;
        }
    }

    /// <summary>
    /// Represents a bounding box.
    /// </summary>
    public sealed class BoundingBox
    {
        /// <summary>
        /// Gets the X coordinate.
        /// </summary>
        public double X { get; }

        /// <summary>
        /// Gets the Y coordinate.
        /// </summary>
        public double Y { get; }

        /// <summary>
        /// Gets the width.
        /// </summary>
        public double Width { get; }

        /// <summary>
        /// Gets the height.
        /// </summary>
        public double Height { get; }

        /// <summary>
        /// Creates a new bounding box.
        /// </summary>
        public BoundingBox(double x, double y, double width, double height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }
}
