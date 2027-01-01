using System;

namespace PdfLib.Extraction
{
    /// <summary>A transformation matrix whose numbers stay in a range where calculations can not overflow.</summary>
    internal readonly struct Matrix
    {
        public static readonly Matrix Identity = new Matrix(1, 0, 0, 1, 0, 0);

        public Matrix(double a, double b, double c, double d, double e, double f)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            E = e;
            F = f;
        }

        public double A { get; }

        public double B { get; }

        public double C { get; }

        public double D { get; }

        public double E { get; }

        public double F { get; }

        public static Matrix FromValues(double[] values) => new Matrix(
            Clamp(values[0]), Clamp(values[1]), Clamp(values[2]), Clamp(values[3]), Clamp(values[4]), Clamp(values[5]));

        /// <summary>Applies this matrix first and then the other one.</summary>
        public Matrix Multiply(Matrix other) => new Matrix(
            Clamp(A * other.A + B * other.C),
            Clamp(A * other.B + B * other.D),
            Clamp(C * other.A + D * other.C),
            Clamp(C * other.B + D * other.D),
            Clamp(E * other.A + F * other.C + other.E),
            Clamp(E * other.B + F * other.D + other.F));

        /// <summary>Moves the origin.</summary>
        public Matrix Move(double x, double y) => new Matrix(A, B, C, D, E + x * A + y * C, F + x * B + y * D);

        public (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);

        public static double Clamp(double value) => Math.Max(-1e12, Math.Min(1e12, value));
    }
}
