using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FluentAssertions;
using PdfLib.Document;
using PdfLib.Exception;
using PdfLib.Form;
using PdfLib.Manipulation;
using PdfLib.Parser;
using PdfLib.Parser.Objects;
using PdfLib.Writer;
using Xunit;

namespace PdfLib.Tests.Form
{
    public class FormTests
    {
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        [Fact]
        public void NewDocument_HasItsForm()
        {
            var culture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            byte[] pdf;
            try
            {
                pdf = CreateForm();
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }

            var filler = new FormFiller(pdf);
            filler.FieldNames.Should().Equal("name", "agree", "color", "country", "list");
            filler.GetFieldValues().Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["name"] = "J\u00FCrgen", ["agree"] = "Yes", ["color"] = "red", ["country"] = "de", ["list"] = new[] { "b", "c" },
            });
            filler.GetOptions("color").Should().Equal("red", "blue");

            var parser = PdfParser.FromBytes(pdf);
            parser.GetAcroForm()!.Has("NeedAppearances").Should().BeFalse("every field is drawn");
            parser.GetPage(0).GetArray("Annots")!.Count.Should().Be(4);
            parser.GetPage(1).GetArray("Annots")!.Count.Should().Be(2);
            Appearance(parser, Field(parser, 0)).Should().Contain("(J\\374rgen) Tj");
            Appearance(parser, Field(parser, 3)).Should().Contain("(Germany) Tj");
            Appearance(parser, Field(parser, 1), "Yes").Should().NotContain(",");
        }

        [Fact]
        public void Fill_ChangesValuesAndAppearances()
        {
            var pdf = CreateForm();

            var filled = new FormFiller(pdf).SetFieldValue("name", "M\u00FCller (\u20AC)").SetFieldValue("agree", false).SetFieldValue("color", "blue")
                .SetFieldValue("country", "France").SetFieldValue("list", new[] { "c", "a" }).Fill();

            filled.Take(pdf.Length).Should().Equal(pdf, "changes are only appended");
            new FormFiller(filled).GetFieldValues().Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["name"] = "M\u00FCller (\u20AC)", ["agree"] = "Off", ["color"] = "blue", ["country"] = "fr", ["list"] = new[] { "c", "a" },
            });
            var parser = PdfParser.FromBytes(filled);
            Appearance(parser, Field(parser, 0)).Should().Contain("(M\\374ller \\(\\200\\)) Tj");
            Appearance(parser, Field(parser, 3)).Should().Contain("(France) Tj");
            Field(parser, 4).GetArray("I")!.Select(item => ((PdfNumber)item).IntValue).Should().Equal(0, 2);
            var buttons = Field(parser, 2).GetArray("Kids")!.Select(kid => ((PdfDictionary)parser.Resolve(kid)).GetName("AS"));
            buttons.Should().Equal("Off", "blue");

            var empty = new FormFiller(new FormFiller(filled).SetFieldValue("name", null).Fill());
            empty.GetFieldValues()["name"].Should().BeNull();
        }

        [Fact]
        public void Fill_AsksTheReader_ToDrawOtherCharacters()
        {
            var filled = new FormFiller(CreateForm()).SetFieldValue("name", "\u0418\u0432\u0430\u043D").Fill();

            var parser = PdfParser.FromBytes(filled);
            new FormFiller(filled).GetFieldValues()["name"].Should().Be("\u0418\u0432\u0430\u043D");
            Field(parser, 0).Has("AP").Should().BeFalse("it would show the old value");
            parser.GetAcroForm()!.GetBool("NeedAppearances").Should().BeTrue();
            Action flatten = () => new FormFlattener(filled).Flatten();
            flatten.Should().Throw<FormException>();
        }

        [Theory]
        [InlineData("unknown", "x")]
        [InlineData("name", "longer than twenty characters")]
        [InlineData("name", true)]
        [InlineData("color", "green")]
        [InlineData("color", true)]
        [InlineData("country", "es")]
        [InlineData("country", new[] { "de", "fr" })]
        public void Fill_RefusesWrongValues(string name, object value)
        {
            Action fill = () => new FormFiller(CreateForm()).SetFieldValue(name, value).Fill();
            fill.Should().Throw<FormException>();
        }

        [Fact]
        public void Flatten_DrawsFieldsIntoThePage()
        {
            var pdf = CreateForm();

            var flat = PdfParser.FromBytes(new FormFlattener(pdf).Flatten());
            flat.GetCatalog().Has("AcroForm").Should().BeFalse();
            flat.GetPage(0).Has("Annots").Should().BeFalse();
            Content(flat, 0).Split(new[] { " Do Q" }, StringSplitOptions.None).Length.Should().Be(5);
            var objects = flat.GetPage(0).GetDictionary("Resources")!.GetDictionary("XObject")!;
            Latin1.GetString(flat.DecodeStream((PdfStream)flat.Resolve(objects.Values.First()))).Should().Contain("(J\\374rgen) Tj");

            var partly = new FormFlattener(pdf).Only("name", "color").Flatten();
            new FormFiller(partly).FieldNames.Should().Equal("agree", "country", "list");
            new FormFiller(new FormFlattener(pdf).Exclude("list").Flatten()).FieldNames.Should().Equal("list");
            Action unknown = () => new FormFlattener(pdf).Only("lst").Flatten();
            unknown.Should().Throw<FormException>();
        }

        [Fact]
        public void Merge_KeepsFormsAndBookmarks()
        {
            var pdf = AddNavigation(CreateForm());

            var merged = new Merger().AddContent(pdf).AddContent(pdf, "2").Merge();

            var filler = new FormFiller(merged);
            filler.FieldNames.Should().Equal("name", "agree", "color", "country", "list", "color_2", "list_2");
            new FormFiller(filler.SetFieldValue("color_2", "blue").Fill()).GetFieldValues()["color"].Should().Be("red", "the fields are separate");

            var parser = PdfParser.FromBytes(merged);
            var outline = (PdfDictionary)parser.Resolve(parser.GetCatalog().Get("Outlines"));
            outline.GetInt("Count").Should().Be(3);
            var titles = new List<string>();
            for (var item = Get(parser, outline, "First"); item != null; item = Get(parser, item, "Next"))
            {
                titles.Add(item.GetString("Title")!);
                item.GetReference("Parent").Should().Be(parser.GetCatalog().GetReference("Outlines"));
            }

            titles.Should().Equal("One", "Two", "Two");
            var last = Get(parser, outline, "Last")!;
            last.GetArray("Dest")![0].Should().Be(parser.GetPageReference(2), "the name was replaced by the page");
            var links = parser.GetPage(0).GetArray("Annots")!.Select(item => (PdfDictionary)parser.Resolve(item))
                .Where(item => item.GetName("Subtype") == "Link").ToList();
            links.Single().GetArray("Dest")![0].Should().Be(parser.GetPageReference(1));
        }

        [Fact]
        public void Merge_KeepsTheScriptsOfForms()
        {
            var writer = new IncrementalWriter(CreateForm());
            var script = new PdfDictionary().Set("S", PdfName.Create("JavaScript")).Set("JS", PdfString.Literal("function f() {}"));
            var catalog = new PdfDictionary((PdfDictionary)writer.GetObject(writer.Root)!);
            catalog.Set("Names", new PdfDictionary().Set("JavaScript", new PdfDictionary()
                .Set("Names", new PdfArray(PdfString.Literal("f"), script))));
            var pdf = writer.UpdateObject(writer.Root, catalog).ToArray();

            var merged = PdfParser.FromBytes(new Merger().AddContent(pdf).AddContent(pdf).Merge());

            var names = merged.GetCatalog().GetDictionary("Names")!.GetDictionary("JavaScript")!.GetArray("Names")!;
            names.OfType<PdfString>().Select(name => name.Value).Should().Equal("f", "f_2");
        }

        [Theory]
        [InlineData("1")]
        [InlineData("1 ")]
        [InlineData("/")]
        [InlineData("/a 1 ")]
        [InlineData("-.")]
        public void LongDefaultAppearance_TakesNoTime(string part)
        {
            var writer = new IncrementalWriter(CreateForm());
            var reference = (PdfReference)PdfParser.FromBytes(CreateForm()).GetAcroForm()!.GetArray("Fields")![0];
            var field = new PdfDictionary((PdfDictionary)writer.GetObject(reference)!);
            field.Set("DA", PdfString.Literal(string.Concat(Enumerable.Repeat(part, 400000 / part.Length))));
            field.Remove("AP");
            var pdf = writer.UpdateObject(reference, field).ToArray();

            var time = System.Diagnostics.Stopwatch.StartNew();
            new FormFlattener(pdf).Flatten();
            new FormFiller(pdf).SetFieldValue("name", "x").Fill();
            new Merger().AddContent(pdf).AddContent(ReplaceDefaultFont(pdf, "Courier")).Merge();
            new Merger().AddContent(CreateForm()).AddContent(ReplaceDefaultFont(pdf, "Courier")).Merge();
            time.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public void Merge_RenamesFontsThatClash()
        {
            var first = new PdfDocument();
            first.AddPage();
            first.Form.AddTextField("a").SetPosition(10, 10).SetSize(100, 20).SetFont("Helv", 10);
            var changed = ReplaceDefaultFont(first.Render(), "Times-Roman");

            var parser = PdfParser.FromBytes(new Merger().AddContent(first.Render()).AddContent(changed).AddContent(changed).Merge());

            var fonts = (PdfDictionary)parser.Resolve(((PdfDictionary)parser.Resolve(parser.GetAcroForm()!.Get("DR"))).Get("Font"));
            fonts.Keys.Should().BeEquivalentTo("Helv", "HeBo", "ZaDb", "Helvx2");
            ((PdfDictionary)parser.Resolve(fonts.Get("Helvx2"))).GetName("BaseFont").Should().Be("Times-Roman");
            Field(parser, 0).GetString("DA").Should().StartWith("/Helv ");
            Field(parser, 1).GetString("DA").Should().StartWith("/Helvx2 10");
            Field(parser, 2).GetString("DA").Should().StartWith("/Helvx2 10");
        }

        [Fact]
        public void Merge_KeepsHiddenLayersHidden()
        {
            byte[] WithLayer(string configuration)
            {
                var document = new PdfDocument();
                document.AddPage();
                var writer = new IncrementalWriter(document.Render());
                var layer = writer.AddObject(new PdfDictionary().Set("Type", PdfName.Create("OCG")).Set("Name", PdfString.Literal("Layer")));
                var settings = new PdfDictionary();
                if (configuration == "BaseState")
                    settings.Set("BaseState", PdfName.Create("OFF"));
                else
                    settings.Set(configuration, new PdfArray(layer));
                var catalog = new PdfDictionary((PdfDictionary)writer.GetObject(writer.Root)!);
                catalog.Set("OCProperties", new PdfDictionary().Set("OCGs", new PdfArray(layer)).Set("D", settings));
                return writer.UpdateObject(writer.Root, catalog).ToArray();
            }

            var parser = PdfParser.FromBytes(new Merger().AddContent(WithLayer("OFF")).AddContent(WithLayer("ON"))
                .AddContent(WithLayer("BaseState")).Merge());

            var properties = parser.GetCatalog().GetDictionary("OCProperties")!;
            var layers = properties.GetArray("OCGs")!;
            layers.Count.Should().Be(3);
            properties.GetDictionary("D")!.GetArray("OFF")!.Should().Equal(layers[0], layers[2]);
        }

        [Fact]
        public void FieldsInACircle_AreReadOnce()
        {
            var writer = new IncrementalWriter(CreateForm());
            var form = (PdfDictionary)writer.GetObject((PdfReference)PdfParser.FromBytes(CreateForm()).GetCatalog().Get("AcroForm")!)!;
            var first = writer.ReserveObject();
            var second = writer.ReserveObject();
            writer.UpdateObject(first, new PdfDictionary().Set("T", PdfString.Literal("x")).Set("Kids", new PdfArray(second)));
            writer.UpdateObject(second, new PdfDictionary().Set("T", PdfString.Literal("y")).Set("Kids", new PdfArray(first)));
            var catalog = new PdfDictionary((PdfDictionary)writer.GetObject(writer.Root)!);
            catalog.Set("AcroForm", new PdfDictionary(form).Set("Fields", new PdfArray(first)));
            var pdf = writer.UpdateObject(writer.Root, catalog).ToArray();

            new FormFiller(pdf).FieldNames.Should().BeEmpty();
            new FormFlattener(pdf).Flatten().Should().NotBeEmpty();
            new Merger().AddContent(pdf).Merge().Should().NotBeEmpty();
        }

        [Theory]
        [InlineData(200, false)]
        [InlineData(201, true)]
        public void NestedFields_AreLimited(int depth, bool isRefused)
        {
            var writer = new IncrementalWriter(CreateForm());
            var field = writer.AddObject(new PdfDictionary().Set("T", PdfString.Literal("x")).Set("FT", PdfName.Create("Tx")));
            for (var i = 1; i < depth; i++)
                field = writer.AddObject(new PdfDictionary().Set("T", PdfString.Literal("x")).Set("Kids", new PdfArray(field)));
            var catalog = new PdfDictionary((PdfDictionary)writer.GetObject(writer.Root)!);
            catalog.Set("AcroForm", new PdfDictionary().Set("Fields", new PdfArray(field)));
            var pdf = writer.UpdateObject(writer.Root, catalog).ToArray();

            Action read = () => new FormFiller(pdf).FieldNames.Should().HaveCount(1);
            if (isRefused)
                read.Should().Throw<FormException>();
            else
                read.Should().NotThrow();
        }

        private static byte[] CreateForm()
        {
            var document = new PdfDocument();
            document.AddPage();
            document.AddPage();
            document.Form.AddTextField("name").SetValue("J\u00FCrgen").SetMaxLength(20).SetPosition(50, 700).SetSize(200, 20);
            document.Form.AddCheckbox("agree").SetChecked().SetPosition(50, 660);
            document.Form.AddRadioGroup("color").SetValue("red").AddOption("red", null, 50, 620)
                .AddOption(RadioButtonOption.Create("blue").SetPosition(80, 620).SetPage(2));
            document.Form.AddDropdown("country").AddOption("de", "Germany").AddOption("fr", "France").SetValue("de").SetPosition(50, 580);
            document.Form.AddListBox("list").AddOptions("a", "b", "c").SetMultiSelect().SetValues("b", "c").SetPosition(50, 400).SetPage(2);
            return document.Render();
        }

        /// <summary>Adds two bookmarks and a link, one of each to a named destination.</summary>
        private static byte[] AddNavigation(byte[] pdf)
        {
            var parser = PdfParser.FromBytes(pdf);
            var writer = new IncrementalWriter(pdf);
            PdfArray Destination(int page) => new PdfArray(parser.GetPageReference(page)!, PdfName.Create("Fit"));
            var outline = writer.ReserveObject();
            var second = writer.ReserveObject();
            var first = writer.AddObject(new PdfDictionary().Set("Title", PdfString.Literal("One")).Set("Dest", Destination(0))
                .Set("Next", second).Set("Parent", outline));
            writer.UpdateObject(second, new PdfDictionary().Set("Title", PdfString.Literal("Two")).Set("Dest", PdfString.Literal("two"))
                .Set("Prev", first).Set("Parent", outline));
            writer.UpdateObject(outline, new PdfDictionary().Set("First", first).Set("Last", second).Set("Count", PdfNumber.Int(2)));
            var catalog = new PdfDictionary((PdfDictionary)writer.GetObject(writer.Root)!).Set("Outlines", outline);
            catalog.Set("Names", new PdfDictionary().Set("Dests", new PdfDictionary()
                .Set("Names", new PdfArray(PdfString.Literal("two"), Destination(1)))));
            writer.UpdateObject(writer.Root, catalog);

            var page = new PdfDictionary((PdfDictionary)writer.GetObject(parser.GetPageReference(0)!)!);
            var link = new PdfDictionary().Set("Type", PdfName.Create("Annot")).Set("Subtype", PdfName.Create("Link"))
                .Set("Rect", PdfArray.FromNumbers(0, 0, 9, 9)).Set("Dest", PdfString.Literal("two"));
            page.Set("Annots", new PdfArray(page.GetArray("Annots")!.Append(writer.AddObject(link))));
            return writer.UpdateObject(parser.GetPageReference(0)!, page).ToArray();
        }

        private static byte[] ReplaceDefaultFont(byte[] pdf, string name)
        {
            var writer = new IncrementalWriter(pdf);
            var reference = PdfParser.FromBytes(pdf).GetCatalog().GetReference("AcroForm")!;
            var form = new PdfDictionary((PdfDictionary)writer.GetObject(reference)!);
            var font = new PdfDictionary().Set("Type", PdfName.Create("Font")).Set("Subtype", PdfName.Create("Type1"))
                .Set("BaseFont", PdfName.Create(name));
            form.Set("DR", new PdfDictionary().Set("Font", new PdfDictionary().Set("Helv", font)));
            return writer.UpdateObject(reference, form).ToArray();
        }

        private static PdfDictionary? Get(PdfParser parser, PdfDictionary dictionary, string key) =>
            dictionary.Has(key) ? (PdfDictionary)parser.Resolve(dictionary.Get(key)) : null;

        private static PdfDictionary Field(PdfParser parser, int index) =>
            (PdfDictionary)parser.Resolve(parser.GetAcroForm()!.GetArray("Fields")![index]);

        private static string Appearance(PdfParser parser, PdfDictionary field, string? state = null)
        {
            var normal = parser.Resolve(((PdfDictionary)parser.Resolve(field.Get("AP"))).Get("N"));
            if (state != null)
                normal = parser.Resolve(((PdfDictionary)normal).Get(state));
            return Latin1.GetString(parser.DecodeStream((PdfStream)normal));
        }

        private static string Content(PdfParser parser, int page) => string.Concat(((PdfArray)parser.Resolve(parser.GetPage(page).Get("Contents")))
            .Select(item => Latin1.GetString(parser.DecodeStream((PdfStream)parser.Resolve(item)))));
    }
}
