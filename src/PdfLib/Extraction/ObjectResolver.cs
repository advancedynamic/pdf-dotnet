using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Parser;
using PdfLib.Parser.Objects;

namespace PdfLib.Extraction
{
    /// <summary>Typed access to dictionary entries that may be direct or indirect.</summary>
    internal sealed class ObjectResolver
    {
        private readonly PdfParser _parser;

        public ObjectResolver(PdfParser parser)
        {
            _parser = parser;
        }

        /// <summary>Follows references. The result is the null object for a missing object.</summary>
        public PdfObject Resolve(PdfObject? value) => _parser.Resolve(value);

        public PdfDictionary? GetDictionary(PdfDictionary? dictionary, string key) => AsDictionary(Resolve(dictionary?.Get(key)));

        public PdfStream? GetStream(PdfDictionary? dictionary, string key) => Resolve(dictionary?.Get(key)) as PdfStream;

        public string? GetName(PdfDictionary? dictionary, string key) => (Resolve(dictionary?.Get(key)) as PdfName)?.Value;

        public double? GetNumber(PdfDictionary? dictionary, string key) => (Resolve(dictionary?.Get(key)) as PdfNumber)?.Value;

        /// <summary>Gets the resolved items of an array, or null if the value is no array.</summary>
        public List<PdfObject>? GetItems(PdfObject? value) => (Resolve(value) as PdfArray)?.Select(Resolve).ToList();

        /// <summary>Gets an array with exactly this count of numbers.</summary>
        public double[]? GetNumbers(PdfDictionary? dictionary, string key, int count)
        {
            var items = GetItems(dictionary?.Get(key));
            return items != null && items.Count == count && items.All(item => item is PdfNumber)
                ? items.Select(item => ((PdfNumber)item).Value).ToArray()
                : null;
        }

        /// <exception cref="ParserException">If the data is damaged or uses an unknown filter.</exception>
        public byte[] Decode(PdfStream stream)
        {
            try
            {
                return _parser.DecodeStream(stream);
            }
            catch (System.Exception e) when (e is NotSupportedException || e is InvalidDataException)
            {
                throw new ParserException("A stream can not be decoded: " + e.Message, e);
            }
        }

        /// <summary>Gets a dictionary that is not a stream.</summary>
        public static PdfDictionary? AsDictionary(PdfObject? value) => value is PdfStream ? null : value as PdfDictionary;
    }
}
