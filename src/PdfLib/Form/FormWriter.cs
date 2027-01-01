using System.Collections.Generic;
using System.Linq;
using PdfLib.Exception;
using PdfLib.Font;
using PdfLib.Parser.Objects;
using PdfLib.Writer;

namespace PdfLib.Form
{
    /// <summary>Writes a form into a new document.</summary>
    internal static class FormWriter
    {
        /// <summary>Writes the fields, places them on their pages, and gets the form dictionary.</summary>
        public static PdfReference Write(PdfWriter writer, AcroForm form, IReadOnlyList<PdfReference> pages)
        {
            var names = new HashSet<string>();
            var references = new PdfArray();
            foreach (var field in form.Fields)
            {
                if (!names.Add(field.Name))
                    throw FormException.DuplicateFieldName(field.Name);
                references.Add(field is RadioButtonGroup group
                    ? WriteGroup(writer, group, pages)
                    : WriteField(writer, field, pages));
            }

            var dictionary = form.ToDictionary(references);
            AddFonts(dictionary, form);
            var order = form.CalculationOrder.Select(name => form.Fields.Select((field, i) => (field, i)).Where(item => item.field.Name == name)
                .Select(item => references[item.i]).FirstOrDefault() ?? throw FormException.FieldNotFound(name)).ToList();
            if (order.Count > 0)
                dictionary.Set("CO", new PdfArray(order));

            // Text is drawn in the same way as when a form is filled.
            var reference = writer.AddObject(dictionary);
            var tree = new FieldTree(value => value is PdfReference item ? writer.GetObject(item) : value, reference);
            var appearance = new FieldAppearance(tree);
            foreach (var field in tree.Fields.Where(field => tree.GetFieldType(field) != "Btn"))
            {
                var value = tree.GetValue(field);
                var texts = value as string[] ?? (value == null ? new string[0] : new[] { (string)value });
                var isList = tree.GetFieldType(field) == "Ch" && (tree.GetFlags(field) & FieldFlags.Combo) == 0;
                var text = texts.FirstOrDefault() ?? "";
                if (tree.GetFieldType(field) == "Ch")
                    text = tree.GetOptions(field).Where(option => option.Value == text).Select(option => option.Display).FirstOrDefault() ?? text;
                var stream = isList
                    ? appearance.BuildList(field, field.Field.Dictionary, texts)
                    : appearance.Build(field, field.Field.Dictionary, text);
                if (stream != null)
                    field.Field.Dictionary.Set("AP", new PdfDictionary().Set("N", writer.AddObject(stream)));
                else
                    dictionary.Set("NeedAppearances", PdfBoolean.True); // The reader may have a font for the text.
            }

            return reference;
        }

        private static PdfReference WriteField(PdfWriter writer, FormField field, IReadOnlyList<PdfReference> pages)
        {
            var page = GetPage(field.Name, field.Page, pages);
            var dictionary = field.ToWidgetDictionary(page);
            if (field is CheckboxField checkbox)
                dictionary.Set("AP", WriteStates(writer, checkbox.CreateAppearancesDictionary()));
            var reference = writer.AddObject(dictionary);
            AddAnnotation(writer, page, reference);
            return reference;
        }

        private static PdfReference WriteGroup(PdfWriter writer, RadioButtonGroup group, IReadOnlyList<PdfReference> pages)
        {
            var dictionary = group.ToWidgetDictionary();
            var reference = writer.AddObject(dictionary);
            var kids = new PdfArray();
            foreach (var option in group.Options)
            {
                var page = GetPage(group.Name, option.Page, pages);
                var widget = option.ToWidgetDictionary(reference, page);
                widget.Set("AP", WriteStates(writer, option.CreateAppearancesDictionary()));
                var kid = writer.AddObject(widget);
                kids.Add(kid);
                AddAnnotation(writer, page, kid);
            }

            dictionary.Set("Kids", kids);
            return reference;
        }

        private static PdfReference GetPage(string field, int number, IReadOnlyList<PdfReference> pages) =>
            number >= 1 && number <= pages.Count
                ? pages[number - 1]
                : throw FormException.InvalidValue(field, $"page {number} does not exist");

        private static void AddAnnotation(PdfWriter writer, PdfReference page, PdfReference annotation)
        {
            var dictionary = (PdfDictionary)writer.GetObject(page)!;
            if (!(dictionary.Get("Annots") is PdfArray annotations))
                dictionary.Set("Annots", annotations = new PdfArray());
            annotations.Add(annotation);
        }

        private static PdfDictionary WriteStates(PdfWriter writer, PdfDictionary appearances)
        {
            var states = new PdfDictionary();
            foreach (var state in (PdfDictionary)appearances.Get("N")!)
                states.Set(state.Key, writer.AddObject(state.Value));
            return new PdfDictionary().Set("N", states);
        }

        /// <summary>Adds the fonts of the fields to those that every form has.</summary>
        private static void AddFonts(PdfDictionary form, AcroForm source)
        {
            var fonts = (PdfDictionary)((PdfDictionary)form.Get("DR")!).Get("Font")!;
            foreach (var field in source.Fields.Where(field => !fonts.Has(field.FontName)))
            {
                if (!FontFactory.IsAvailable(field.FontName))
                    throw FormException.InvalidValue(field.Name, $"the font {field.FontName} is not one of the standard fonts");
                fonts.Set(field.FontName, FontFactory.Create(field.FontName).ToDictionary());
            }
        }
    }
}
