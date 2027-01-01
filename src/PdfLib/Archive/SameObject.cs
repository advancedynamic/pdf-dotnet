using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PdfLib.Parser.Objects;

namespace PdfLib.Archive
{
    /// <summary>Compares objects by identity and not by value.</summary>
    internal sealed class SameObject : IEqualityComparer<PdfObject>
    {
        public static readonly SameObject Instance = new SameObject();

        public bool Equals(PdfObject? x, PdfObject? y) => ReferenceEquals(x, y);

        public int GetHashCode(PdfObject obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
