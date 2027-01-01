using System.Collections.Generic;
using System.Xml.Linq;
using PdfLib.Exception;

namespace PdfLib.Conversion
{
    /// <summary>
    /// Finds elements by their local names. It counts the elements that it looks at, so that documents which repeat long
    /// searches are refused.
    /// </summary>
    internal sealed class OfficeNodes
    {
        private const int MaxVisits = 100_000_000;

        private int _visits;

        /// <summary>Gets all child elements.</summary>
        public IEnumerable<XElement> Children(XElement? parent)
        {
            if (parent == null)
                yield break;
            foreach (var node in parent.Elements())
            {
                if (++_visits > MaxVisits)
                    throw new ConversionException("The document is too complex");
                yield return node;
            }
        }

        /// <summary>Gets the child elements with a name.</summary>
        public IEnumerable<XElement> Children(XElement? parent, string name)
        {
            foreach (var node in Children(parent))
            {
                if (node.Name.LocalName == name)
                    yield return node;
            }
        }

        /// <summary>Gets the first child element with a name.</summary>
        public XElement? Child(XElement? parent, string name)
        {
            foreach (var node in Children(parent, name))
                return node;
            return null;
        }

        /// <summary>Gets the first element at the end of a path of names. The name "*" stands for all elements.</summary>
        public XElement? Find(XElement? parent, params string[] path) => Find(parent, path, 0);

        private XElement? Find(XElement? parent, string[] path, int position)
        {
            if (position == path.Length)
                return parent;
            foreach (var node in Children(parent))
            {
                if ((path[position] == "*" || node.Name.LocalName == path[position]) && Find(node, path, position + 1) is XElement result)
                    return result;
            }
            return null;
        }
    }
}
