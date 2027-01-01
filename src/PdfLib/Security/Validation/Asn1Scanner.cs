#if !NO_BOUNCYCASTLE
using System.Collections.Generic;
using PdfLib.Exception;

namespace PdfLib.Security.Validation
{
    /// <summary>
    /// Walks over ASN.1 data without recursion. Libraries read nested values recursively, and a stack
    /// overflow would end the whole process, so the depth is checked before they get to see the data.
    /// </summary>
    internal static class Asn1Scanner
    {
        private const int MaxDepth = 64;
        private const int BitString = 0x03;
        private const int SplitBitString = 0x23;
        private const int SplitOctetString = 0x24;

        /// <summary>Gets the length of the sequence at the start of the data, which can have padding behind it.</summary>
        public static int GetLength(byte[] data)
        {
            if (data.Length < 2 || data[0] != 0x30)
                throw Damaged();
            var end = Scan(data, 0, data.Length, 0, out var nested, out var hasSplitString);
            if (hasSplitString)
                throw Split();

            // Strings can hold further values, for example the keys and extensions of certificates.
            var queue = new Stack<(int Start, int End, int Depth)>(nested);
            while (queue.Count > 0)
            {
                var (start, stop, depth) = queue.Pop();
                try
                {
                    // Random bytes can look like the start of a value, but they do not fill the string.
                    if (Scan(data, start, stop, depth, out nested, out hasSplitString) != stop)
                        hasSplitString = false;
                }
                catch (ParserException)
                {
                    // Just bytes, for example a digest.
                    continue;
                }

                if (hasSplitString)
                    throw Split();
                foreach (var item in nested)
                    queue.Push(item);
            }

            return end;
        }

        private static int Scan(byte[] data, int position, int limit, int depth,
            out List<(int, int, int)> nested, out bool hasSplitString)
        {
            hasSplitString = false;
            nested = new List<(int, int, int)>();
            // Ends of the open values; -1 for an indefinite length.
            var open = new Stack<int>();
            var parents = new Stack<(bool IsString, int Parts)>();
            var bounds = new Stack<int>();
            bounds.Push(limit);
            do
            {
                if (open.Count > 0 && open.Peek() == position)
                {
                    open.Pop();
                    bounds.Pop();
                    parents.Pop();
                    continue;
                }

                var bound = bounds.Peek();
                if (position + 2 > bound)
                    throw Damaged();
                if (open.Count > 0 && open.Peek() == -1 && data[position] == 0 && data[position + 1] == 0)
                {
                    position += 2;
                    open.Pop();
                    bounds.Pop();
                    parents.Pop();
                    continue;
                }

                // A string in several parts could hide what it holds when they are put together.
                if (open.Count > 0)
                {
                    var parent = parents.Pop();
                    hasSplitString |= parent.IsString && parent.Parts > 0;
                    parents.Push((parent.IsString, parent.Parts + 1));
                }

                var tag = data[position++];
                if ((tag & 0x1F) == 0x1F)
                {
                    while (position < bound && (data[position] & 0x80) != 0)
                        position++;
                    position++;
                }

                if (position >= bound)
                    throw Damaged();
                long length = data[position++];
                if (length > 0x80)
                {
                    var count = (int)length - 0x80;
                    if (count > 4 || position + count > bound)
                        throw Damaged();
                    length = 0;
                    for (var i = 0; i < count; i++)
                        length = length * 256 + data[position++];
                }
                else if (length == 0x80)
                {
                    length = -1;
                }

                if (length > bound - position)
                    throw Damaged();
                var isConstructed = (tag & 0x20) != 0;
                if (isConstructed)
                {
                    if (depth + open.Count >= MaxDepth)
                        throw new SecurityException("The signature value is nested too deeply");

                    open.Push(length < 0 ? -1 : position + (int)length);
                    bounds.Push(length < 0 ? bound : position + (int)length);
                    parents.Push((tag == SplitBitString || tag == SplitOctetString, 0));
                }
                else if (length < 0)
                {
                    throw Damaged();
                }
                else
                {
                    var start = tag == BitString ? position + 1 : position;
                    position += (int)length;
                    if (position - start > 1 && (data[start] & 0x20) != 0)
                        nested.Add((start, position, depth + open.Count + 1));
                }
            }
            while (open.Count > 0);

            return position;
        }

        private static SecurityException Split() =>
            new SecurityException("The signature value has a string in several parts");

        private static ParserException Damaged() => new ParserException("The signature value is damaged");
    }
}
#endif
