using System.Collections.Generic;

namespace PdfLib.Html
{
    /// <summary>A page with everything that is drawn on it, from back to front.</summary>
    internal sealed class LayoutPage
    {
        public LayoutPage(int number)
        {
            Number = number;
        }

        public int Number { get; }

        public List<LayoutElement> Elements { get; } = new List<LayoutElement>();
    }
}
