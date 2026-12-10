using System.Text;
using System.Threading.Tasks;
using static Transpose.Core.dom;
using static Tesserae.UI;
using static Tesserae.Monaco.Sample.SamplesHelper;

namespace Tesserae.Monaco.Sample
{
    [SampleDetails(Group = "Editors", Order = 8, Icon = UIcons.MobileButton)]
    public class PhonesAndTabletsSample : IComponent, ISample
    {
        private readonly IComponent _content;

        public PhonesAndTabletsSample()
        {
            var link = TextBlock("Tap a line number").Small().Secondary();

            CodeViewer file = null;

            file = MonacoEditor.Viewer()
               .SetLanguage("csharp")
               .SetText(LongFile())
               .OnLineNumberClick(click =>
                {
                    file.HighlightLines(click.FromLine, click.ToLine);
                    link.Text = click.IsRange ? $"#L{click.FromLine}-L{click.ToLine}" : $"#L{click.FromLine}";
                });

            var snippet = MonacoEditor.Viewer(autoHeight: true)
               .SetLanguage("json")
               .SetText(SampleCode.Json);

            var fontSize = TextBlock("12px").Small().Secondary();

            var editor = MonacoEditor.Editor()
               .SetLanguage("csharp")
               .SetText(SampleCode.CSharp)
               .OnHover(context => Task.FromResult(context.Word == "Greet" ? "**Greet**\n\nReturns a greeting for the given name." : null))
               .Touch(t => t.OnFontSizeChanged = size => fontSize.Text = size + "px");

            _content = SectionStack().Secondary()
               .SampleTitle(typeof(PhonesAndTabletsSample), UIcons.MobileButton, "Touch, narrow screens and line links")
               .FlatSection(VStack().Children(
                    Card(VStack().WS().Children(
                        TextBlock("Every editor and viewer adapts to a phone or a tablet by itself; nothing here is opted into. Swiping past an editor's edge scrolls the page, press and hold selects (drag to extend, on the line numbers to pick lines), a bar above a touch selection copies it, and two fingers change the font size."),
                        TextBlock("Below 600px the line-number gutter narrows and a viewer wraps long lines. .Touch(...) and .Responsive(...) turn any of it off; a desktop with a mouse sees none of it.").MT(8))).SetTitle("Overview")))
               .FlatSection(VStack().Children(
                    Card(VStack().WS().Children(
                        SampleSubTitle("A file with line links"),
                        TextBlock(".OnLineNumberClick(...) reports the line, or the range after Shift-click or a press-and-drag down the numbers. .HighlightLines(...) marks them."),
                        HStack().WS().Wrap().Gap(8.px()).AlignItemsCenter().PT(8).Children(
                            link,
                            Button("Go to #L40").OnClick(() => file.HighlightLine(40).RevealLineInCenter(40)),
                            Button("Clear").OnClick(() =>
                            {
                                file.ClearHighlightedLines();
                                link.Text = "Tap a line number";
                            })),
                        file.WS().H(360.px()).MT(8),
                        SampleSubTitle("A snippet in the page"),
                        TextBlock("An auto-height viewer has nothing of its own to scroll: a swipe over it scrolls the page."),
                        snippet.WS().MT(8),
                        SampleSubTitle("An editor"),
                        TextBlock("Hold on Greet, then Info for its hover. Pinch to zoom."),
                        HStack().AlignItemsCenter().Gap(8.px()).PT(8).Children(TextBlock("Font size").Small(), fontSize),
                        editor.WS().H(240.px()).MT(8)
                    )).SetTitle("Usage")))
               .SeeAlso(typeof(CodeViewerSample), typeof(AutoHeightSample), typeof(CodeEditorSample));
        }

        private static string LongFile()
        {
            var text = new StringBuilder();

            text.Append("using System;\nusing System.Collections.Generic;\n\nnamespace Stage.Samples\n{\n");
            text.Append("    /// <summary>A long file, so there is something to scroll - and one long line, so there is something to wrap.</summary>\n");
            text.Append("    public static class Inventory\n    {\n");

            for (var i = 1; i <= 12; i++)
            {
                text.Append($"        public static int Count{i}(IReadOnlyList<int> items)\n        {{\n            var total = 0;\n\n            foreach (var item in items) total += item * {i};\n\n            return total;\n        }}\n\n");
            }

            text.Append("        public static string Describe(string name, int count, string warehouse, string shelf, bool reserved) => $\"{name}: {count} units in {warehouse}, shelf {shelf}{(reserved ? \" (reserved)\" : \"\")}\";\n");
            text.Append("    }\n}\n");

            return text.ToString();
        }

        public HTMLElement Render() => _content.Render();
    }
}
