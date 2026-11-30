using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static Transpose.Core.dom;
using static Tesserae.UI;
using static Tesserae.Monaco.Sample.SamplesHelper;

namespace Tesserae.Monaco.Sample
{
    /// <summary>
    /// Every language Monaco ships, each with a snippet: a self-test that each one is registered and that
    /// its grammar loads and tokenizes, an editor that switches between them, and a filterable gallery.
    /// </summary>
    [SampleDetails(Group = "Language services", Order = 15, Icon = UIcons.Language)]
    public class AllLanguagesSample : IComponent, ISample
    {
        private const string MONOSPACE_FONT_FAMILY = "'Cascadia Code', Consolas, monospace";

        private readonly IComponent _content;

        public AllLanguagesSample()
        {
            // The gallery below has no editor of its own until one mounts, and colorizing needs Monaco.
            MonacoEditor.LoadAsync();

            var first  = LanguageCatalog.All.First(c => c.Id == "csharp");
            var editor = MonacoEditor.Editor().SetLanguage(first.Id).SetText(first.Snippet);

            var picker = Dropdown().Single().Width(320.px()).Items(
                LanguageCatalog.All
                   .OrderBy(c => c.Id, StringComparer.Ordinal)
                   .Select(c => DropdownItem(c.Id).SetKey(c.Id).SelectedIf(c == first))
                   .ToArray());

            picker.OnChange((s, e) =>
            {
                var item = picker.SelectedItems.FirstOrDefault();
                var pick = item is null ? null : LanguageCatalog.All.FirstOrDefault(c => c.Id == item.Key);

                if (pick is null) return;

                editor.SetLanguage(pick.Id);
                editor.SetText(pick.Snippet);
            });

            var gallery = VStack().WS();

            MonacoEditor.WhenLoaded(() => gallery.Add(BuildGallery()));

            var test = new SampleTest("Run language test", RunTestAsync);

            _content = SectionStack().Secondary()
               .SampleTitle(typeof(AllLanguagesSample), UIcons.Language, "Every language Monaco ships, tokenized")
               .FlatSection(VStack().Children(
                    Card(VStack().WS().Children(
                        TextBlock("The bundle carries every grammar in Monaco's src/languages/definitions: " + LanguageCatalog.Folders.Length + " definitions registering " + LanguageCatalog.All.Count(c => c.Folder is object) + " language ids, plus JSON from Monaco's JSON language service. Each grammar is its own chunk, fetched the first time something uses that language."),
                        TextBlock("MonacoEditor.GetLanguages() lists them with their aliases and extensions; MonacoEditor.TokenizeAsync(code, language) waits for a language's grammar and returns Monaco's tokens for each line.").MT(8))).SetTitle("Overview")))
               .FlatSection(VStack().Children(
                    Card(VStack().WS().Children(
                        TextBlock("Colorize and TokenizeAsync load a Monarch grammar on their own, but not a tokenizer that comes from a language service. JSON is the one Monaco ships: its colouring is installed by the JSON language mode, which Monaco imports the first time a JSON model exists. Until a JSON editor or model has been created, colorizing JSON gives plain text."),
                        TextBlock("So a page that only colorizes JSON should create a JSON model first (MonacoEditor.CreateModel(text, \"json\")) and colorize once it has loaded. The JSON card below stays plain on a first visit for exactly that reason; the self-test creates a model per language before it tokenizes.").MT(8))).SetTitle("Best Practices")))
               .FlatSection(VStack().Children(
                    Card(VStack().WS().Children(
                        SampleSubTitle("Self-test"),
                        TextBlock("For every language: it is registered, and its grammar loads and gives the snippet at least two kinds of token. Also fails a language Monaco registers that this page does not list."),
                        test.MT(8),

                        SampleSubTitle("Try one"),
                        picker,
                        editor.WS().H(220.px()).MT(8),

                        SampleSubTitle("Every language"),
                        gallery,

                        SampleHint("Opening this page fetches every grammar chunk, which is the point of the page and not what an application should do.")
                    )).SetTitle("Usage")))
               .SeeAlso(typeof(LanguagesAndThemesSample), typeof(ColorizeSample), typeof(LazyGrammarsSample));
        }

        private static IComponent BuildGallery()
        {
            var languages = MonacoEditor.GetLanguages().ToDictionary(l => l.id, l => l);
            var cards     = new List<(LanguageCase Case, IComponent Card)>();
            var grid      = HStack().WS().Wrap().Gap(12.px());

            foreach (var language in LanguageCatalog.All.OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                languages.TryGetValue(language.Id, out var info);

                var aliases    = info?.aliases is object && info.aliases.Length > 0 ? info.aliases[0] : language.Id;
                var extensions = info?.extensions is object ? string.Join(" ", info.extensions) : "";

                var colorized = MonacoEditor.Colorize(language.Snippet, language.Id);

                colorized.style.fontFamily = MONOSPACE_FONT_FAMILY;
                colorized.style.fontSize   = "12px";

                var card = Card(VStack().WS().Children(
                        HStack().WS().AlignItemsCenter().Children(
                            TextBlock(aliases).SemiBold().Grow(),
                            TextBlock(language.Id).Small().Secondary()),
                        TextBlock(extensions).Tiny().Secondary().PT(2),
                        Raw(colorized).PT(8).Style(s => s.overflowX = "auto")))
                   .Width(320.px())
                   .MaxWidth(100.percent())
                   .Class("tssm-language-card")
                   .Id("tssm-language-" + language.Id.Replace(".", "-"));

                cards.Add((language, card));
                grid.Add(card);
            }

            var filter = SearchBox("Filter by name, id or extension").SearchAsYouType().Width(320.px()).OnSearch((s, term) =>
            {
                term = (term ?? "").Trim().ToLowerInvariant();

                foreach (var (language, card) in cards)
                {
                    languages.TryGetValue(language.Id, out var info);

                    var haystack = (language.Id + " " + string.Join(" ", info?.aliases ?? new string[0]) + " " + string.Join(" ", info?.extensions ?? new string[0])).ToLowerInvariant();

                    if (term.Length == 0 || haystack.Contains(term)) card.Show();
                    else card.Collapse();
                }
            });

            return VStack().WS().Children(filter, grid.PT(12));
        }

        private static async Task RunTestAsync(SampleTest t)
        {
            await MonacoEditor.LoadAsync();

            var registered = new HashSet<string>(MonacoEditor.GetLanguageIds());
            var known      = new HashSet<string>(LanguageCatalog.All.Select(c => c.Id).Concat(LanguageCatalog.WithoutGrammar));

            t.Section("Registration");

            foreach (var language in LanguageCatalog.All)
            {
                t.Check(registered.Contains(language.Id), language.Id + " is registered");
            }

            var unlisted = registered.Where(id => !known.Contains(id) && !MonacoEditor.IsCustomLanguage(id)).OrderBy(id => id, StringComparer.Ordinal).ToArray();

            t.Check(unlisted.Length == 0, "every language Monaco ships is listed on this page", unlisted);

            t.Section("Grammars");

            // A model per language first, as an editor showing it would create. A Monarch grammar loads
            // without one, but a language service's tokenizer does not: JSON's comes from its language
            // mode, which Monaco imports only once a JSON model exists, and the tokenizer is installed
            // when that import resolves - hence the poll below rather than a single read.
            var models = LanguageCatalog.All.Select(c => MonacoEditor.CreateModel(c.Snippet, c.Id)).ToArray();

            try
            {
                foreach (var language in LanguageCatalog.All)
                {
                    await CheckTokenizesAsync(t, language);
                }
            }
            finally
            {
                foreach (var model in models) model.Dispose();
            }

            t.CheckNoErrors("tokenizing every language");
        }

        private static async Task CheckTokenizesAsync(SampleTest t, LanguageCase language)
        {
            const int POLL_MS    = 50;
            const int TIMEOUT_MS = 3_000;

            var lines  = language.Snippet.Split('\n').Length;
            var tokens = new MonacoToken[0][];
            var types  = new string[0];

            for (var waited = 0; waited <= TIMEOUT_MS && types.Length < 2; waited += POLL_MS)
            {
                if (waited > 0) await Task.Delay(POLL_MS);

                tokens = await MonacoEditor.TokenizeAsync(language.Snippet, language.Id);
                types  = tokens.SelectMany(line => line).Select(token => token.type).Where(type => !string.IsNullOrEmpty(type)).Distinct().ToArray();
            }

            t.Check(tokens.Length == lines && types.Length >= 2,
                    language.Id + " tokenizes (" + types.Length + " token types)",
                    lines + " lines, " + tokens.Length + " tokenized; types: [" + string.Join(", ", types) + "]");
        }

        public HTMLElement Render() => _content.Render();
    }
}
