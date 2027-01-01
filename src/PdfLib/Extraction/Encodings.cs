using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PdfLib.Extraction
{
    /// <summary>The predefined encodings of simple fonts, and the names of glyphs.</summary>
    internal static class Encodings
    {
        private const string Replacement = "\uFFFD";

        /// <summary>Runs of characters by their first character code.</summary>
        private static readonly Dictionary<string, (int Code, string Characters)[]> Runs =
            new Dictionary<string, (int, string)[]>(StringComparer.Ordinal)
            {
                ["StandardEncoding"] = new[]
                {
                    (32,
                        " !\"#$%&\u2019()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_\u2018abcdefghijkl" +
                        "mnopqrstuvwxyz{|}~"),
                    (161,
                        "\u00A1\u00A2\u00A3\u2044\u00A5\u0192\u00A7\u00A4'\u201C\u00AB\u2039\u203A\uFB01\uFB02"),
                    (177,
                        "\u2013\u2020\u2021\u00B7"),
                    (182,
                        "\u00B6\u2022\u201A\u201E\u201D\u00BB\u2026\u2030"),
                    (191,
                        "\u00BF"),
                    (193,
                        "`\u00B4\u02C6\u02DC\u00AF\u02D8\u02D9\u00A8"),
                    (202,
                        "\u02DA\u00B8"),
                    (205,
                        "\u02DD\u02DB\u02C7\u2014"),
                    (225,
                        "\u00C6"),
                    (227,
                        "\u00AA"),
                    (232,
                        "\u0141\u00D8\u0152\u00BA"),
                    (241,
                        "\u00E6"),
                    (245,
                        "\u0131"),
                    (248,
                        "\u0142\u00F8\u0153\u00DF"),
                },
                ["MacRomanEncoding"] = new[]
                {
                    (32,
                        " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuv" +
                        "wxyz{|}~"),
                    (128,
                        "\u00C4\u00C5\u00C7\u00C9\u00D1\u00D6\u00DC\u00E1\u00E0\u00E2\u00E4\u00E3\u00E5\u00E7\u00E9" +
                        "\u00E8\u00EA\u00EB\u00ED\u00EC\u00EE\u00EF\u00F1\u00F3\u00F2\u00F4\u00F6\u00F5\u00FA\u00F9" +
                        "\u00FB\u00FC\u2020\u00B0\u00A2\u00A3\u00A7\u2022\u00B6\u00DF\u00AE\u00A9\u2122\u00B4\u00A8" +
                        "\u2260\u00C6\u00D8\u221E\u00B1\u2264\u2265\u00A5\u00B5\u2202\u2211\u220F\u03C0\u222B\u00AA" +
                        "\u00BA\u2126\u00E6\u00F8\u00BF\u00A1\u00AC\u221A\u0192\u2248\u2206\u00AB\u00BB\u2026 \u00C0" +
                        "\u00C3\u00D5\u0152\u0153\u2013\u2014\u201C\u201D\u2018\u2019\u00F7\u25CA\u00FF\u0178\u2044" +
                        "\u00A4\u2039\u203A\uFB01\uFB02\u2021\u00B7\u201A\u201E\u2030\u00C2\u00CA\u00C1\u00CB\u00C8" +
                        "\u00CD\u00CE\u00CF\u00CC\u00D3\u00D4\uF8FF\u00D2\u00DA\u00DB\u00D9\u0131\u02C6\u02DC\u00AF" +
                        "\u02D8\u02D9\u02DA\u00B8\u02DD\u02DB\u02C7"),
                },
                ["WinAnsiEncoding"] = new[]
                {
                    (32,
                        " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuv" +
                        "wxyz{|}~"),
                    (128,
                        "\u20AC\u2022\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u2022\u017D" +
                        "\u2022\u2022\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u2022" +
                        "\u017E\u0178 \u00A1\u00A2\u00A3\u00A4\u00A5\u00A6\u00A7\u00A8\u00A9\u00AA\u00AB\u00AC-\u00AE" +
                        "\u00AF\u00B0\u00B1\u00B2\u00B3\u00B4\u00B5\u00B6\u00B7\u00B8\u00B9\u00BA\u00BB\u00BC\u00BD" +
                        "\u00BE\u00BF\u00C0\u00C1\u00C2\u00C3\u00C4\u00C5\u00C6\u00C7\u00C8\u00C9\u00CA\u00CB\u00CC" +
                        "\u00CD\u00CE\u00CF\u00D0\u00D1\u00D2\u00D3\u00D4\u00D5\u00D6\u00D7\u00D8\u00D9\u00DA\u00DB" +
                        "\u00DC\u00DD\u00DE\u00DF\u00E0\u00E1\u00E2\u00E3\u00E4\u00E5\u00E6\u00E7\u00E8\u00E9\u00EA" +
                        "\u00EB\u00EC\u00ED\u00EE\u00EF\u00F0\u00F1\u00F2\u00F3\u00F4\u00F5\u00F6\u00F7\u00F8\u00F9" +
                        "\u00FA\u00FB\u00FC\u00FD\u00FE\u00FF"),
                },
                ["Symbol"] = new[]
                {
                    (32,
                        " !\u2200#\u2203%&\u220B()\u2217+,\u2212./0123456789:;<=>?\u2245\u0391\u0392\u03A7\u2206\u0395" +
                        "\u03A6\u0393\u0397\u0399\u03D1\u039A\u039B\u039C\u039D\u039F\u03A0\u0398\u03A1\u03A3\u03A4" +
                        "\u03A5\u03C2\u2126\u039E\u03A8\u0396[\u2234]\u22A5_\uF8E5\u03B1\u03B2\u03C7\u03B4\u03B5\u03C6" +
                        "\u03B3\u03B7\u03B9\u03D5\u03BA\u03BB\u00B5\u03BD\u03BF\u03C0\u03B8\u03C1\u03C3\u03C4\u03C5" +
                        "\u03D6\u03C9\u03BE\u03C8\u03B6{|}\u223C"),
                    (160,
                        "\u20AC\u03D2\u2032\u2264\u2044\u221E\u0192\u2663\u2666\u2665\u2660\u2194\u2190\u2191\u2192" +
                        "\u2193\u00B0\u00B1\u2033\u2265\u00D7\u221D\u2202\u2022\u00F7\u2260\u2261\u2248\u2026\uF8E6" +
                        "\uF8E7\u21B5\u2135\u2111\u211C\u2118\u2297\u2295\u2205\u2229\u222A\u2283\u2287\u2284\u2282" +
                        "\u2286\u2208\u2209\u2220\u2207\uF6DA\uF6D9\uF6DB\u220F\u221A\u22C5\u00AC\u2227\u2228\u21D4" +
                        "\u21D0\u21D1\u21D2\u21D3\u25CA\u2329\uF8E8\uF8E9\uF8EA\u2211\uF8EB\uF8EC\uF8ED\uF8EE\uF8EF" +
                        "\uF8F0\uF8F1\uF8F2\uF8F3\uF8F4"),
                    (241,
                        "\u232A\u222B\u2320\uF8F5\u2321\uF8F6\uF8F7\uF8F8\uF8F9\uF8FA\uF8FB\uF8FC\uF8FD\uF8FE"),
                },
                ["ZapfDingbats"] = new[]
                {
                    (32,
                        " \u2701\u2702\u2703\u2704\u260E\u2706\u2707\u2708\u2709\u261B\u261E\u270C\u270D\u270E\u270F" +
                        "\u2710\u2711\u2712\u2713\u2714\u2715\u2716\u2717\u2718\u2719\u271A\u271B\u271C\u271D\u271E" +
                        "\u271F\u2720\u2721\u2722\u2723\u2724\u2725\u2726\u2727\u2605\u2729\u272A\u272B\u272C\u272D" +
                        "\u272E\u272F\u2730\u2731\u2732\u2733\u2734\u2735\u2736\u2737\u2738\u2739\u273A\u273B\u273C" +
                        "\u273D\u273E\u273F\u2740\u2741\u2742\u2743\u2744\u2745\u2746\u2747\u2748\u2749\u274A\u274B" +
                        "\u25CF\u274D\u25A0\u274F\u2750\u2751\u2752\u25B2\u25BC\u25C6\u2756\u25D7\u2758\u2759\u275A" +
                        "\u275B\u275C\u275D\u275E"),
                    (161,
                        "\u2761\u2762\u2763\u2764\u2765\u2766\u2767\u2663\u2666\u2665\u2660\u2460\u2461\u2462\u2463" +
                        "\u2464\u2465\u2466\u2467\u2468\u2469\u2776\u2777\u2778\u2779\u277A\u277B\u277C\u277D\u277E" +
                        "\u277F\u2780\u2781\u2782\u2783\u2784\u2785\u2786\u2787\u2788\u2789\u278A\u278B\u278C\u278D" +
                        "\u278E\u278F\u2790\u2791\u2792\u2793\u2794\u2192\u2194\u2195\u2798\u2799\u279A\u279B\u279C" +
                        "\u279D\u279E\u279F\u27A0\u27A1\u27A2\u27A3\u27A4\u27A5\u27A6\u27A7\u27A8\u27A9\u27AA\u27AB" +
                        "\u27AC\u27AD\u27AE\u27AF"),
                    (241,
                        "\u27B1\u27B2\u27B3\u27B4\u27B5\u27B6\u27B7\u27B8\u27B9\u27BA\u27BB\u27BC\u27BD\u27BE"),
                },
            };

        /// <summary>Glyph names and code points. Names that are a single letter are not listed.</summary>
        private const string GlyphNames =
            "nbspace:20 nonbreakingspace:20 space:20 exclam:21 quotedbl:22 numbersign:23 dollar:24 percent:25 " +
            "ampersand:26 quotesingle:27 parenleft:28 parenright:29 asterisk:2A plus:2B comma:2C hyphen:2D " +
            "period:2E slash:2F zero:30 one:31 two:32 three:33 four:34 five:35 six:36 seven:37 eight:38 nine:39 " +
            "colon:3A semicolon:3B less:3C equal:3D greater:3E question:3F at:40 bracketleft:5B backslash:5C " +
            "bracketright:5D asciicircum:5E underscore:5F grave:60 braceleft:7B bar:7C braceright:7D " +
            "asciitilde:7E exclamdown:A1 cent:A2 sterling:A3 currency:A4 yen:A5 brokenbar:A6 section:A7 " +
            "dieresis:A8 copyright:A9 ordfeminine:AA guillemotleft:AB logicalnot:AC registered:AE macron:AF " +
            "overscore:AF degree:B0 plusminus:B1 twosuperior:B2 threesuperior:B3 acute:B4 mu:B5 paragraph:B6 " +
            "middot:B7 periodcentered:B7 cedilla:B8 onesuperior:B9 ordmasculine:BA guillemotright:BB " +
            "onequarter:BC onehalf:BD threequarters:BE questiondown:BF Agrave:C0 Aacute:C1 Acircumflex:C2 " +
            "Atilde:C3 Adieresis:C4 Aring:C5 AE:C6 Ccedilla:C7 Egrave:C8 Eacute:C9 Ecircumflex:CA Edieresis:CB " +
            "Igrave:CC Iacute:CD Icircumflex:CE Idieresis:CF Eth:D0 Ntilde:D1 Ograve:D2 Oacute:D3 Ocircumflex:D4 " +
            "Otilde:D5 Odieresis:D6 multiply:D7 Oslash:D8 Ugrave:D9 Uacute:DA Ucircumflex:DB Udieresis:DC " +
            "Yacute:DD Thorn:DE germandbls:DF agrave:E0 aacute:E1 acircumflex:E2 atilde:E3 adieresis:E4 aring:E5 " +
            "ae:E6 ccedilla:E7 egrave:E8 eacute:E9 ecircumflex:EA edieresis:EB igrave:EC iacute:ED icircumflex:EE " +
            "idieresis:EF eth:F0 ntilde:F1 ograve:F2 oacute:F3 ocircumflex:F4 otilde:F5 odieresis:F6 divide:F7 " +
            "oslash:F8 ugrave:F9 uacute:FA ucircumflex:FB udieresis:FC yacute:FD thorn:FE ydieresis:FF " +
            "Amacron:100 amacron:101 Abreve:102 abreve:103 Aogonek:104 aogonek:105 Cacute:106 cacute:107 " +
            "Ccircumflex:108 ccircumflex:109 Cdotaccent:10A cdotaccent:10B Ccaron:10C ccaron:10D Dcaron:10E " +
            "dcaron:10F Dcroat:110 dcroat:111 Emacron:112 emacron:113 Ebreve:114 ebreve:115 Edotaccent:116 " +
            "edotaccent:117 Eogonek:118 eogonek:119 Ecaron:11A ecaron:11B Gcircumflex:11C gcircumflex:11D " +
            "Gbreve:11E gbreve:11F Gdotaccent:120 gdotaccent:121 Gcedilla:122 Gcommaaccent:122 gcedilla:123 " +
            "gcommaaccent:123 Hcircumflex:124 hcircumflex:125 Hbar:126 hbar:127 Itilde:128 itilde:129 Imacron:12A " +
            "imacron:12B Ibreve:12C ibreve:12D Iogonek:12E iogonek:12F Idotaccent:130 dotlessi:131 IJ:132 ij:133 " +
            "Jcircumflex:134 jcircumflex:135 Kcedilla:136 Kcommaaccent:136 kcedilla:137 kcommaaccent:137 " +
            "kgreenlandic:138 Lacute:139 lacute:13A Lcedilla:13B Lcommaaccent:13B lcedilla:13C lcommaaccent:13C " +
            "Lcaron:13D lcaron:13E Ldot:13F ldot:140 Lslash:141 lslash:142 Nacute:143 nacute:144 Ncedilla:145 " +
            "Ncommaaccent:145 ncedilla:146 ncommaaccent:146 Ncaron:147 ncaron:148 napostrophe:149 Eng:14A eng:14B " +
            "Omacron:14C omacron:14D Obreve:14E obreve:14F Ohungarumlaut:150 ohungarumlaut:151 OE:152 oe:153 " +
            "Racute:154 racute:155 Rcedilla:156 Rcommaaccent:156 rcedilla:157 rcommaaccent:157 Rcaron:158 " +
            "rcaron:159 Sacute:15A sacute:15B Scircumflex:15C scircumflex:15D Scedilla:15E scedilla:15F " +
            "Scaron:160 scaron:161 Tcedilla:162 Tcommaaccent:162 tcedilla:163 tcommaaccent:163 Tcaron:164 " +
            "tcaron:165 Tbar:166 tbar:167 Utilde:168 utilde:169 Umacron:16A umacron:16B Ubreve:16C ubreve:16D " +
            "Uring:16E uring:16F Uhungarumlaut:170 uhungarumlaut:171 Uogonek:172 uogonek:173 Wcircumflex:174 " +
            "wcircumflex:175 Ycircumflex:176 ycircumflex:177 Ydieresis:178 Zacute:179 zacute:17A Zdotaccent:17B " +
            "zdotaccent:17C Zcaron:17D zcaron:17E longs:17F Schwa:18F florin:192 Ohorn:1A0 ohorn:1A1 Uhorn:1AF " +
            "uhorn:1B0 Acaron:1CD acaron:1CE Icaron:1CF icaron:1D0 Ocaron:1D1 ocaron:1D2 Ucaron:1D3 ucaron:1D4 " +
            "Gcaron:1E6 gcaron:1E7 Kcaron:1E8 kcaron:1E9 Oogonek:1EA oogonek:1EB jcaron:1F0 Gacute:1F4 gacute:1F5 " +
            "Aringacute:1FA aringacute:1FB AEacute:1FC aeacute:1FD Oslashacute:1FE oslashacute:1FF " +
            "Scommaaccent:218 scommaaccent:219 schwa:259 apostrophemod:2BC circumflex:2C6 caron:2C7 " +
            "firsttonechinese:2C9 breve:2D8 dotaccent:2D9 ring:2DA ogonek:2DB tilde:2DC hungarumlaut:2DD " +
            "tonos:384 dieresistonos:385 Alphatonos:386 Epsilontonos:388 Etatonos:389 Iotatonos:38A " +
            "Omicrontonos:38C Upsilontonos:38E Omegatonos:38F iotadieresistonos:390 Alpha:391 Beta:392 Gamma:393 " +
            "Epsilon:395 Zeta:396 Eta:397 Theta:398 Iota:399 Kappa:39A Lambda:39B Mu:39C Nu:39D Xi:39E " +
            "Omicron:39F Pi:3A0 Rho:3A1 Sigma:3A3 Tau:3A4 Upsilon:3A5 Phi:3A6 Chi:3A7 Psi:3A8 alphatonos:3AC " +
            "epsilontonos:3AD etatonos:3AE iotatonos:3AF upsilondieresistonos:3B0 alpha:3B1 beta:3B2 gamma:3B3 " +
            "delta:3B4 epsilon:3B5 zeta:3B6 eta:3B7 theta:3B8 iota:3B9 kappa:3BA lambda:3BB nu:3BD xi:3BE " +
            "omicron:3BF pi:3C0 rho:3C1 sigma1:3C2 sigma:3C3 tau:3C4 upsilon:3C5 phi:3C6 chi:3C7 psi:3C8 " +
            "omega:3C9 iotadieresis:3CA upsilondieresis:3CB omicrontonos:3CC upsilontonos:3CD omegatonos:3CE " +
            "theta1:3D1 Upsilon1:3D2 phi1:3D5 omega1:3D6 afii10023:401 afii10051:402 afii10052:403 afii10053:404 " +
            "afii10054:405 afii10055:406 afii10056:407 afii10057:408 afii10058:409 afii10059:40A afii10060:40B " +
            "afii10061:40C afii10062:40E afii10145:40F afii10017:410 afii10018:411 afii10019:412 afii10020:413 " +
            "afii10021:414 afii10022:415 afii10024:416 afii10025:417 afii10026:418 afii10027:419 afii10028:41A " +
            "afii10029:41B afii10030:41C afii10031:41D afii10032:41E afii10033:41F afii10034:420 afii10035:421 " +
            "afii10036:422 afii10037:423 afii10038:424 afii10039:425 afii10040:426 afii10041:427 afii10042:428 " +
            "afii10043:429 afii10044:42A afii10045:42B afii10046:42C afii10047:42D afii10048:42E afii10049:42F " +
            "afii10065:430 afii10066:431 afii10067:432 afii10068:433 afii10069:434 afii10070:435 afii10072:436 " +
            "afii10073:437 afii10074:438 afii10075:439 afii10076:43A afii10077:43B afii10078:43C afii10079:43D " +
            "afii10080:43E afii10081:43F afii10082:440 afii10083:441 afii10084:442 afii10085:443 afii10086:444 " +
            "afii10087:445 afii10088:446 afii10089:447 afii10090:448 afii10091:449 afii10092:44A afii10093:44B " +
            "afii10094:44C afii10095:44D afii10096:44E afii10097:44F afii10071:451 afii10099:452 afii10100:453 " +
            "afii10101:454 afii10102:455 afii10103:456 afii10104:457 afii10105:458 afii10106:459 afii10107:45A " +
            "afii10108:45B afii10109:45C afii10110:45E afii10193:45F afii10146:462 afii10194:463 afii10147:472 " +
            "afii10195:473 afii10148:474 afii10196:475 afii10050:490 afii10098:491 Bdotaccent:1E02 " +
            "bdotaccent:1E03 Bdotbelow:1E04 bdotbelow:1E05 Ddotaccent:1E0A ddotaccent:1E0B Ddotbelow:1E0C " +
            "ddotbelow:1E0D Dcedilla:1E10 dcedilla:1E11 Fdotaccent:1E1E fdotaccent:1E1F Gmacron:1E20 gmacron:1E21 " +
            "Hdotaccent:1E22 hdotaccent:1E23 Hdotbelow:1E24 hdotbelow:1E25 Hdieresis:1E26 hdieresis:1E27 " +
            "Hcedilla:1E28 hcedilla:1E29 Kacute:1E30 kacute:1E31 Kdotbelow:1E32 kdotbelow:1E33 Ldotbelow:1E36 " +
            "ldotbelow:1E37 Macute:1E3E macute:1E3F Mdotaccent:1E40 mdotaccent:1E41 Mdotbelow:1E42 mdotbelow:1E43 " +
            "Ndotaccent:1E44 ndotaccent:1E45 Ndotbelow:1E46 ndotbelow:1E47 Pacute:1E54 pacute:1E55 " +
            "Pdotaccent:1E56 pdotaccent:1E57 Rdotaccent:1E58 rdotaccent:1E59 Rdotbelow:1E5A rdotbelow:1E5B " +
            "Sdotaccent:1E60 sdotaccent:1E61 Sdotbelow:1E62 sdotbelow:1E63 Tdotaccent:1E6A tdotaccent:1E6B " +
            "Tdotbelow:1E6C tdotbelow:1E6D Vtilde:1E7C vtilde:1E7D Vdotbelow:1E7E vdotbelow:1E7F Wgrave:1E80 " +
            "wgrave:1E81 Wacute:1E82 wacute:1E83 Wdieresis:1E84 wdieresis:1E85 Wdotaccent:1E86 wdotaccent:1E87 " +
            "Wdotbelow:1E88 wdotbelow:1E89 Xdotaccent:1E8A xdotaccent:1E8B Xdieresis:1E8C xdieresis:1E8D " +
            "Ydotaccent:1E8E ydotaccent:1E8F Zcircumflex:1E90 zcircumflex:1E91 Zdotbelow:1E92 zdotbelow:1E93 " +
            "tdieresis:1E97 wring:1E98 yring:1E99 Adotbelow:1EA0 adotbelow:1EA1 Edotbelow:1EB8 edotbelow:1EB9 " +
            "Etilde:1EBC etilde:1EBD Idotbelow:1ECA idotbelow:1ECB Odotbelow:1ECC odotbelow:1ECD Udotbelow:1EE4 " +
            "udotbelow:1EE5 Ygrave:1EF2 ygrave:1EF3 Ydotbelow:1EF4 ydotbelow:1EF5 Ytilde:1EF8 ytilde:1EF9 " +
            "enspace:2002 figuredash:2012 endash:2013 emdash:2014 afii00208:2015 underscoredbl:2017 " +
            "quoteleft:2018 quoteright:2019 quotesinglbase:201A quotereversed:201B quotedblleft:201C " +
            "quotedblright:201D quotedblbase:201E dagger:2020 daggerdbl:2021 bullet:2022 ellipsis:2026 " +
            "perthousand:2030 minute:2032 second:2033 guilsinglleft:2039 guilsinglright:203A exclamdbl:203C " +
            "fraction:2044 zerosuperior:2070 foursuperior:2074 fivesuperior:2075 sixsuperior:2076 " +
            "sevensuperior:2077 eightsuperior:2078 ninesuperior:2079 parenleftsuperior:207D " +
            "parenrightsuperior:207E nsuperior:207F zeroinferior:2080 oneinferior:2081 twoinferior:2082 " +
            "threeinferior:2083 fourinferior:2084 fiveinferior:2085 sixinferior:2086 seveninferior:2087 " +
            "eightinferior:2088 nineinferior:2089 parenleftinferior:208D parenrightinferior:208E " +
            "colonmonetary:20A1 franc:20A3 lira:20A4 peseta:20A7 dong:20AB Euro:20AC afii61248:2105 Ifraktur:2111 " +
            "afii61289:2113 afii61352:2116 weierstrass:2118 Rfraktur:211C trademark:2122 Omega:2126 " +
            "estimated:212E aleph:2135 onethird:2153 twothirds:2154 oneeighth:215B threeeighths:215C " +
            "fiveeighths:215D seveneighths:215E arrowleft:2190 arrowup:2191 arrowright:2192 arrowdown:2193 " +
            "arrowboth:2194 carriagereturn:21B5 arrowdblleft:21D0 arrowdblup:21D1 arrowdblright:21D2 " +
            "arrowdbldown:21D3 arrowdblboth:21D4 universal:2200 partialdiff:2202 existential:2203 emptyset:2205 " +
            "Delta:2206 gradient:2207 element:2208 notelement:2209 suchthat:220B product:220F summation:2211 " +
            "minus:2212 asteriskmath:2217 radical:221A proportional:221D infinity:221E orthogonal:221F angle:2220 " +
            "logicaland:2227 logicalor:2228 intersection:2229 union:222A integral:222B therefore:2234 ratio:2236 " +
            "similar:223C congruent:2245 approxequal:2248 notequal:2260 equivalence:2261 lessequal:2264 " +
            "greaterequal:2265 propersubset:2282 propersuperset:2283 notsubset:2284 reflexsubset:2286 " +
            "reflexsuperset:2287 circleplus:2295 circlemultiply:2297 perpendicular:22A5 dotmath:22C5 house:2302 " +
            "revlogicalnot:2310 integraltop:2320 integraltp:2320 integralbt:2321 angleleft:2329 angleright:232A " +
            "upblock:2580 dnblock:2584 block:2588 lfblock:258C rtblock:2590 ltshade:2591 shade:2592 dkshade:2593 " +
            "filledbox:25A0 H22073:25A1 H18543:25AA H18551:25AB triagup:25B2 triagrt:25BA triagdn:25BC " +
            "triaglf:25C4 lozenge:25CA circle:25CB H18533:25CF invbullet:25D8 invcircle:25D9 openbullet:25E6 " +
            "smileface:263A invsmileface:263B sun:263C female:2640 male:2642 spade:2660 club:2663 heart:2665 " +
            "diamond:2666 musicalnote:266A musicalnotedbl:266B checkmark:2713 ff:FB00 fi:FB01 fl:FB02 ffi:FB03 " +
            "ffl:FB04";

        private static readonly Dictionary<string, IReadOnlyDictionary<int, string>> Tables = CreateTables();

        private static readonly Dictionary<string, string> Glyphs = CreateGlyphs();

        private static readonly Dictionary<string, int> WinAnsiCodes = CreateWinAnsiCodes();

        /// <summary>
        /// Gets the text by character code of a predefined encoding, or of the built-in encoding of Symbol or ZapfDingbats.
        /// The result is null for an unknown name.
        /// </summary>
        public static IReadOnlyDictionary<int, string>? Get(string name) => Tables.TryGetValue(name, out var table) ? table : null;

        /// <summary>Gets the first code of a character in WinAnsiEncoding.</summary>
        public static int? GetWinAnsiCode(string character) =>
            WinAnsiCodes.TryGetValue(character, out var code) ? code : (int?)null;

        /// <summary>Gets the text of a glyph name, following the rules of the Adobe Glyph List.</summary>
        public static string? GetGlyph(string name)
        {
            // A suffix selects a variant of the same character, as in "a.sc".
            var end = name.IndexOf('.');
            if (end >= 0)
                name = name.Substring(0, end);
            if (name.Length == 0)
                return null;

            var text = new StringBuilder();
            foreach (var component in name.Split('_'))
            {
                var part = GetComponent(component);
                if (part == null)
                    return null;
                text.Append(part);
            }

            return text.ToString();
        }

        /// <summary>Converts UTF-16BE, with one byte in each character. Unpaired surrogates become U+FFFD.</summary>
        public static string FromUtf16(string bytes)
        {
            // Some producers write a single byte for characters below U+0100.
            if (bytes.Length == 1)
                return bytes;

            var text = new StringBuilder(bytes.Length / 2);
            for (var i = 0; i + 1 < bytes.Length; i += 2)
            {
                var unit = (char)(bytes[i] << 8 | bytes[i + 1]);
                if (char.IsHighSurrogate(unit) && i + 3 < bytes.Length)
                {
                    var low = (char)(bytes[i + 2] << 8 | bytes[i + 3]);
                    if (char.IsLowSurrogate(low))
                    {
                        text.Append(unit).Append(low);
                        i += 2;
                        continue;
                    }
                }
                text.Append(char.IsSurrogate(unit) ? Replacement : unit.ToString());
            }

            return text.ToString();
        }

        private static string? GetComponent(string name)
        {
            if (name.Length == 1)
                return (name[0] >= 'a' && name[0] <= 'z') || (name[0] >= 'A' && name[0] <= 'Z') ? name : null;
            if (Glyphs.TryGetValue(name, out var glyph))
                return glyph;

            if (name.Length >= 7 && name.Length % 4 == 3 && name.StartsWith("uni", StringComparison.Ordinal) && IsHex(name, 3))
            {
                var bytes = new StringBuilder();
                for (var i = 3; i < name.Length; i += 2)
                    bytes.Append((char)ParseHex(name.Substring(i, 2)));
                return FromUtf16(bytes.ToString());
            }

            return name.Length >= 5 && name.Length <= 7 && name[0] == 'u' && IsHex(name, 1) ? FromCodePoint(ParseHex(name.Substring(1))) : null;
        }

        private static bool IsHex(string text, int start)
        {
            for (var i = start; i < text.Length; i++)
            {
                if (!((text[i] >= '0' && text[i] <= '9') || (text[i] >= 'A' && text[i] <= 'F')))
                    return false;
            }

            return true;
        }

        private static int ParseHex(string text) => int.Parse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

        private static string? FromCodePoint(int codePoint) =>
            codePoint > 0x10FFFF || (codePoint >= 0xD800 && codePoint < 0xE000) ? null : char.ConvertFromUtf32(codePoint);

        private static Dictionary<string, IReadOnlyDictionary<int, string>> CreateTables()
        {
            var tables = new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal);
            foreach (var encoding in Runs)
            {
                var table = new Dictionary<int, string>();
                foreach (var (start, characters) in encoding.Value)
                {
                    for (var i = 0; i < characters.Length; i++)
                        table[start + i] = characters[i].ToString();
                }
                tables[encoding.Key] = table;
            }

            return tables;
        }

        private static Dictionary<string, string> CreateGlyphs()
        {
            var glyphs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in GlyphNames.Split(' '))
            {
                var colon = entry.IndexOf(':');
                glyphs[entry.Substring(0, colon)] = char.ConvertFromUtf32(ParseHex(entry.Substring(colon + 1)));
            }

            return glyphs;
        }

        private static Dictionary<string, int> CreateWinAnsiCodes()
        {
            var codes = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var code = 0; code < 256; code++)
            {
                if (Tables["WinAnsiEncoding"].TryGetValue(code, out var character) && !codes.ContainsKey(character))
                    codes[character] = code;
            }

            return codes;
        }
    }
}
