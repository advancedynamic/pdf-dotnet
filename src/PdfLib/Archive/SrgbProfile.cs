using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PdfLib.Archive
{
    /// <summary>
    /// Builds an ICC profile (version 2.1) of the sRGB colour space. The profile is computed from the definition of sRGB in
    /// IEC 61966-2-1, so no third-party file has to be shipped.
    /// </summary>
    internal static class SrgbProfile
    {
        public const string Name = "sRGB IEC61966-2.1";

        private const int CurveSize = 1024;

        /// <summary>Standard illuminant D50, as given in the ICC specification.</summary>
        private static readonly double[] D50 = { 0.9642, 1.0, 0.8249 };

        /// <summary>Bradford adaptation from D65 to D50.</summary>
        private static readonly double[] Adaptation =
        {
            1.0478112, 0.0228866, -0.0501270,
            0.0295424, 0.9904844, -0.0170491,
            -0.0092345, 0.0150436, 0.7521316,
        };

        public static byte[] Create()
        {
            var curve = CreateCurve();
            var tags = new (string Signature, byte[] Content)[]
            {
                ("desc", CreateDescription(Name)),
                ("cprt", GetBytes("text\0\0\0\0No copyright, use freely\0")),
                ("wtpt", CreateXyz(D50)),
                ("chad", GetBytes("sf32\0\0\0\0").Concat(EncodeFixed(Adaptation)).ToArray()),
                // XYZ values of the primaries, adapted from D65 to D50 (Bradford).
                ("rXYZ", CreateXyz(0.4360747, 0.2225045, 0.0139322)),
                ("gXYZ", CreateXyz(0.3850649, 0.7168786, 0.0971045)),
                ("bXYZ", CreateXyz(0.1430804, 0.0606169, 0.7141733)),
                ("bTRC", curve),
                ("gTRC", curve),
                ("rTRC", curve),
            };

            var start = 128 + 4 + 12 * tags.Length;
            var table = new List<byte>(EncodeInteger(tags.Length));
            var data = new List<byte>();
            var offsets = new Dictionary<byte[], int>();
            foreach (var (signature, content) in tags)
            {
                // The three curves share their data.
                if (!offsets.TryGetValue(content, out var offset))
                {
                    offsets[content] = offset = start + data.Count;
                    data.AddRange(content);
                    data.AddRange(new byte[-content.Length & 3]);
                }

                table.AddRange(GetBytes(signature));
                table.AddRange(EncodeInteger(offset));
                table.AddRange(EncodeInteger(content.Length));
            }

            using var profile = new MemoryStream();
            void Write(IEnumerable<byte> bytes)
            {
                var array = bytes.ToArray();
                profile.Write(array, 0, array.Length);
            }

            Write(EncodeInteger(start + data.Count));
            Write(EncodeInteger(0));
            Write(EncodeInteger(0x02100000));
            Write(GetBytes("mntrRGB XYZ "));
            Write(new byte[] { 2000 >> 8, 2000 & 0xFF, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0 });
            Write(GetBytes("acsp"));
            Write(new byte[28]); // platform, flags, device, attributes, intent
            Write(EncodeFixed(D50));
            Write(new byte[48]); // creator and reserved bytes
            Write(table);
            Write(data);
            return profile.ToArray();
        }

        private static byte[] CreateDescription(string text)
        {
            return GetBytes("desc\0\0\0\0").Concat(EncodeInteger(text.Length + 1)).Concat(GetBytes(text + "\0"))
                .Concat(new byte[4 + 4 + 2 + 1 + 67]).ToArray(); // empty Unicode and script parts
        }

        private static byte[] CreateXyz(params double[] values) => GetBytes("XYZ \0\0\0\0").Concat(EncodeFixed(values)).ToArray();

        private static byte[] CreateCurve()
        {
            var curve = new List<byte>(GetBytes("curv\0\0\0\0"));
            curve.AddRange(EncodeInteger(CurveSize));
            for (var i = 0; i < CurveSize; i++)
            {
                var value = (double)i / (CurveSize - 1);
                var linear = value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
                var number = (int)Math.Round(linear * 65535, MidpointRounding.AwayFromZero);
                curve.Add((byte)(number >> 8));
                curve.Add((byte)number);
            }

            return curve.ToArray();
        }

        /// <summary>Encodes numbers as s15Fixed16Number.</summary>
        private static IEnumerable<byte> EncodeFixed(IEnumerable<double> values) =>
            values.SelectMany(value => EncodeInteger((int)Math.Round(value * 65536, MidpointRounding.AwayFromZero)));

        private static byte[] EncodeInteger(int value) =>
            new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };

        private static byte[] GetBytes(string text) => Encoding.ASCII.GetBytes(text);
    }
}
