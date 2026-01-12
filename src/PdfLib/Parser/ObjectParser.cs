using System;
using System.Collections.Generic;
using PdfLib.Parser.Objects;

namespace PdfLib.Parser
{
    /// <summary>
    /// Parses PDF objects from tokens.
    /// </summary>
    public sealed class ObjectParser
    {
        private readonly Lexer _lexer;

        /// <summary>
        /// Creates an object parser from a lexer.
        /// </summary>
        public ObjectParser(Lexer lexer)
        {
            _lexer = lexer ?? throw new ArgumentNullException(nameof(lexer));
        }

        /// <summary>
        /// Parses the next PDF object from the stream.
        /// </summary>
        public PdfObject Parse()
        {
            var token = _lexer.NextToken();
            return ParseToken(token);
        }

        /// <summary>
        /// Parses a PDF object from a specific token.
        /// </summary>
        public PdfObject ParseToken(Token token)
        {
            switch (token.Type)
            {
                case TokenType.Null:
                    return PdfNull.Instance;

                case TokenType.Boolean:
                    return PdfBoolean.Create((bool)token.Value!);

                case TokenType.Integer:
                    return PdfNumber.Int((long)token.Value!);

                case TokenType.Real:
                    return PdfNumber.Real((double)token.Value!);

                case TokenType.LiteralString:
                    return PdfString.Literal((string)token.Value!);

                case TokenType.HexString:
                    return PdfString.Hex((string)token.Value!);

                case TokenType.Name:
                    return PdfName.Create((string)token.Value!);

                case TokenType.ArrayStart:
                    return ParseArray();

                case TokenType.DictionaryStart:
                    return ParseDictionary();

                case TokenType.Reference:
                    var (objNum, gen) = ((int, int))token.Value!;
                    return new PdfReference(objNum, gen);

                case TokenType.EndOfFile:
                    throw new Exception.ParserException("Unexpected end of file while parsing object");

                default:
                    throw new Exception.ParserException($"Unexpected token: {token.Type}");
            }
        }

        /// <summary>
        /// Parses an array object.
        /// </summary>
        private PdfArray ParseArray()
        {
            var array = new PdfArray();

            while (true)
            {
                var token = _lexer.NextToken();

                if (token.Type == TokenType.ArrayEnd)
                    break;

                if (token.Type == TokenType.EndOfFile)
                    throw new Exception.ParserException("Unexpected end of file in array");

                array.Add(ParseToken(token));
            }

            return array;
        }

        /// <summary>
        /// Parses a dictionary object.
        /// </summary>
        private PdfObject ParseDictionary()
        {
            var dict = new PdfDictionary();

            while (true)
            {
                var keyToken = _lexer.NextToken();

                if (keyToken.Type == TokenType.DictionaryEnd)
                    break;

                if (keyToken.Type == TokenType.EndOfFile)
                    throw new Exception.ParserException("Unexpected end of file in dictionary");

                if (keyToken.Type != TokenType.Name)
                    throw new Exception.ParserException($"Expected name as dictionary key, got {keyToken.Type}");

                var key = (string)keyToken.Value!;
                var value = Parse();

                dict.Set(key, value);
            }

            // Check if this is a stream
            var nextToken = _lexer.PeekToken();
            if (nextToken.Type == TokenType.StreamStart)
            {
                return ParseStream(dict);
            }

            return dict;
        }

        /// <summary>
        /// Parses a stream object.
        /// </summary>
        private PdfStream ParseStream(PdfDictionary dict)
        {
            _lexer.NextToken(); // Consume 'stream'

            // Skip the newline after 'stream'
            var line = _lexer.ReadLine();

            // Get stream length
            var lengthObj = dict.Get("Length");
            int length;

            if (lengthObj is PdfNumber num)
            {
                length = num.IntValue;
            }
            else if (lengthObj is PdfReference)
            {
                // Length is an indirect reference - we'd need to resolve it
                // For now, scan for 'endstream'
                length = ScanForEndStream();
            }
            else
            {
                throw new Exception.ParserException("Stream missing Length entry");
            }

            // Read stream data
            var data = _lexer.ReadBytes(length);

            // Skip any trailing whitespace and 'endstream'
            var endToken = _lexer.NextToken();
            if (endToken.Type != TokenType.StreamEnd && endToken.Type != TokenType.Keyword)
            {
                // Try again after skipping whitespace
                endToken = _lexer.NextToken();
            }

            return new PdfStream(dict, data, true);
        }

        private int ScanForEndStream()
        {
            // This is a fallback when Length is an indirect reference
            // In a real implementation, we'd resolve the reference
            throw new Exception.ParserException("Stream length must be a direct number");
        }

        /// <summary>
        /// Parses an indirect object definition (N M obj ... endobj).
        /// </summary>
        public (int objNum, int gen, PdfObject obj) ParseIndirectObject()
        {
            // Expect: integer integer obj
            var objNumToken = _lexer.NextToken();
            if (objNumToken.Type != TokenType.Integer)
                throw new Exception.ParserException("Expected object number");

            var genToken = _lexer.NextToken();
            if (genToken.Type != TokenType.Integer)
                throw new Exception.ParserException("Expected generation number");

            var objToken = _lexer.NextToken();
            if (objToken.Type != TokenType.ObjectStart)
                throw new Exception.ParserException("Expected 'obj' keyword");

            var obj = Parse();

            var endToken = _lexer.NextToken();
            // endobj might be preceded by stream content
            while (endToken.Type != TokenType.ObjectEnd && endToken.Type != TokenType.EndOfFile)
            {
                endToken = _lexer.NextToken();
            }

            return ((int)(long)objNumToken.Value!, (int)(long)genToken.Value!, obj);
        }
    }
}
