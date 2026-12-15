# CLAUDE.md

Guidance for working in this repository.

## What this is

`tesserae.monaco` ships **Tesserae.Monaco**, a [Tesserae](https://github.com/curiosity-ai/tesserae)
(Transpose C#-to-JavaScript) wrapper around the [Monaco](https://github.com/microsoft/monaco-editor)
code editor, plus a sample app that exercises it in a browser.

The components were extracted from Mosaik's front-end (`CodeEditor`, `CodeViewer`, and the diff
editors that were hand-rolled inline in three different views). The package depends on **Tesserae
only** — see "No language intelligence" below.

```
Tesserae.Monaco/               the package
  src/MonacoEditor.cs          static factory: Editor() / Viewer() / Diff() / MultiEditor()
  src/MonacoEditor.Runtime.cs  loading, themes, custom languages, the overflow-widget host
  src/Components/              MonacoComponent (lifecycle base), CodeEditor, CodeViewer, DiffViewer
  src/MultiEditor/             MultiEditor (tree + tabs shell) and EditorDocument - see below
  src/Touch/                   touch gestures, the touch action bar, line links - see "Phones and tablets"
  src/Interop/                 [External] declarations of the `monaco` object - see below
  src/Types/                   [ObjectLiteral] interop types, CodeDiagnostic, CodeContext, LanguageDefinition
  build/bundle-monaco.mjs      esbuild: Monaco's ESM build -> the scripts we ship
Tesserae.Monaco.Sample/        the sample gallery - a sidebar of features, one page each
  src/App.cs                   sidebar, routing, reflection-based page discovery
  src/Samples/                 one ISample per feature, plus the shared page furniture
```

## Build

```bash
dotnet tool update --global Transpose.Compiler
dotnet tool update --global dotnet-serve
export PATH="$PATH:$HOME/.dotnet/tools"

dotnet build Tesserae.Monaco.slnx
```

The first build runs `npm install && npm run bundle` in `Tesserae.Monaco/` via the `BundleMonaco`
MSBuild target, so node is a prerequisite.

`Tesserae.Monaco/.npmrc` sets `min-release-age=7`, so `npm install` only resolves versions published
more than a week ago — a supply-chain cooldown, giving a compromised release time to be caught before
it reaches this build. It needs **npm >= 11.10.0** (the setting landed there; absent in 11.9.0). Older
npm accepts the key and ignores it silently — no warning, no resolution change — so an old client
builds as before rather than failing. It only affects resolution: `npm ci` installs the exact versions
in `package-lock.json`, and `monaco-editor` is pinned exactly, so the window really only governs
esbuild's caret range and the transitive tree. One sharp edge: when the window blocks a fix
`npm audit fix` wants, npm keeps the vulnerable version, warns, and exits non-zero — add that package
to `min-release-age-exclude[]` rather than dropping the window.

To see the sample:

```bash
cd Tesserae.Monaco.Sample/bin/Debug/netstandard2.0/tps/
dotnet serve --port 5000
```

## Publishing the sample to GitHub Pages

`.github/workflows/pages.yml` builds the sample on every push to `main` that touches the package or
the sample and pushes the result to the `gh-pages` branch, which GitHub serves at
<https://curiosity-ai.github.io/tesserae-monaco/>. It is modelled on `graph-kit`'s workflow of the
same name — same `contents: write` permission, same `gh-pages` concurrency group, same
`peaceiris/actions-gh-pages` publish step, actions pinned by SHA — with the build steps this repo
needs instead of `npm ci && npm run samples:dist`. The NuGet pipeline
(`.azure-devops/build-nuget-transpose.yml`) is untouched and still the thing that ships the package;
Pages only publishes the gallery.

The Azure pipeline is the reference for the build half, and the two agree deliberately: .NET 10 SDK,
Node 22, `Transpose.Compiler` as a global tool, the Monaco bundle as its own step, then
`dotnet build … -c Release`.

**The Transpose output folder is the site.** There is no site generator and nothing to template:
`tps.json` emits an `index.html` that pulls every script with a relative path, and
the compiler extracts Monaco (a package resource) in beside it. So `scripts/stage-samples.mjs` only copies
that folder to `_site/`, drops the compiler's `.tps-manifest.app.json` (its record of what it wrote,
for cleaning the folder next build — not something the page fetches), and writes `.nojekyll`.

Four things that make the sub-path work, none of which needed a change to publish:

- **Nothing is absolute.** The generated `index.html` references its scripts, `assets/css/tss.css`
  and the fonts relatively, so the whole site moves under `/tesserae-monaco/` untouched. Keep it
  that way — a `<base>` tag or an absolute path is a bug, not a fix.
- **The Monaco bundle finds its own workers and chunks**, from `import.meta.url`, so the five
  `*.worker.js` files and the `chunks/` folder follow `monaco.js` under the sub-path with no setting
  to keep in sync.
- **Routing is hash-based** (`#/view/Code%20Editor`), so every page is a URL on `index.html` and
  Pages needs no rewrite rule and no `404.html` fallback.
- **`.nojekyll`** — without it Jekyll would eat paths beginning with `_`. `enable_jekyll: false`
  makes the publish action write one too; the staging script writes it anyway so a locally staged
  `_site/` is byte-identical to what gets published.

Two build details the workflow does not leave to chance:

- **Release, not Debug.** A Release site is the chunked module build (`outputBy: "Module"`), which is
  how every consumer of this package ships; a Debug site is one readable bundle and is never chunked,
  so a Debug publish would serve a variant nothing else verifies.
- **`npm ci`, not `npm install`.** The `BundleMonaco` MSBuild target would run `npm install` itself,
  but `npm ci` installs exactly what `package-lock.json` pins, which side-steps the `.npmrc`
  `min-release-age` cooldown entirely — that only governs `npm install` resolution, and only on
  npm >= 11.10.0, which the runner's npm is not. Running it as its own step also puts the bundle in
  the log; `BundleMonaco` is `Inputs`/`Outputs`-guarded on `version.txt`, so the build then skips it
  rather than installing twice.

Verified before shipping by staging a Release build into a directory named `tesserae-monaco/` and
serving its *parent*, which reproduces the sub-path Pages actually serves from — then walking all 29
pages by hash navigation with the console watched. Editors rendered and tokenized, the diff's
worker-produced decorations arrived, the custom `greet` language coloured its keywords, and no page
logged an error or a failed request. Serving the staged folder at the root would not have tested
anything: a leading-slash regression only shows up one directory down.

## Monaco is bundled, not vendored

Nothing Monaco-related is committed. `Tesserae.Monaco/assets/` is gitignored and regenerated from the
pinned npm package (`monaco-editor` in `package.json`) on every build.

**The esbuild step is required, not a convenience.** Monaco offers two builds and neither can be
consumed as-is:

- The **ESM** build (`esm/vs/...`, what we use) contains ~133 bare `import './x.css'` statements.
  Browsers reject those (`Expected a JavaScript-or-Wasm module script but the server responded with a
  MIME type of "text/css"`), and it is 1331 modules deep. Monaco's docs call it "compatible with
  e.g. webpack" for precisely this reason — it needs a bundler.
- The **AMD** build (`min/vs/...`) does load directly via `vs/loader.js`, and worked when tried, but
  upstream marks AMD as deprecated and slated for removal. Don't reintroduce it.

So `build/bundle-monaco.mjs` produces `monaco.js`, the `chunks/` beside it, and five `*.worker.js`
files. Everything that can be resolved ahead of time is: minification, Monaco's stylesheets folded
into the JS as self-injecting `<style>` elements, and `MonacoEnvironment.getWorker` baked in with the
worker filenames.

**`codicon.ttf` ships as a file (`media/codicon-<hash>.ttf`), never as a `data:` URI.** It is the font
every icon in the editor is drawn with - the suggest list's kind icons, the widgets' close and arrow
buttons, the folding chevrons - and an earlier version of the bundle inlined it as base64. A
Content-Security-Policy without `data:` in `font-src` blocks that outright, and a bare
`default-src 'self'` is enough: measured with exactly that policy injected into the gallery, the
data-URI build logged `Refused to load the font 'data:font/ttf;base64,…'`, the codicon face reported
`error` and every icon was gone, while the file build loaded it with no violation. A same-origin file
is what Monaco's own `editor.main.css` always loaded (the vendored 0.52 build Mosaik used before this
package fetched `../base/browser/ui/codicons/codicon/codicon.ttf`), so any policy that ran Monaco
before allows it. The stylesheet is a `<style>` element and so resolves a relative `url()` against the
*document*; the injector therefore builds the URL from its chunk's `import.meta.url`, with the path
from that chunk to `media/` filled in after esbuild has placed it, and the font follows the bundle
wherever it is served from, a sub-path included. What the same policy still blocks is Monaco's own:
the error squiggle is a `data:image/svg+xml` background its JS generates, blocked identically before
and after - a host whose CSP should allow it adds `img-src 'self' data:`.

### The entry is a module, and that is what makes the grammars lazy

`monaco.js` is an **ES module**, not an IIFE, and code-split (`splitting: true`). That is not a
stylistic choice — it is the only shape in which Monaco's own laziness survives bundling.

Monaco registers each of its ~90 grammars, and each of its four language-service modes, behind a
dynamic `import()`: `esm/vs/languages/definitions/csharp/register.js` declares
`loader: () => import('./csharp.js')`, and `languages/features/json/register.js` reaches its mode
through `import('./jsonMode.js')`. Bundled to an IIFE, esbuild resolves those at build time and
inlines them, so a page that only ever shows C# still downloads Perl, Pascal and PowerQuery — that
is what the previous single 4.8 MB `monaco.js` was. Bundled to ESM with splitting, they stay real
dynamic imports and each becomes a chunk fetched the first time a document uses that language.

Measured on the sample gallery: **4.1 MB across five files up front** (the entry plus the editor's
shared chunks), and one small chunk per language after that — walking all 29 pages fetched
`csharp`, `ini`, `typescript` and the `json`/`ts` modes and nothing else, out of 92 chunks on disk.
The bundle script prints both halves of that number on every build, so a stray static import
dragging the grammars back into the entry shows up in the build log rather than in a profile.

Two consequences of being a module, both already handled:

- **The base URL comes from `import.meta.url`**, not `document.currentScript.src` — which is
  `null` inside a module. The workers and the chunks therefore follow wherever `monaco.js` is served
  from, with no second setting to keep in sync.
- **The CSS cannot be an esbuild output.** esbuild emits one `.css` file per *entry point*, so a
  chunk's styles would have nowhere to go and a lazily-loaded grammar's styles would never be
  requested at all. The `css-inline` plugin turns every `import './x.css'` into a module that appends
  its own `<style>`, which keeps each chunk self-contained: the styles arrive exactly when the code
  that needs them does.

MonacoEnvironment still has to exist *before* the editor evaluates, since Monaco reads it the first
time it needs a worker and there is no way to supply it afterwards. It lives in its own module that
the entry imports first — ES module imports evaluate in source order, which is what makes "first"
mean anything. The `||` guard means a host can still install its own `MonacoEnvironment` beforehand
if it wants a different worker strategy.

That entry is fetched through **`Transpose.Require.RequireAsync(RequireKind.Module, …)`** — the
loader in the Transpose runtime — rather than Tesserae's `Require` or a hand-rolled `<script>`
element. It is the same loader every Transpose library now uses: it shares one fetch between callers,
resolves the URL against the document base, and forgets a failed load so a later mount can retry. The
`RequireKind.Module` argument is load-bearing: the URL ends in `.js`, so the loader's own sniffing
would pick a classic `<script>`, and the entry's `import` statements would be a syntax error.

Nothing loads until a component mounts (or a host calls `MonacoEditor.LoadAsync()`), so a page with
no editor on it pays nothing at all.

**What ships is minified, and built from the npm package itself.** Every esbuild pass in the script
runs with `minify: true` (the entry, its chunks, the five workers) and the CSS is minified before it
is inlined; no source maps are emitted. The input is `node_modules/monaco-editor/esm/vs/...`, the
registry tarball `package-lock.json` pins with its integrity hash, and the script adds only the
MonacoEnvironment module and the `window.monaco` entry wrapper, never a patched copy of Monaco's
code. Monaco's own prebuilt `min/` folder is the AMD build and is not usable (see above).
`ts.worker.js` still has ~67k line breaks: they are TypeScript's `lib.*.d.ts` text, which the worker
carries as string data, not unminified code. Both pipelines install with `npm ci` for that reason, and
a clean `npm ci && npm run bundle` was verified byte-identical to the `monaco/` folder in the nupkg.

If you bump the `monaco-editor` pin, re-run the browser verification below — worker entry-point paths
and the CSS-import situation have both changed between minor versions.

## Dependency pins: monaco-editor 0.58.0, and dompurify is not ours to override

`monaco-editor` is pinned exactly (0.58.0); esbuild floats on `^0.28`.

**`npm audit` reports a critical `dompurify` advisory (<= 3.4.16), and an npm `overrides` entry does nothing
about it.** Monaco does not import the `dompurify` package: `esm/vs/base/browser/domSanitize.js` imports
`./dompurify/dompurify.js`, a copy vendored inside `monaco-editor` (its header reads DOMPurify 3.4.15 in
0.57.0), and that copy is what esbuild bundles into `monaco.js`. The npm dependency Monaco also declares is
never imported, so overriding it only changed an unused folder in `node_modules` and made the audit look clean
while the bundle stayed on 3.4.15 (checked: `chunk-*.js` carries `"3.4.15"`). So the audit finding is real for
what ships but can only be fixed by a Monaco release that vendors a newer DOMPurify; patching the vendored file
in the build would be a patched copy of Monaco's code, which the bundle script deliberately never does. Check
the vendored version on each pin bump (`head -c 200 node_modules/monaco-editor/esm/vs/base/browser/dompurify/dompurify.js`).
Monaco feeds it markdown hover and suggest documentation (the hosts' own text), so exposure is low, but it
is not zero. **0.58.0 vendors DOMPurify 3.4.17**, past the advisory (the bundle's chunk carries `"3.4.17"`),
so the finding is closed as of this pin; the rule above still decides the next one.

Bump checklist run for 0.58.0: `disposeInlineCompletions` still called unguarded, `setHoverDelegateFactory`
still set by every `StandaloneCodeEditor`, the `KeyCode` values `KeyCodes.cs` declares unchanged.
`_onEditorMouseLeave` changed: it keeps the hover again when the leave's `relatedTarget` is inside the widget
(see the hover-guard note below). 0.58 adds one runtime dependency, `@vscode/diff`, which the editor imports
statically for its diff computer and esbuild bundles like any other module (the standalone build has no wasm
path). The language set is unchanged: all 81 definitions folders are imported by `editor.main.js`, and the
All Languages page checks each id. Walked all 43 pages in Release with the console watched; Lifecycle (114),
Pivots and Modals (174), Collaboration (34) and All Languages (182) pass; diff decorations (22) arrive; a real
mouse hover survives entering its tooltip; completion lists and inserts.

## The package ships a module entry, not just bundles

`tps.json` sets `"outputBy": "Module"`. For a package that makes `tps --emit-package` embed every
variant of the compiled C#, tagged so the consuming site picks one:

| Variant | Embedded as | Taken by |
|---|---|---|
| `Formatted` | `Tesserae.Monaco.js` (+ `.meta.js`) | a Debug site (never chunked) |
| `Minified` | `Tesserae.Monaco.min.js` (+ `.meta.min.js`) | a Release site without `outputBy: "Module"` |
| `ModuleEntry` | `Tesserae.Monaco.mjs`, extracted as `Tesserae.Monaco.js` | a Release site with `outputBy: "Module"` |
| `ModuleChunk` | `chunks/Tesserae.Monaco/c<hash>.mjs` (4 today, all deferred) | the same |

Without it the package carried only the first two, and a chunked Release app (every Curiosity
front-end, and Tesserae itself, which ships chunks) evaluated a classic bundle against a Tesserae that
lives in ES modules. Debug cannot catch that, since a Debug site is never chunked. Nothing else is
declared: the compiler embeds all four itself, and re-listing `Tesserae.Monaco.js` under `resources`
is the Bridge-era spelling that now contributes only a load flag. `outputFormatting` no longer exists;
the build decides the shape.

**The sample is built the same way**, so the gallery's Release build (and the Pages site) is the
chunked configuration a consumer runs: `index.html` loads `tss.js`, `Tesserae.Monaco.js` and `app.js`
as `type="module"`, and pages are created with `Activator.CreateInstanceAsync`, which fetches a page's
chunk before constructing it. Verified in Chromium, Release (chunked) and Debug (one bundle) side by
side with identical results: all 34 pages by hash navigation with no page error and no failed request
(the only 404 is `/favicon.ico`); completion lists `Greet`/`Greeter` and inserts on accept; a real
mouse hover renders the markdown documentation; the diff's worker decorations arrive (22); the history
modal builds its diff (3 editors on the page); the modal page's editor mounts; the multi-editor opens
three tabs with three live editors; the document-settings overlay opens. The staged Pages site served
one directory down (`/tesserae-monaco/`) walks clean as well.

**The package pins are floors, so they follow the consumer, not the newest release.** A
`PackageReference` in a packable project becomes a `>=` dependency in the nuspec, and a consumer that
pins an older Tesserae than this package asks for gets NuGet's downgrade error (NU1605). So Tesserae is
pinned at the version Mosaik's front-end compiles against (`2026.10.72369`), not at whatever is
latest; `Transpose.BCL`, `Transpose.Core` and the SDK match Mosaik's pins exactly. Raise them together
with the consumer, and only past a version whose members this package actually uses. Nothing pins
`<LangVersion>`: the Transpose SDK overwrites it with the one version `tps` compiles at.

On the consuming side nothing else is needed: a plain `PackageReference` to `Tesserae.Monaco`, and the
app's own `outputBy: "Module"`. The compiler extracts Monaco into `assets/js/monaco` (it is a package
resource, see below) and picks the variant of the C# output, as for Tesserae and GraphKit.

## Monaco assets are a copy-through Transpose resource

`tps.json` declares one resource group, `monaco`: `assets/js/monaco/**` into `assets/js/monaco/`, with
`"load": false`. The compiler embeds the folder in the package DLL and extracts it into the site of
every project that references the package, so **every way of building a site gets Monaco** - `dotnet
build`, `tps` on its own, and the in-process `Transpose.Compiler.Library` a Curiosity workspace compiles
its own front-end with. Nothing is packed under `monaco/` and there is no MSBuild target.

It used to be the other way round: a `buildTransitive/Tesserae.Monaco.targets` copied the folder after
`Build`. That works only where MSBuild runs. A site built without it had no `assets/js/monaco` at all
(101 files), and every code editor answered a 404 for `monaco.js` - including the editor of the Build page
that publishes the front-end. Do not bring the target back; a resource is the one channel every build path
honours.

Three things that made "a resource" look impossible, and why each is not a problem now:

- **A `.js` resource is scripted into index.html.** Only a *bundle* group (a `name` ending in `.js`/`.css`)
  or one with the default `load`. This group's name is `monaco` and it says `"load": false`: copied, never
  scripted. (Mosaik's `monaco#name.js.dontload` suffix, which its server strips at runtime, is the older
  spelling of the same thing and is not needed here.)
- **A `.js` resource is paired with a `.min.js` by name and renamed.** A file that ships *alone* is
  copied through verbatim under its own name in every configuration, which is what every file in this
  folder is: esbuild's chunk names are baked into the entry's `import`s, so a renamed file is a 404.
- **`*` does not recurse.** `**` does, keeps each file's subfolder, and qualifies the
  embedded entry's name with it, so two files named alike in different folders do not collapse. An older
  compiler cannot read a package built this way at all (the build stamp's minimum compiler version), so it
  fails loudly instead of shipping half the folder.

Monaco's chunks are still esbuild's: they are resources here, not Transpose module chunks (which the
compiler names after the hash of its own output and links itself).

Verified, not assumed: the sample built in Release with no targets import has the same 101 files as the
bundle, byte for byte, and `index.html` names none of them; a consumer built with `tps restore` +
`tps --project` against the packed nupkg (no MSBuild anywhere) has all 101.

## Persisting history: what Monaco actually gives you

`PersistHistory(...)` (`src/History/`) keeps an editor's document across a reload and a closed browser.
Two things shaped it more than the feature list did.

**Monaco's undo stack is not persistable, and pretending otherwise is the trap here.** It lives in the
editor's `UndoRedoService` as `IUndoRedoElement` objects holding closures over the model - no public
accessor, nothing serialisable. What Monaco *does* hand out is `saveViewState()`, whose
`ICodeEditorViewState` its own typings call "(serializable)": `cursorState`, `viewState` (the scroll
offset) and `contributionsState` (folding among them). So the persistable history is a log of text
snapshots plus that view state, which is what `EditorHistoryEntry` is. Restoring one is applied as an
**edit over the full range**, not `setValue`, so it lands on Monaco's live undo stack and a user can
undo a restore.

That edit needs `pushUndoStop()` on **both** sides. Measured: without the leading one Monaco merges the
replacement into the undo element the user's last keystrokes are still building, so a single Ctrl+Z
undoes the restore *and* the typing before it - which is the exact "undo ate my work" that choosing an
edit over `setValue` was supposed to prevent. It looks correct in a test that restores into an
untouched document, and only fails after someone has typed.

**IndexedDB, not `localStorage`.** `sessionStorage` is out immediately - it is emptied when the tab
closes. `localStorage` survives and is wrong for the rest: it is synchronous, so every snapshot blocks
the thread Monaco lays out and tokenises on; it caps around 5 MB per origin, which a revision log of a
real file passes quickly; it stores strings only, so a view state costs a `JSON.stringify` each way;
and it has no index, so pruning by age means reading every key. The Cache API persists and is
asynchronous but is a store of HTTP responses keyed by request. File System Access handles are real
files and cost a user gesture and a permission prompt each - right for "save as", wrong for an autosave
nobody asked for. IndexedDB is asynchronous, sized against available disk, stores the view state as an
object through structured clone, and its indexes and cursors make "newest first" and "older than a
month" bounded rather than full scans. Note that persistent is still not permanent: a user agent may
evict a whole origin under storage pressure, which is what `MirroredHistoryStore` exists for.

`Transpose.Core` binds the whole IndexedDB surface (`dom.indexedDB`, `IDBDatabase`, `IDBObjectStore`,
`IDBIndex`, `IDBKeyRange`, `IDBCursorWithValue`), so per "Declare Monaco, not the platform" above
nothing is declared here for it. Four things that binding does and does not have, each found by
compiling:

- **`IDBTransactionMode.readonly` needs `@readonly`** - the field is literally named after the C#
  keyword. It emits `"readonly"`.
- **A ternary over two of those literal types does not compile.** `IDBCursorDirection.prev` and
  `.next` are distinct nested types that each convert to `IDBCursorDirection` but not to each other, so
  one arm needs the cast: `query.NewestFirst ? (IDBCursorDirection)IDBCursorDirection.prev : ...`.
- **There is no `getAll`/`getAllKeys`** on either the store or the index. Everything reads through a
  cursor, which is why `ListAsync` applies its limit inside the `onsuccess` callback rather than by
  advancing past rows - a row the query's timestamp bounds reject must not count towards it.
- **The store names for a multi-store transaction need `Script.ToArray`**, like anything else a C#
  array crosses on.

**A cast to an `[ObjectLiteral]` type works on a plain object read back from storage.** This decided the
whole record design and is worth knowing generally: `(HistoryRecord)value` emits
`Transpose.cast(value, HistoryRecord)`, which for a `$literal: true` type has no constructor to test
against and hands the same object straight back. Confirmed by reading the emit and running it. So one
`[ObjectLiteral]` serves both writing and reading, and the second `[External]` declaration of the same
shape that the reading side would otherwise need does not exist. A Transpose *class* would not do: its
prototype makes `structuredClone` refuse the value, which is the same trap `MonacoEditor.ToPlainObject`
exists for on the Monaco side.

Three smaller decisions, each of which cost a round to get right:

- **Two object stores, not one.** `revisions` holds the text snapshots; `places` holds one overwritten
  row per document with the caret and scroll. Folding them together would rewrite the whole document
  every time someone merely scrolled.
- **The revisions store has no key path and `autoIncrement: true`**, so the primary key is an insertion
  counter - which is what makes a reverse cursor over the `docKey` index newest-first without a second
  index on the timestamp.
- **`docKey` is length-prefixed** (`"17:gallery:demo-usersamples/history.cs"`) rather than joined by a
  separator, so there is no character to reserve or escape and no scope/document pair can collide with
  another.

**The viewer is composed, not drawn.** `EditorHistoryView` (and `EditorHistoryModal` around it, reached
as `editor.ShowHistory()`) is the revision list plus a diff of the selected revision against the
editor's current text. Every part of it is a Tesserae component: `SearchableList<T>` is the list *and*
the "search by content" box — its `ISearchableItem.IsMatch` runs over each revision's stored text, which
is what makes the search a content search — a `Banner` is the "contents are identical" notice with its
own dismiss, a `SplitView` gives the two panes a draggable divider, and `Collapse()`/`Show()` are how
the notice and the second pane header come and go. There is no `HTMLElement` in it beyond the
`IComponent.Render()` signature, and **no stylesheet**. The first version hand-rolled the rows as divs
with a `<style>` element injected for their hover and selected states; composing them instead deleted
that file's worth of CSS and got the hover, the scrolling, the empty state and the search for nothing.

**A row is a `Button` with `ReplaceContent(...)`**, which is the toolkit's own answer to "what owns a
row's behaviour" — `ListItemText`'s docs say as much: it draws text and nothing else, and the *lister*
owns the border, the hover and the click. A default `Button` is already transparent, borderless and
shadowless and brings the themed hover and pressed backgrounds, the pointer, the focus ring and
Enter/Space with it, so a flat list row costs one call and no CSS. Two things to know:

- **Never give the button itself a background.** A `Button` with one is a *coloured* button, and a
  coloured button brightens on hover: `Background(...)` adds `tss-btn-filter-effects`, whose `:hover`
  is `filter: brightness(1.1)`. That is right for a saturated brand colour and wrong for a near-white
  wash — 235 × 1.1 clamps to 255, so the selected row went **pure white** under the pointer while the
  computed background never changed. Not a fault in the toolkit: the row is not a coloured button, so
  it should not say it is. The selected wash goes on a `Stack` *inside* the button, which is the whole
  reason `Revision` has a `_surface` — and it carries the padding too, so the wash covers the row
  rather than sitting inside its inset.
- **Clear a background rather than setting it to `transparent`.** An inline style beats the class rule,
  so a transparent one leaves the hover with nothing to paint — measured on the first version of this,
  where the rows stopped answering the pointer at all while looking exactly right.
- **`Button.Color(...)` is worse than `Background(...)` here**: it adds `tss-btn-nobg` permanently, and
  that rule sits *after* the default hover rule in the stylesheet, so the hover stays dead even once
  the inline style is gone.
- A `Card` was the first attempt (it has `HoverColor()` and `OnClick`) and reads as a card, which a list
  of revisions is not. `OmniResult` was the second, and is worse: it has the list-row visuals, but it is
  the *omnibox's* row — checkbox selection semantics, a pages rail, modal-opening — and `tss-omniresult`
  in a history sidebar misleads whoever reads it next.

**The author is a component the host supplies**, through `EditorHistoryView.RenderAuthor(...)`. What a
revision carries is whoever the store recorded, which in a real app is an id; the name behind it is a
lookup. So the hook hands back an `IComponent` rather than a string, and `InlineLabel(async label =>
…)` is the whole mechanism: built from a task it draws a skeleton while the task runs, shows whatever
the task set on it, and takes its own slot out of the line — separator included — when the task sets
nothing, which is what an id nobody can resolve should look like. Setting the hook after the rows have
loaded re-draws them, so `editor.ShowHistory().RenderAuthor(...)` stays one line. The default, when a
host says nothing, is an `InlineLabel` of the recorded name behind a swatch of its own colour.

Two things it needs from the recorder, which is why they exist on `EditorHistory`: `CurrentText` (the
diff's right-hand side, re-read after every revert rather than captured once) and `IsAttached` (whether
`Restore` has an editor to put a revision into — the Revert button is disabled without one).

**A revision says where it came from and who made it**, because a history fed by one browser is the
uninteresting case: as soon as a server mirrors it, a list mixes drafts this browser saved with
checkpoints someone else made, and a reader cannot use it without being told which is which.
`EditorHistoryEntry.Origin` (`Local` / `Remote` / `Unknown`) and `.Author` carry that, `origin` is
stored as the *string* `"local"`/`"remote"` so an unknown value reads back as `Unknown` rather than as
the wrong member, and nothing has to be labelled by hand in the normal arrangement — the recorder
stamps `Local` on what it writes, and `MirroredHistoryStore` stamps `Remote` on everything it reads
back from the store behind it, whatever the row itself says (a revision this browser mirrored is,
from another device, exactly the one that did not happen there).

That is also why `MirroredHistoryStore.ListAsync` **merges** rather than preferring the primary, which
is the one place the store's "a primary that answers is trusted" rule does not hold: browsing means
seeing all of it, and two sources interleave in time. It dedupes on the *timestamp*, since the two
stores key rows differently (an IndexedDB insertion counter against whatever a server uses) and cannot
be compared by id, while a mirrored revision is the same millisecond on both sides. `GetLatestAsync` is
untouched — what a reload restores is still the local draft when there is one.

Three things about the row that each took a measurement:

- **What a revision was is not a line count.** The rows carried one and it was the first thing to go
  when the list had to get out of the diff's way: the pane beside it says what changed, exactly, and a
  number that only ever means "bigger or smaller than the last one" spends a line saying less than
  that.
- **Sort over the union, in the view.** Every store answers newest-first on its own, so it is tempting
  to trust the order; but a `DelegateHistoryStore` is whatever a host wrote, and a merged list has no
  inherited order at all. `LoadAsync` sorts.
- **Hashing a name onto 0-359 for its colour does not work.** Two names that land eight degrees apart
  are one colour rendered inconsistently, not two colours. Measured with the demo's own names:
  "Alex Kim" and "build-bot" came out seven degrees apart, both green. It picks from a palette of ten
  mutually distinguishable hues instead, so two people are either clearly different or exactly the
  same — and the name is written in the pill, which settles the second case. The slot comes from the
  hash's whole range (`hash * 10 / modulus`), not `hash % 10`: the low digits of an accumulator that
  small are barely mixed, and the remainder put two of the three demo names in one slot.
- **Only the swatch is coloured.** A hue picked to read on white is the one that disappears on a dark
  surface, and nothing re-renders the row through a theme change — so the label keeps its own themed
  text colour and the hue is carried by `InlineLabel.SetColor(...)`, a square that is exempt from the
  line's grey precisely because it is nothing but its colour.

**Read everything off the editor before the first `await`.** `Detach` starts the flush and then drops
the surface, so an `async` body only sees a live editor up to its first `await`. This bit twice: first
by reading the place inside the second write, then — after that was "fixed" — by passing
`CapturePlace()` as an *argument* to it, which is evaluated where it is written, i.e. still after the
await. Both readings have to be locals taken before either write. The symptom is subtle: the caret
still came back, because an earlier debounced save had written one, just not the one the user left at.

**The debounce needs `visibilitychange`.** A snapshot fires after typing stops, so the last keystrokes
before a tab closes exist only because the recorder also flushes when the page is hidden. That event
rather than `beforeunload`, which a mobile browser switched away from may never deliver.

Verified in a browser, Debug and Release: typing then reloading restores the text and the caret to the
same line and column; the flush on hide saves an edit made well inside the debounce; restoring on mount
adds no revision of its own; navigating away and back keeps the text; undo after a restore reaches back
past it; the stored record carries the documented field names with `viewState` as a real object;
querying a second scope's key returns nothing; and pruning 30 rows to 20 keeps the newest 20, pruning
by a 5-second age keeps exactly the 4 inside it, and a delete empties the document.

## The `MultiEditor` shell

`src/MultiEditor/` is the tabbed shell around the editors - the shape of Mosaik's `manage/build` view,
made general: a `Tree` of `EditorDocument`s, a `Pivot` with one tab per open one, and the wiring
between them. It exists because that wiring is what every editor shell re-writes; the rule for what
goes in it is **compose Tesserae, do not draw**. Everything visible is a Tesserae component - `SplitView`,
`Tree`, `Pivot`, `SearchBox`, `CommandPalette`, `Dialog`, `TabSaveIndicator`, `UnsavedChangesGuard` -
and the package ships no stylesheet of its own; a status tint is `Tree.Item.IconColor`, a tab title is
an `HStack` of `Icon` and `TextBlock`. When something generic is missing from Tesserae, it goes into
Tesserae: this shell is why `Pivot` closes on a middle click and selects the neighbour on close, and why
`Tree` has `Filter` and `Item.IconColor`. **The Tesserae pin therefore has to carry those**, which every
published Tesserae from `2026.9.70414` on does.

Decisions that shape it, each the cheapest way to a behaviour a user notices:

- **A document opens once, and a second open reveals it.** Every route into a document - a tree row, the
  Ctrl+P palette, `?open=`, a host's own `Open(...)` - goes through the one private
  `Open(document, focus)`, which keys the open set by `EditorDocument.Id`: an id already open is re-bound
  (a title or status that changed shows on the tab), brought to the front and *focused*, and no second tab
  or editor is built. The id is the identity, which is why the constructor insists on one and why nothing
  else - a title, a folder, a document instance - is compared: a host that re-creates its `EditorDocument`s
  on every catalog refresh keeps its tabs, and a host that changes a document's id has renamed it as far as
  the shell is concerned. Two things this costs a line each: the focus is what makes a repeat click *do*
  something (selecting a tab that is already in front is invisible otherwise), so it is deliberately not
  applied on the restore path - `OpenPending` passes `focus: false`, since a page load that steals the
  caret into an editor is a page load that scrolls somewhere the user did not ask for - and a click on a
  document whose text is still loading has no editor to focus yet, so `OpenTab.Focus` records the intent
  and the editor's `OnRendered` spends it. `Reveal(id)` is that half on its own, for a host that wants to
  bring an open document forward without opening one that is not. `RevealInTree(id)` is the tree's half: it opens every folder
  above the document (through `Tree.Item.Expanded`, so the expansion is remembered and persisted like a user's) and
  scrolls the row into view on the next frame, once the opened folder's rows are laid out. A host whose documents are
  opened from somewhere other than the tree calls it from `OnActiveChanged`; an id the catalog does not have yet is
  kept and revealed when `Documents(...)` delivers it. The strip is checked as well as the open
  set (`_tabs.TabIds.Contains`) before a tab is added, so a tab the pivot still carries under an id the
  shell has forgotten is removed rather than joined by a twin under the same key.
- **Two pieces of the pivot's state outlive a closed tab, and both cost a bug.** `RemoveTab` leaves
  `SelectedTab` naming the tab it just removed when that was the last one - so re-opening the document
  that was closed *last* built its tab, then hit a `Select` the pivot read as "already selected" and
  skipped, leaving the new tab's content unrendered: an empty pane, and no editor at all, until another
  tab was opened. Measured as `monaco.editor.getEditors().length == 0` with the pivot's content div
  holding one leftover node. Hence `refresh: true` on the select that follows a *newly created* tab -
  a tab that has just been built has nothing cached to re-render, so the refresh is free there, while
  passing it on the reveal path would tear a live editor's node out and put it back. And `RemoveTab`
  does not remove the tab's cached *content* either - `ClearChildrenExceptCached` only ever hides a
  cached node - so `OpenTab.Dispose` takes the content element out itself, which is both what keeps a
  session's worth of closing tabs from piling up hidden nodes in the pane and what lets a `Content`
  tab's component see that it has left the DOM.
- **Hidden tabs stay mounted.** Tabs are `cached: true`, so the pivot only hides the ones not in
  front, and the editor in a hidden tab keeps its caret, scroll, undo history and markers for free.
  The alternative - one editor and `SetModel` per tab, with view state saved and restored - is what
  the Several Documents page shows and is cheaper per tab, but a tab whose content is a form rather
  than an editor has no model to swap, and the shell has to host both. Closing a tab is the one-way
  door: `OpenTab.Dispose` calls `CodeEditor.Dispose()`, since a mere removal would only tear the
  editor down until its next mount.
- **Dirty state is a DOM id.** `TabSaveIndicator.TabId("tssm-doc", id)` is put on the tab title, and
  `MarkDirty`/`MarkClean`/`OnSave` go through it - which is what lets `UnsavedChangesGuard.TrackOpenTabs()`
  find the dirty tabs for the leave-page prompt without the shell and the guard knowing each other.
  A code editor's dirty state is `Text != savedText`; a `Content` tab reports its own through
  `MultiEditor.MarkDirty`.
- **The URL is read before it is written.** Re-opening the tabs from `?open=` selects each in turn, and
  each selection rewrites the query string - so `?active=` is read first, and nothing is written until
  the restore has run (`_urlRestored`). Ids the URL names that the catalog has not delivered yet wait
  in `_pendingOpen` and open when `Documents(...)` arrives, so a host can mount the shell before its
  first server round trip. Documents opened outside the catalog (`Open(document)`, a "new file") are
  not written: nothing could re-open them.
- **`Documents(...)` rebuilds the tree from scratch** and re-binds open tabs by id. Folder expansion is
  remembered per path (`_expanded`) and re-applied, which is also what `PersistLayout` stores; opening a
  folder for a filter match does not touch it, because `Tree.Filter` raises no `OnExpanded`.
- **A host's own controls go on the shell's rows, not above the shell.** `FilterActions(...)` puts them
  to the right of the filter box (the box is `W(10).Grow()` there, not `WS()`, so a 100% width does not
  squeeze them) and `TreeHeader(...)` between the filter row and the tree, collapsed while empty. Without
  them Mosaik's Build view had to put its filter button in a row of its own above the whole shell, far
  from the box whose results it filters.
- **Ctrl+S twice over.** Inside Monaco `CodeEditor.OnSave` binds the key ahead of the browser; outside
  it - focus in a form tab, or nowhere - the shell's own `keydown` listener saves the active document,
  and skips a press whose target is inside `.monaco-editor` so a save does not run twice.
- **On a phone the tree and the documents take turns.** While `Theme.IsMobileMode` is on, `ApplyLayout`
  shows one pane at a time, the way an app shell's `Sidebar.AsPage` does: the tree fills the shell until a
  document opens, then the document fills it under a back bar (`tss-sidebar-page-bar` classes, so it
  matches `SidebarPageBar` with no stylesheet here) whose button calls `ShowTreeOnPhone()`. Closing the
  last tab brings the tree back. Only the split's pane widths and the panes' visibility change; the
  editors are never moved in the DOM, which would tear them down and lose their undo. The splitter is
  hidden on a phone and the desktop width is kept in `_treeWidth`, so widening the window restores it.
  It follows `Theme.OnMobileModeChanged` only while mounted. The tree is `Compact()` on a desktop only:
  on a phone its rows are touch targets, so `ApplyLayout` switches it to Tesserae's regular density, and
  Tesserae's `tss.mobile.css` (from the release after 2026.10.71970) makes every tree row and pivot tab
  44px there whatever the density. The back button's accessible name is
  `PhoneBackLabel(...)`, for a host that translates.
- **A host with a page-mode sidebar keeps the tree there instead.** The turn-taking above is for a
  shell that is a widget on a page (the gallery, a modal). An app whose sidebar is already a page on a
  phone (`Sidebar.AsPage`, Mosaik) would otherwise show two back bars stacked, so it calls
  `TreeOutside()`, mounts `TreePanel` in a `SidebarComponent` of a child sidebar it `ShiftTo`s, and calls
  its sidebar's `ShowContent()` from `OnDocumentShown` - Tesserae's rule for a list inside a
  `SidebarComponent`, and the shape of Mosaik's chat history. `TreePanel` lives in `_treeHost` inside the
  split because `SplitView.Left` styles the element it is given *as the pane*: handed the panel directly,
  `Close()` and the pane width travelled with it into the sidebar and collapsed it there.

Verified in the gallery with Playwright, Debug and Release: three tabs open with three live editors,
the URL carries the open set and the active tab through a reload, a middle click closes, a dirty tab
prompts and "Close without saving" discards, a content search filters the tree to one folder, a flagged
document turns its icon red, a form in a tab reports its own dirty state, Ctrl+P opens by name, and an
untitled document joins the tree and the URL when saved. Also that a document opens once: clicking a row
a second and a third time leaves the tab and editor counts where they were and moves the caret into the
editor that is already there (`monaco.editor.getEditors()` counted per click, `hasTextFocus()` naming
which one has it), and a reload that re-opens three tabs leaves the focus on `document.body`. And that
closing a document and opening it again - the last tab or one of several, a code editor or a form -
comes back with a live editor and exactly one content node per open tab, through three open/close
rounds, with the dirty prompt's Cancel keeping the editor it was asked about.

### Views: a named subset of the catalog

`Views(scope, store)` adds *views* to the shell: a view (`EditorView`) is a name plus document ids plus
folder paths, and picking one filters the tree to it. A catalog of any size has more in it than one
piece of work needs, and a view is the set someone wants in front of them while doing that work. What
shaped it:

- **A view holds ids and paths, never documents.** The catalog is the host's and may arrive after the
  view does, so an id the catalog lacks is kept and simply matches nothing until the document comes back.
  A folder member is a *prefix* — `endpoints/search` covers everything at or beneath it, including
  documents created later — which is what keeps "everything under this folder" true as a feature grows.
- **Membership is edited from the row's right-click menu**, not from a bulk checkbox mode: "Add to view ▸"
  lists the views that do not already cover the row, then "New view…"; "Remove from '<active>'" appears
  when the active view lists the row *directly*, and a document covered through a folder gets a disabled
  line saying which folder, so nobody wonders why Remove is missing. A view made from a row is **not**
  switched to — whoever is doing this is picking rows out of the full list, and switching would hide every
  row they were about to add next. The header's ⋯ menu ("New view…", which does switch, then shows the
  empty-view hint; "Rename view…"; "Delete view") and the `Dropdown` above the filter are the other half.
  Tree rows nest, so a right-click bubbles through every ancestor's `OnContextMenu`: the handler answers
  only when `e.target.closest(".tss-tree-item")` is its own element, calls `preventDefault` itself
  (Tesserae's listener does not), and subscribes with `clearPrevious: false` so a host `TreeCommand` that
  `HookToParentContextMenu()` keeps working.
- **`localStorage` by default, and that is not the history decision reversed.** Every reason history
  needed IndexedDB is absent: a scope's views are a few hundred bytes, read once per mount and written on
  a gesture, with nothing to index or prune. `LocalStorageViewStore` keeps one JSON array per scope under
  `tesserae-monaco-views:<scope>`; `IEditorViewStore` is the seam and `DelegateEditorViewStore` (three
  optional lambdas) is how a host puts views on a server — the package makes no HTTP call itself, as with
  history. The record (`ViewRecord`, an `[ObjectLiteral]`) types its arrays as `ReadOnlyArray<string>`,
  which is the bare JavaScript array at runtime — written through `Script.ToArray` so no `$type` stamp
  leaks, and read back by index rather than enumerated, because what `JSON.parse` hands over has none of
  a C# array's bookkeeping. `Guid.NewGuid().ToString("N")` is the id.
- **One filter, composed.** `RefreshFilter()` is the only place the tree's filter is set or cleared: a
  search term, an active view, or both. `ApplySearch`'s empty-term branch used to `ClearFilter()`
  unconditionally, which would have dropped the view. A folder the view lists "matches" the predicate, so
  an empty one stays visible and its subtree keeps the user's expansion — but only while nothing is
  searched, since a match keeps its whole subtree and would defeat the search. `RebuildTree` lifts the
  filter first (`Tree.Clear` keeps it, and every `Add` would re-apply it per row) and applies it once at
  the end. Ctrl+P still lists the whole catalog: it is how a hidden document is reached, and opening one
  works normally — only its row is hidden.
- **The picker is rebuilt, never poked.** `Dropdown` reports a change through a `setTimeout`, so marking
  a live item selected comes back around as an `OnChange` after any re-entrancy flag has cleared.
  `RefreshViewPicker` always goes through `Items(...)` with `SelectedIf`, which fires nothing, and
  `SelectView` is idempotent so the echo is a no-op — and still rewrites the URL, which is how an id the
  scope does not have gets dropped from `?view=`.
- **The active view is restored through one hand-off.** The list arrives asynchronously, so
  `RestoreFromUrl` and `RestoreLayout` only set `_pendingViewId` (URL wins: the layout path defers when the
  URL names a view) and `LoadViewsAsync` applies it. `UpdateUrl` writes the *pending* id too — re-opening
  the tabs rewrites the query string several times before the store answers, and each rewrite would have
  erased it. `SaveActiveViewToLayout` writes `<layoutKey>:view` from `SelectView`, not from `SaveLayout`,
  which only runs on expand/collapse.

Verified in the gallery with Playwright: a view made from a row leaves the picker on All documents; a
folder and a file join it from their menus; picking it shows exactly `endpoints > search > *` and the
file, writes `?view=<id>` and the layout key, and both restore it through a reload (URL first, layout
without the URL, a bogus id falling back to all and leaving the URL); a search inside the view finds
`people.cs` and not `people.json`, and clearing it returns to the view; Ctrl+P opens the hidden
`upload.cs`; a document covered through its folder explains itself; removing the folder leaves the
directly listed file; the hint appears once the last member goes; rename shows in the picker, delete
returns to all and removes the storage key; and navigating away and back is clean.

### Settings attached to a document

Code rarely stands alone: an endpoint has a route, a method and an authorization level, a task has a
schedule, an index has a field and a model. `EditorDocument.Settings` is that half —
a `Func<IComponent>` the host builds — and setting it puts a **`DocumentHeader`** strip above the editor
and lets `ShowSettings(id)` open the component in a **`DocumentSettingsModal`**.

**The shell does not draw the form, and cannot see inside it.** Same rule as the language providers: the
host builds the fields (Tesserae's `PropertyGrid<T>` over a plain object is the short way, and the
gallery's task document does exactly that) and reports what changed with
`MarkSettingsDirty(id, names)` / `MarkSettingsClean(id)`. That one call is the whole seam — the values,
the form and the baseline all stay with the host.

**And it says nothing of its own.** Every label, tooltip and line comes from the
`DocumentSettingsText` handed to `SettingsText(...)`; the package ships the scaffold and none of the
copy, because an application that translates its interface cannot use English baked into a component
(in Mosaik each of these strings carries `.t()`). The *phrasing* of "what changed" is host-side too —
`TabTooltip` and `ClosePrompt` are given the facts (whether the code changed as well, and which
settings did) and return the sentence — so the pluralising and the "1 setting (Path)" listing live with
whoever owns the language. Nothing has a default: a member left null is simply not said, and the
surface degrades to its structure rather than to English — a button with no label is drawn as its gear
alone (verified: icon-only 36px, still filling brand-coloured when dirty), an absent tooltip is no
tooltip, an absent footer line leaves that row empty at the same height, and an absent close-prompt
line leaves the prompt as it is for a document with no settings. The strip carries
`tssm-document-header` as a stable hook. Reproducing `SettingsHolder` in the package was the
alternative and is the wrong trade: Mosaik's own editor shows how much of a real settings form is
domain-shaped (node-type pickers, embedding-model lists, code-typed settings), and none of that could
live here.

Four decisions, each of which a different arrangement gets wrong:

- **The strip is where the button goes.** It is the only always-visible place the shell owns — a tab
  title has room for an icon, a name and its unsaved marker and nothing else (it ellipsizes at 220px),
  and a click inside a tab fights tab selection. `Pivot`'s titlebar would be the nicer home — VS Code's
  editor-group actions sit there and it costs no vertical space — but its wrapper is closed, holding
  only the two scroll buttons and the overflow `⋯`; opening it up is a Tesserae change, not a local one.
  A Monaco overlay widget collides with the scrollbar and the minimap, and the tree row's `⋯` menu and
  the palette are secondary paths, not affordances. **And the strip is a summary, not just a button**:
  `SettingsSummary` draws the identity-defining settings as chips, so the important ones are readable
  without opening anything and it is obvious the document *has* settings.
- **The overlay is almost nothing, on purpose.** A name, the close button in its corner, whatever the
  host built, and Save. Everything a real settings form also wants — a Revert button, validation, sections,
  help — goes in the host's component, which is what keeps one overlay usable for settings this package has
  never heard of; the first version grew a Revert button, a Close beside Save and a status line, and each
  of them was a guess about someone else's form. It is an **editing surface, not a transaction**: editing a
  setting makes the *document* unsaved, exactly as typing does, so there is no Cancel that discards and no
  second save — closing keeps the pending edits, and Save is the document's own save (the one Ctrl+S runs,
  which persists the code and the settings together through `EditorDocument.Save`). A modal Save/Cancel
  *plus* a tab that goes dirty is the confusing arrangement this avoids: two saves that can disagree about
  what "saved" means, and a Cancel that contradicts the marker it just raised.
- **The tab's marker cannot say which half changed, so the strip does.** `TabSaveIndicator.MarkDirty`
  adds a class and the CSS replaces the tab's `×` with one 7px dot — a boolean, and rightly so
  ("this document needs saving" either way). *Which* is carried by four other places: the settings
  button goes from flat to a **filled** brand-coloured one and counts (`Settings - 2 changes`, its
  tooltip naming them), a changed chip shows the **pending** value in the accent colour, the overlay
  names them in its footer, and the close prompt says whether the code changed as well. A host that
  does not track names can report dirty alone and still get the marker, without a count.
- **Dirty is composed, not overwritten.** `OpenTab` keeps a *body* half (the editor's text, or a
  `Content` tab reporting itself through `MarkDirty`) and a *settings* half, and `IsDirty` is the OR —
  so `MarkDirty(id, false)` does not clear a pending settings edit, `OnDirtyChanged` fires only when the
  composed value flips, and a successful save clears both. The button flat-and-then-brand is one class
  toggle rather than an inline style: a default `Button` already carries `tss-btn-default`
  (transparent, no shadow, themed hover), `NoBackground` keeps it flat once `IsPrimary` is on, and
  `.tss-btn-primary.tss-btn-nobg` is a stylesheet rule that colours the label and the icon. No CSS
  ships with this.

**The overlay says nothing about dirty state; the strip does.** A notice inside it was tried twice and
dropped both times, and the second attempt is the useful record: as a `Banner` above the fields it shoved
every field down the moment something changed — a settings form is the one place that must stay still,
since the pointer is on the control that just moved — and moving it to `Modal`'s middle footer slot
(`.tss-modal-footer-content`, a fixed-height, no-wrap, clipping row) did fix that completely, measured at
the same pixel across clean → dirty → reverted. It went anyway: the settings button on the strip already
carries the state, it is visible whether or not the overlay is open, and a second telling inside the
overlay was furniture the host could not remove. If a form wants to say something about its own state, it
says it — the overlay hands it the whole content area.

Two smaller ones: **"changed" means against what was saved**, never against a setting's default — a
document opened and left alone has nothing changed however far its values sit from the defaults — and
`EditorDocument.Settings` is called **once per tab**, with both the overlay and the host's component kept
for as long as the tab is, so a half-typed value survives closing it, the same way a hidden tab keeps its
editor. A form that offers to put its values back re-renders itself (the gallery's does, from a container
it owns); the package has no revert of its own to keep in step with it.

Ctrl+comma opens it, bound **twice** for the same reason Ctrl+S is: Monaco answers keys first, so the
editor gets its own `AddCommand` and the shell's `keydown` skips a press that came from inside
`.monaco-editor`. The palette lists every document with settings under a `Settings` section, which is
the only way in for a document whose tab is not open yet.

Verified in the gallery with Playwright, Debug and Release: the strip appears only for a document with
settings and shows its chips; editing the path fills the button brand-coloured with `1 change`, accents
that chip with the pending value and raises the tab's dot, while the overlay stays silent; the tab's
tooltip distinguishes settings-only from both halves and the close prompt says which
("`1 setting (Path) changed; the code itself did not.`" against "`The code and 1 setting (Path)
changed.`"); the overlay carries a name, an `×` and Save and nothing else; Save clears both halves and
closes; the form's own Revert restores the saved value and re-draws itself; the `×` closes without
discarding and reopening finds the same form; Ctrl+comma opens it from inside the editor; the palette's
Settings entry opens it; the `PropertyGrid` form reports through the same seam; and a pending edit
survives navigating away and back, re-reported from `OnOpened`.

## Collaborative editing: `MonacoYjsBinding` (and why not y-monaco)

`src/Yjs/` binds a Tesserae `Y.Text` (Tesserae's `Tesserae/src/Yjs/`, Yjs 13.6.33 loaded on demand) to a model and
its editors: `MonacoTextComponent.BindYjs(text, awareness, undo)` for the components, or
`new MonacoYjsBinding(...).Attach(model).AddEditor(editor)` for a host's own editors. Remote cursors are drawn by
`YjsCursorStyles`. The gallery page is **Collaboration**, with a self-test (34 checks).

### What y-monaco 0.1.6 is, and what it gets wrong

[y-monaco](https://github.com/yjs/y-monaco) (`npm pack y-monaco@0.1.6`, one 220-line file, peers
`monaco-editor >=0.20`, `yjs ^13.3.1`) was reviewed against monaco-editor 0.57.0 and yjs 13.6.33 before writing this.
It was not bundled: it imports `monaco-editor/esm/vs/editor/editor.api.js` itself (a second Monaco unless the host
bundles exactly that path) and calls Monaco from script, where this package declares Monaco instead.

- **API compatibility: fine.** Everything it calls still exists in 0.57: `deltaDecorations` (deprecated in favour of
  `createDecorationsCollection`, not removed), `model.onDidChangeContent` (`changes[]` with `rangeOffset`,
  `rangeLength`, `text`), `applyEdits`, `getOffsetAt`/`getPositionAt`, `onWillDispose`, `Selection` /
  `SelectionDirection` / `createWithDirection`. Its Yjs surface (`beforeAllTransactions`, relative positions,
  `observe` deltas) is unchanged in 13.6.
- **Line endings: desyncs.** It assumes model offsets equal `Y.Text` indexes. Monaco normalises every line break of a
  model to the model's EOL, so a CRLF model writes `\r\n` into the shared text and an LF peer then counts one
  character less per line: inserts land in the wrong place. Mixed line endings in the shared text cannot be
  represented in any Monaco model at all.
- **Undo: not handled.** Remote edits go through `applyEdits` (correctly kept off Monaco's undo stack), but Ctrl+Z
  is left to Monaco's own stack, which knows nothing of remote edits; there is no `Y.UndoManager` integration.
- **Leaks.** `destroy()` never removes the decorations it drew, never disposes the `onDidChangeCursorSelection`
  listeners, and registers `awareness.on('change')` once per editor but removes it once. Editors are a fixed `Set`
  given at construction; the local selection stays in the awareness after `destroy()`.
- **Cursor CSS is the app's problem.** It emits `yRemoteSelection-<clientID>` / `yRemoteSelectionHead-<clientID>`
  classes and the host has to write a rule per client. No name label.
- **Every caret move publishes**, even a programmatic one, and an unchanged selection is re-sent on every remote edit.
- **Embeds** in the text break its offset arithmetic (`insert.length` of an object).
- **Its awareness shape is the interop contract**: `selection = { anchor, head }`, the `RelativePosition` objects
  themselves, which JSON-encode with their null fields. It hands what it receives straight to
  `createAbsolutePositionFromRelativePosition`, which reads an absent `item` as an ID - so a peer must not publish
  `relativePositionToJSON` (it drops nulls) or a y-monaco client throws on a caret at the end of the text.

### What the binding does instead

- **LF model, mapped offsets.** The model is set to LF on attach (after `setValue`, which re-detects the EOL from the
  content) and again after any host edit that changed it. While the shared text holds a `\r`, a copy of it
  (`_shadow`) maps offsets: a `\r\n` pair is one model character. Without a `\r` the mapping is the identity and
  costs nothing. The copy starts from `model.getValue()` when a remote insert brings the first `\r` (identical up to
  then) and is updated op by op, because a remote delete's model length depends on text that is already gone from
  the `Y.Text` by the time the observer runs.
- **Local edits:** one transaction, origin the binding, changes applied right to left (Monaco reports them all against
  the pre-event document). Sorted by index into the array: a `List<IModelContentChange>` cannot be constructed
  (`genericName` of an `[External]` type with no runtime object - the same trap as `List<IJsDisposable>`).
- **Remote edits:** `applyEdits` per delta op; every editor's selections are saved as relative positions on
  `beforeAllTransactions` and restored after.
- **Presence:** published only from the editor with text focus, and only when the JSON changed. Remote carets and
  selections are a `createDecorationsCollection` per editor; colours and names go into one `<style>` per
  collaborator (plus one base sheet), reference-counted across bindings and removed with the last one. Colour and
  name come from another peer and are untrusted: a colour is used only if it is a hex or colour-function literal,
  the name is written as an escaped CSS string.
- **Undo:** a `Y.UndoManager` tracking only the binding as origin (`null` removed). Ctrl+Z / Ctrl+Shift+Z / Ctrl+Y are
  bound through `EditorSurface.AddCommand` on a bag that is never released, because Monaco cannot remove a command
  rule; once the editor is no longer bound the handler falls back to Monaco's `undo`/`redo`, so an unbound editor
  does not lose undo. The selection before each step is kept in the stack item's `meta` and restored when it is
  undone.
- **Remount:** `MonacoTextComponent` calls `AttachSurface` at the end of `BindSurface` and `DetachSurface` in
  `UnbindSurface`; the shared text keeps receiving while the editor is gone and the new model takes its content.

Verified in Chromium, Debug and Release: the page's self-test (concurrent random edits, offline and back, CRLF text,
caret carried through a remote insert, remote carets drawn, undo local, remount, dispose) passes; Lifecycle (114)
and Pivots and Modals (174) still pass. Interop with the real y-monaco 0.1.6 was checked by bundling it against the
page's `window.Y` / `window.monaco` and binding a CRLF model with it next to a `MonacoYjsBinding` on another document:
both documents and both models stay equal through edits on either side, each draws the other's caret and selection
(the C# caret at the end of the text included), and disposing the C# binding withdraws its selection.

## No language intelligence

The package ships **no** completion, hover or formatting logic — those are delegates the host supplies
(`OnCompletion`, `OnHover`, `OnFormat`, `ValidateAsYouType`). Keep it that way: it is what lets the
package depend on Tesserae alone, and what lets Mosaik keep its server-backed C# providers while using
these components. Don't add an HTTP call, a `Mosaik.*` reference, or a bundled analyser.

Equally, don't add a Mosaik-specific language. `PatternSyntaxEditor` stayed in Mosaik; only the general
mechanism came across, as `LanguageDefinition` + `MonacoEditor.RegisterLanguage`.

## Monaco is declared, not scripted

There is **no `Script.Write` in this package**. `src/Interop/` declares the global `monaco` object to
the compiler with `[External]`, and `src/Types/EditorOptions.cs` + `src/Types/MonacoProviders.cs`
declare the `[ObjectLiteral]` payloads that cross the boundary. Nothing is emitted for an `[External]`
type — a call site compiles straight to the JavaScript it names — so a typo or a wrong argument is a
build error instead of a runtime one, and adding a member to an interface costs nothing at runtime.
Keep it that way: reach for a new declaration, not a script string.

Rules learned wiring that up, each confirmed by reading the emitted JS:

- **`[Convention(Notation.None)]` on every external type**, or the compiler camel-cases members and
  `monaco.KeyMod.Alt` is emitted as `monaco.KeyMod.alt`. `[ObjectLiteral]` *fields* are already left
  alone, so those only need `[Name]` when the field name has to differ from the JavaScript one.
- **`[Name]` does not survive overloads.** Two methods that emit the same JavaScript name get a `$1`
  suffix and stop matching Monaco — declaring `getOption` twice, for its string and number ids, gave
  `getOption$1` and `getOption`. It is declared once, as `getNumberOption`, for that reason.
- **`[Name]` cannot express a dotted key.** `[Name("editor.background")]` on an `[ObjectLiteral]` field
  emits `$o.editor.background = …`, a nested access. Theme colours are set with `Script.Set` instead,
  which is the one place a JavaScript name is still a string.
- **An `[ObjectLiteral]` emits only the fields actually assigned**, which is what lets one
  `EditorOptions` type serve both construction and `updateOptions`, where an unmentioned option has to
  stay untouched. `new EditorOptions { readOnly = true }` is exactly `{ readOnly: true }`.
- **A C# array carries `$type`, so it cannot be `structuredClone`d.** `System.Array.init` stamps the
  array with the Transpose class describing its element type — a *function*. Monaco hands a
  formatter's edits to its editor worker to be minimised, and posting a typed array fails the whole
  worker message with `DataCloneError`. Use `Script.ToArray` for anything Monaco forwards to a worker;
  arrays that stay on the main thread (markers, completion items, theme rules) are fine as they are.
- **Two declarations on one type cannot share a `[Name]`, but on two types they can.** `getOption` is
  heterogeneous - each option id has its own value type - and `IStandaloneCodeEditor.getNumberOption`
  already claims the name, so a second declaration there would be emitted as `getOption$1` and stop
  matching Monaco. `IStringOptions` is a separate `[External]` interface declaring the same call for
  string-valued ids; the direct cast that reaches it emits nothing, so `((IStringOptions)editor)
  .getOption(id)` is exactly `editor.getOption(id)` in the output.
- **Never `await` an `IPromise`.** Its awaiter is typed as handing back the resolved values as
  `object[]`, but `Transpose.toPromise` passes a native promise straight through — so the awaited value
  is the single resolved value, `.Length` reads `undefined`, and the result silently vanishes. That is
  exactly how the hover provider looked when it broke: no error, just no tooltip. Use `IPromise.Then`;
  `MonacoEditor.AsPromise` covers the other direction. Awaiting a `Task` is fine.
- **Monaco's `resolveCompletionItem` takes `(item, token)`**, not `(model, position, item, token)` —
  the model and position from the original request are not repeated. Typing the provider is what
  surfaced that; the four-parameter version had been silently receiving the item as its `model`. The
  `OnResolveCompletion` overload that hands over a `CodeContext` reads them off the editor at resolve time.
- **`getOption` is heterogeneous**, and one declaration can only claim one value type, so the string
  options go through `getOptions().get(id)` (`EditorSurface.GetOption`, typed `object`) rather than a
  second `[Name("getOption")]`. `GoToDefinitionOnClickOnly` reads `multiCursorModifier` that way.
- **Go-to-definition is a hover gesture too.** Monaco's `gotodefinitionatposition` contribution resolves
  the definition on every mouse move while the modifier is held, to draw the link underline and the
  source preview — a request per pixel for a server-backed provider. `EditorSurface.DisposeContribution`
  turns a contribution off by id, and `GoToDefinitionOnClickOnly` uses it, then answers the click itself
  through `trigger("editor.action.revealDefinition")`. The mouse event's buttons and modifiers live on
  `IEditorMouseEvent.event` (`@event` in C#), which Monaco reads into `leftButton`/`ctrlKey`/... rather
  than passing `button` through.

### Declare Monaco, not the platform

`src/Interop/` is for **Monaco**. Anything that is part of the browser or of .NET is already declared —
`Transpose.Core` binds the DOM (`dom.*`) and the ES5/ES6 globals (`es5.*`), and `Transpose.BCL` is the
BCL — so a second declaration of one is duplicated surface that drifts out of step with the real thing
and, worse, shadows it: a `public class Uint32Array` in this namespace hides `es5.Uint32Array` from
every consumer that has both in scope. Before declaring a global, grep `Transpose.Core` for it.

What that rules out, each of which was in here once:

- `[Name("JSON")]` for `parse`/`stringify` → **`es5.JSON`**.
- `Uint32Array` for the semantic-tokens payload → **`es5.Uint32Array`**, built from a C# array through
  `es5.ArrayLike<uint>.From(...)`, which is `[Template("{0}")]` and so emits the array itself. The
  overload set on the constructor is wide enough that a bare `uint[]` is ambiguous — name the
  conversion.
- Hand-formatting a hex byte → **`ToString("x2")`**. The BCL's integer formatter pads as well as
  converting, and it is a real `System.Int32.format` call in the emit.
- Bridging an `IPromise` to a `Task` through a `TaskCompletionSource` → **`Task.FromPromise`**, the
  mirror of `PromiseExtensions.ToPromise`. Pass a `Func<object, T>` to pick the resolved value out; a
  rejection faults the task. (This does *not* make `await` on an `IPromise` safe — see above.) A
  `TaskCompletionSource` is still right where it does more than adapt, which is why the hover provider
  keeps one: it races the provider's answer against Monaco's cancellation.

Two of the platform used to be genuinely missing from `Transpose.Core` — `document.getAnimations()`
and the effect's `target` — and `Interop/DomAnimations.cs` declared them here as a result. Both gaps
were filled upstream (`Document.getAnimations`, `Element.getAnimations`, `dom.KeyframeEffect`), so
that file is **deleted**: everything the animation wait needs (`dom.Animation`,
`dom.AnimationEffectReadOnly`, `dom.ComputedTimingProperties` and its `endTime` included) now comes
from `Transpose.Core`. Nothing platform-level is declared in `src/Interop/` any more — keep it that
way.

### Extending the typed interop

Two rules fall out of `[External]` types having **no emitted metadata**, both learned by crashing into
them:

- **`as` and `is` do not work on an `[External]` interface.** They compile to a runtime type test, which
  reads `constructor` off metadata that was never emitted, so it throws rather than answering false.
  `Instance as IStandaloneCodeEditor` took out every editor's `AfterCreate` with
  `Cannot read properties of undefined (reading 'constructor')`. Use a direct cast, which emits nothing.
- **A BCL generic over one cannot be constructed.** `List<IJsDisposable>` fails the same way, inside
  `genericName`. `DisposableBag` holds `List<Action>` of release closures instead.

Beyond that: two declarations cannot share a `[Name]` (one of them is emitted with a `$1` suffix and
stops matching Monaco). **Which one gets the suffix is the compiler's choice, and it can change with a
compiler update**: `onDidChangeModelContent` was once declared both plain and, as
`onDidChangeModelContentDetailed`, with `[Name("onDidChangeModelContent")]`. It worked while the suffix
sat on the copy nothing called, then a newer `tps` moved it onto the copy `PersistHistory` uses and every
editor with a history threw `onDidChangeModelContent$1 is not a function` during setup. It is declared
once now, with the typed event, and a caller that does not want the event ignores it. That is why `getOption` is wrapped once as `getNumberOption` and
`setSelection` takes `object` rather than having a range and a selection overload. And a C# array still
needs `Script.ToArray` before it crosses to a worker — Transpose stamps a `$type` **function** onto
typed arrays, and `postMessage` refuses the whole value with a `DataCloneError` that quotes a function
body and names nothing useful. `MonacoEditor.ToPlainObject` is the deep copy for a whole object graph,
which anonymous types need too — it is `Script.ToPlainObjectCopy` (`Transpose.toPlainCopy`, BCL
26.9.4791 and later), which replaced the `JSON.parse(JSON.stringify(...))` round trip an earlier
version did here: it keeps a `Date` a `Date`, passes typed arrays and `ArrayBuffer`s through, keeps
`NaN`, and copies a shared reference or a cycle with the same shape rather than throwing.

## Other Transpose gotchas

- **A void `Script.Write` in an expression-bodied lambda emits `return <js>`**, which is a syntax
  error. Nothing in the package does this any more, but the rule still holds for any `Script.*` call
  added later: use a block body.
- **Don't touch `monaco.*` before it has loaded.** `SetLanguage(LanguageDefinition)` is called while
  building components in `Main`, long before mount, so `RegisterLanguage` queues definitions and
  applies them once Monaco is ready. Any new global Monaco call needs the same treatment. `IsLoaded`
  reads `window.monaco` rather than a bare `monaco` for the same reason — an undeclared global throws
  a `ReferenceError`, while a missing property is just `undefined`.
- **Enums crossing into JS need `[Enum(Emit.Value)]`**, or Transpose emits the member name.
- **`ReadOnlyArray<T>` is the underlying array at runtime** (its `op_Implicit` is `return data`), so it
  crosses into Monaco with no copy — and it has an implicit conversion from `T[]`.
- **Resolve URLs with the browser**, not by string concatenation: `new URL(path, document.baseURI)`.
  Hand-assembling from `window.location.pathname` yields `/index.html/assets/...` when the app is
  served as a file rather than a directory.
- Verify emitted JS with `node --check bin/.../tps/Tesserae.Monaco.js` — a Transpose emit bug shows up
  there long before it shows up as a confusing runtime error. Reading the emitted JS for a changed
  method is worth the minute it takes: every rule above came out of doing that.
- **The `Transpose.Compiler` tool and the `Transpose.BCL` package have to be updated together.** The
  compiler emits calls into the `tps.js` runtime that `Transpose.BCL` ships, and a newer compiler can
  emit a call the pinned runtime does not have. Updating only the tool left the sample rendering a
  blank page: the compiler emitted `Transpose.anon(...)` for `CustomLanguageSample`'s anonymous
  Monarch objects, 26.7's runtime had no `anon`, and `Main` threw before appending anything to the
  body. `node --check` passes in that state — the JS is syntactically fine, the callee just does not
  exist — so the only symptom is an empty page plus one console error. Bump both, and note the two
  version lines move independently (BCL 26.8.x alongside Core 26.7.x is normal). **`Transpose.Core`
  drags the compiler with it too**: it carries the version of the Transpose that built it, so raising
  the `Transpose.Core` pin to 26.8.4176 failed the build outright with `TPS0008 ... references
  assemblies built by a newer Transpose`, naming the minimum compiler (26.8.4157). That one is a clean
  build error rather than a blank page, so it costs nothing to discover — but the fix is a tool update,
  not a package one.
- **The Web Animations DOM comes from `Transpose.Core.dom`** — `document.getAnimations()`, `Animation`,
  `KeyframeEffect`, `ComputedTimingProperties`. It was hand-declared here (`src/Interop/DomAnimations.cs`)
  until Core caught up; the declarations are gone and `HasAnimatingAncestor` uses the real ones. Two
  shapes to know when reading that code: `Animation.effect` is typed as `AnimationEffectReadOnly`, which
  has the timing but **no `target`** — the target lives on `KeyframeEffect`, which is what a CSS
  animation, a transition and a WAAPI animation all actually have, so a direct cast (never `as`) is how
  you reach it. And `playState` is a `LiteralType<string>`, whose `==`/`!=` against a plain string emit
  `===`/`!==` rather than a call. The emitted JS is byte-for-byte what the hand-rolled declarations
  produced, cast included.

## Building on the docs' own claims

Two things in the checklist below are easy to misread, both confirmed by measurement:

- **"Format Document" is not Shift+Alt+F everywhere.** Monaco takes VS Code's per-platform bindings:
  Shift+Alt+F on Windows, Shift+Option+F on macOS, **Ctrl+Shift+I on Linux**. Verification happens on
  Linux here, so Shift+Alt+F does nothing and looks exactly like a broken `OnFormat` — the keydown
  arrives with the right `key`/`code`/`keyCode` at a focused editor and no action runs. Confirm with
  the keybinding service (`editor._standaloneKeybindingService.getKeybindings()`) before suspecting
  the provider; `editor.getAction('editor.action.formatDocument').run()` exercises the same path
  without any keyboard involved. Ctrl+K Ctrl+F for format-selection is the same on all platforms.
- **Every editor owns its own suggest widget inside the shared overflow host.** So
  `document.querySelector('.suggest-widget')` returns whichever editor's widget comes first in the
  DOM, usually a hidden one with no rows. Any check for "the suggest list is open" has to scan
  `querySelectorAll` for the visible one, or it reports a working popup as broken.

## Monaco behaviour worth preserving

These were learned the hard way in Mosaik; don't simplify them away.

- **Providers are global per language, so each callback gates on its own model**
  (`if (editor.getModel() != model) return null;`) and every registration is disposed in
  `BeforeDispose`. Without the gate, two `csharp` editors answer each other's completions; without the
  disposal, each mount leaks a provider bound to a dead model.
- **`addCommand`'s keybinding is global; `addAction`'s is not.** Monaco scopes an action's keybinding
  to the editor that added it (`ContextKeyExpr.equals('editorId', this.getId())`, in
  `standaloneCodeEditor.js`) and gives `addCommand` no precondition at all — while the dynamic
  keybindings themselves live on one `StandaloneKeybindingService` shared by every editor on the page,
  whose resolver answers a chord with the **last** rule registered for it. So a second editor binding
  the same chord silently takes the first's binding over. Measured on the Multiple Editors page: two
  editors each binding Ctrl+S and Ctrl+Alt+K, and both chords ran the *second* editor's handler
  whichever editor had the focus — and in `MultiEditor`, where every open tab keeps its editor mounted,
  Ctrl+S with `people.cs` in front saved `documents.cs`, the tab opened last. `EditorSurface.AddCommand`
  therefore ANDs `editorId == '<this editor>'` into the `when` expression (the caller's own `context`
  is parenthesised beside it). **That is a focus test, not an identity one**: the resolver evaluates a
  rule's `when` against the context of the *focused element*, and `editorId` lives on each editor's own
  scoped context key service, so the id only names the subtree the focus has to be in. Measured across
  the whole matrix: the focused editor's handler runs; an editor with no binding of its own does
  nothing rather than borrowing another's; a press with the focus on a page button or on `body` reaches
  the page and the browser as if nothing were bound (Monaco's keydown listeners are per editor
  container, so that was already true before); and a Ctrl+S with the focus in an editor's **find
  widget** still reaches that editor's handler, although `hasTextFocus()` is false for every editor on
  the page — which is why the gate is `editorId` and not the narrower `editorTextFocus`. A host that
  wants a page-wide shortcut wants its own `keydown` listener, which is what `MultiEditor` already has
  for the focus-in-a-form case. Two things fall out:
  `IStandaloneCodeEditor.getId()` is declared for it, and the rule cannot be *removed* on teardown —
  `addCommand` hands back a command id rather than the disposable Monaco builds — so it is left
  unreachable instead, gated on an editor id that no longer exists (a remount gets a new one), with a
  `released` flag from the `DisposableBag` covering the handler's captures.
- **Suggest/hover popups need the shared body-mounted overflow host** (`fixedOverflowWidgets` +
  `overflowWidgetsDomNode`), or they are clipped by any `overflow: hidden` ancestor — a modal, a panel,
  a split view. The sample's **Modal** page exists to catch regressions here.
- **The hover provider honours Monaco's cancellation token.** Monaco cancels a hover as soon as the
  pointer moves; resolving late flashes a stale tooltip over the wrong symbol.
- **Code actions and code lenses hand Monaco's cancellation to the host as a `CancellationToken`.**
  Monaco asks for code actions about 250ms after every caret move, and for lenses after every pause in
  typing, cancelling the request before each time. A host that answers from a server needs that
  cancellation to reach its fetch, or every request the user has already moved past is still computed
  in full. `CodeActionContext.CancellationToken` and the `OnCodeLenses((text, token) => ...)` overload
  carry it, through `MonacoCancellation` (Monaco's token bridged onto a `CancellationTokenSource`, not
  disposed so a token the host linked never turns into an `ObjectDisposedException`). An
  `OperationCanceledException` out of the handler after cancellation answers an empty list, because
  Monaco logs any other rejected provider promise as an error. Measured on the Code Actions page, whose
  handler waits 300ms on the token: caret moves 270ms apart between the two TODOs gave 1 answered and 5
  cancelled, with a clean console. 400ms apart gave 6 answered: Monaco only cancels when its *next*
  request fires, so a handler faster than the debounce never sees one.
- **A completion provider with no `triggerCharacters` auto-triggers on word characters only.** So a
  member list registered without `"."` appears one letter *after* the dot rather than at it, which
  reads as a language service that does not know about members rather than as a missing setting.
  `OnCompletion(handler, triggerCharacters: new[] { "." })` on `CodeEditor`/`DiffViewer` is where they
  go; Monaco still calls the provider for word characters as well, so a trigger character widens when
  the list opens rather than narrowing it.
- **Monaco 0.56 requires `insertText` and `range` on a completion item.** 0.52 tolerated their absence;
  0.56 throws from inside the suggest widget (`Cannot read properties of undefined (reading
  'replaceAll')`, then `'replace'` on accept). `OnCompletion` fills both in when unset.
- **An inline-completions provider must declare `disposeInlineCompletions`.** It was
  `freeInlineCompletions` in earlier versions; 0.56 renamed it and calls it **unguarded** —
  `this.provider.disposeInlineCompletions(...)`, with the list and a reason — as soon as a suggestion
  list stops being referenced. A provider without it throws `disposeInlineCompletions is not a function`
  once ghost text has been shown, which is *after* the feature has visibly worked, so it does not look
  like a registration problem. The other three (`handleItemDidShow`, `handlePartialAccept`,
  `handleRejection`) are called defensively and can stay absent. Whenever the `monaco-editor` pin moves,
  grep the bundle for the member names it calls on a provider rather than trusting the declaration.
- **A diff editor ignores a dimensionless `layout()`.** With `automaticLayout` off — which is how every
  component here is created, since `MonacoComponent` drives layout from a `ResizeObserver` — Monaco's
  diff widget measures the element it was told to observe, and that element is the widget's *own root*
  rather than the container it was created in. Monaco writes that root's height itself
  (`root.style.height = fullHeight + 'px'`), so `layout()` with no argument re-reads the value Monaco
  last wrote and nothing moves. Measured: a container going 720px → 674px left the diff at 720px
  through both an explicit `layout()` and a window resize, i.e. a diff editor never resized at all.
  `DiffViewer.Layout()` therefore overrides the base and passes
  `layout(new EditorDimension { width = …clientWidth, height = …clientHeight })`. A code editor
  observes its container and does not have the problem, so the base class's dimensionless call stays
  right for the other two — and `IEditor.layout` takes the dimension as an *optional* argument rather
  than being declared twice, because two declarations emitting one JavaScript name get a `$1` suffix on
  the second.
- **A percentage height inside a flex column resolves against the container, not the leftover space.**
  Monaco's container carries `height: 100%`, so a diff placed directly as a flex item beside other rows
  asks for the whole column and overflows it by exactly the height of its siblings. `EditorHistoryView`
  puts it in a growing wrapper for that reason, and gives the wrapper `MinHeight(0)` — a flex item's
  automatic minimum size is its content's, and Monaco's scroll layer is 16.7 million pixels tall.
- **Go to Definition is a hover gesture too, and that is a trap for a provider with side effects.**
  While the trigger modifier is held, Monaco's `editor.contrib.gotodefinitionatposition` contribution
  asks the definition provider on *every mouse move*, to underline the word as a link and preview its
  source inline. A provider that costs a round-trip, or that answers by opening something, therefore
  runs while the user is merely passing over the code. `CodeEditor.NavigateOnClickOnly()` disposes that
  contribution and answers the click itself, through the same `editor.action.revealDefinition` command
  F12 and the context menu use. Two things it depends on: the go-to-definition modifier is the
  *complement* of `multiCursorModifier` (multi-cursor on alt, Monaco's default, leaves ctrl/cmd for
  navigation — getting that backwards makes the click do nothing, which reads as a dead provider), and
  `getContribution` still returns the instance after it is disposed, so a check for "is it gone" reports
  the wrong thing. Verified by asserting on the provider's own side effect: a modifier-hover does not
  produce it, a modifier-click does, a plain click does not, and F12 still jumps.
- **Entering the hover tooltip is a `mouseleave` here, and Monaco hides on it.** Every editor renders
  its popups into the shared overflow host, so the hover widget is not a descendant of the editor's
  DOM and moving the pointer onto it fires `mouseleave` on the editor. Monaco's hover controller keeps
  the hover through a leave only if the pointer is inside the widget's rectangle **inset by 3px** (room
  left for the resize sashes) - and a pointer coming from the word crosses that band first, so at any
  speed short of a flick the first event inside the tooltip dismissed it. Measured: gone at the first
  pixel inside the bottom edge, every time. In Monaco's own layout the widget is part of the editor, so
  the same motion is a mouse *move* and gets the `hidingDelay` grace period. `HoverEntryGuard` restores
  that grace: a **capture-phase** `mouseleave` listener on the editor container (capture on an ancestor
  runs before Monaco's own listener on the view node) sets the controller's public
  `shouldKeepOpenOnEditorMouseMoveOrLeave` when the pointer is entering the hover widget, cancels the
  grace-period scheduler that leave would otherwise have cancelled (armed by the last move, it fires
  300ms later against a stale position and can hide the hover the pointer is now over), and clears the
  flag when the pointer leaves the widget again. Installed for every surface - `BindSurface` and both
  diff sides. Verified in the gallery, Debug and Release, moving the pointer 1px at a time from `Greet`
  into its tooltip: it survives the entry and the settle, still hides on leaving towards plain text,
  and stays when the pointer returns to the word. **This is not a misuse of Monaco, and upstream has
  fixed it once already**: `overflowWidgetsDomNode` is a documented option VS Code's own notebook cells
  use, the bug was reported as monaco-editor#2156 (2020), and vscode#142160 (March 2022, Monaco 0.34)
  fixed it by keeping the hover when the leave event's `relatedTarget` is inside the widget - the same
  test the guard makes. The resizable-hover rewrite later replaced that with the inset rectangle check
  and nobody re-ran the 2020 case. Present through 0.57.0. **0.58.0 brings the `relatedTarget` test
  back** (`_onEditorMouseLeave` returns early when it is inside `_contentWidget`), so the guard should now
  be a no-op; it was left in for this bump, which verified the behaviour with it (the pointer entering the
  tooltip keeps it) rather than without it. Removing it is a separate change that has to re-run the
  1px-at-a-time walk from `Greet` into its tooltip with the guard gone. Re-check `_onEditorMouseLeave` in
  `contentHoverController.js` on each pin bump.
- **Closing a diff editor broke every suggest list on the page, so the bundle pins the hover-delegate
  factory.** `setHoverDelegateFactory` is a page-wide global, and every `StandaloneCodeEditor`
  constructor sets it to a factory bound to *its own* instantiation service. A diff editor builds its
  two inner editors with a child service that it disposes along with itself, so after a diff closes the
  factory throws `InstantiationService has been disposed`, and the suggest widget (and anything else
  that asks for a hover delegate) fails until a reload. Measured on History Persistence: open the
  history modal, close it, trigger completion in the editor underneath. Unfixed, that throws and opens
  no list. Fixed, the list opens and the hover shows, the same as a control run that never opened the
  diff. This used to be fixed host-side in Mosaik (`MonacoHoverDelegates.EnsureStable()`). It lives in
  `build/bundle-monaco.mjs` now: after each `onCodeEditorAdd` a microtask re-points the factory at the
  root instantiation service. It has to be a microtask, because the event fires inside the base
  constructor, before the subclass's own `setHoverDelegateFactory` call. And `withServices` is used
  because it waits for the first editor rather than initialising the services itself. Still needed in
  0.58.0. On a pin bump, check `standaloneCodeEditor.js` for the `setHoverDelegateFactory` call.
  The Lifecycle page's test guards it (see "The lifecycle test" below).
- **A diff editor's two models are ours to dispose.** Monaco does not dispose models handed to
  `setModel`, so `DiffViewer` disposes them itself — the inline versions in Mosaik leak one pair per
  render.

## Hover documentation is markdown, and the tooltip is themed

Two things a host wants from a hover — rich documentation and a tooltip that matches the app — and
Monaco has a first-class answer to both. Neither involves the rendered DOM.

**The content is markdown, rendered by Monaco's own renderer.** A fenced code block is coloured by the
editor's tokenizer for its language (a `csharp` signature comes out looking like the code below it),
`---` is a separator, and `$(book)` is a codicon when `supportThemeIcons` is set. A clickable action is a
**command link**: `MonacoEditor.CommandLink(id, argument)` builds `command:<id>?<json>` and Monaco's
opener runs the command registered through `MonacoEditor.RegisterCommand(id, handler)`, spreading the
decoded JSON over the handler's arguments — the same path a code lens and F12 take, and how VS Code's own
"Go to type" links work. Only a `MarkdownString` marked `isTrusted` gets its command links; an untrusted
one has them stripped to their text, so the string overload of `OnHover` trusts (it is the host's own
text) and the `MarkdownString` overload lets a host decide. Monaco does **not** hide the hover when a
link in it is clicked — measured, with the controller's hide method stubbed out — so a command that opens
something calls `MonacoEditor.HideHovers()` first, which goes through the hover controller's public
`hideContentHover()`, the method Escape runs.

**The colours are theme colours.** Monaco reads every colour of its widgets from the theme and publishes
them as `--vscode-*` variables on `.monaco-editor` (which is why the overflow host carries that class).
`TesseraeThemeColors()` derives the set from the Tesserae theme — popups on `Theme.Default.Background`
with its border and foreground, links in `--tss-link-color`, code blocks on the editor's own background
— and every theme the package defines starts from it, `ThemeColors` and `DefineTheme`'s `colors`
applied on top. `--tss-link-color` rather than `Theme.Primary.Background` because the primary is a dark
blue on the dark theme and unreadable on its surfaces; Tesserae's link colour is adjusted for exactly
that, and is not exposed on `Theme`, so the variable is named here.

**What this replaced, and why it is not coming back.** Mosaik — and this package, until it was fixed —
sent documentation as HTML-escaped HTML behind a `!!HTML` marker with `supportHtml` set, let Monaco
render it as text, watched the popup with a `MutationObserver`, wrote the unescaped string into
`.rendered-markdown` with `innerHTML`, re-measured the widget through the private
`_contentWidget._contentHoverWidget.onContentsChanged()` (renamed in 0.56, which broke it), and cleared
the inline styles it left behind with a second observer because Monaco reuses the same hover node. The
recorded reason was "Monaco escapes HTML in documentation", which is only true with `supportHtml` off.
Two facts about Monaco's sanitiser decide the design, both read out of the 0.56 bundle:

- `supportHtml` keeps the structural tags (`div`, `span`, `code`, `pre`, `a`, tables, headings) but its
  attribute allowlist is `href`, `title`, `data-href`, `data-code`, sizing and media attributes, and
  `style` on a `span` **for `color`/`background-color` only**. **`class` is not in it** (0.52 still
  allowed it), nor is any other `data-*` — so HTML cannot be styled from a stylesheet, and a
  `data-full-type` link attribute is stripped. And a bare `<T>` in prose is an unknown tag and vanishes.
- An `<a href="command:…">` survives only when the string is trusted, and is rewritten to `data-href`
  for the renderer's own click handler — the same handler a markdown link gets.

So there is nothing HTML buys here that markdown does not, and it costs the sanitiser's second line of
defence (the injection path trusted the server's encoding alone) and every private-API hack above. The
**Hover Documentation** page is the working reference, verified in Chromium: the signature block carries
eight coloured tokens, the `hr`, the bold, the codicon and the `command:` link are all in the rendered
hover, the hover background follows the sun/moon toggle (`#ffffff` → `#0e0f18`, read off
`--vscode-editorHoverWidget-background`), the link opens a modal, and the suggest details pane renders the
same markdown with the same colouring.

## The sample gallery

`Tesserae.Monaco.Sample` is shaped like Tesserae's own sample gallery, and deliberately so — anyone who
has seen one can read the other. A sidebar lists the features by group; each is a page of its own with
a route (`#/view/Code%20Editor`), so a page can be linked to, opened in its own tab, or loaded straight
into a browser check.

**Adding a page is adding a class.** There is no list to keep in sync: `App.cs` finds every `ISample`
implementation by reflection and reads its `[SampleDetails]` for the group, the order inside it and the
sidebar icon. The class name is the page name and the route — `CompletionAndHoverSample` becomes
"Completion and Hover" — so name it after the feature and drop the `Sample` suffix mentally.

```csharp
[SampleDetails(Group = "Editors", Order = 4, Icon = UIcons.FileCode)]
public class MyFeatureSample : IComponent, ISample
{
    private readonly IComponent _content;

    public MyFeatureSample()
    {
        _content = SectionStack().Secondary()
           .SampleTitle(typeof(MyFeatureSample), UIcons.FileCode, "One line on what this shows")
           .FlatSection(...)   // Overview / Best Practices / Usage, as Card(...).SetTitle(...)
           .SeeAlso(typeof(CodeEditorSample));
    }

    public HTMLElement Render() => _content.Render();
}
```

Two things this depends on, both easy to break:

- **Reflection has to be emitted inline.** `tps.json` carries `"reflection": { "disabled": false,
  "target": "inline" }`. With the metadata in a separate `.meta.js` the discovery finds nothing and the
  sidebar comes up empty.
- **On a phone the sidebar is a page** (`Sidebar.AsPage`, as in Tesserae's own gallery): it and the
  feature page take turns filling the screen, and a `SidebarPageBar` above the page brings the list
  back. `ApplyLayoutMode` follows `Theme.OnMobileModeChanged`, so resizing switches it. Rows of demo
  buttons are `HStack().Wrap()`, or the last one is cut off at 390px.
- **Pages are built lazily and torn down on navigation.** `Defer` builds the page when it is opened, so
  one visit creates one page's editors rather than every page's at startup — and leaving a page unmounts
  them. That is a feature: it exercises the components' disposal on every click.

There are 44 pages in four groups: **Editors** (the components themselves, plus the diff's own API,
`Colorize`, Locked Lines, AI Variant and Phones and Tablets), **Language services** (one page per provider — completion, hover documentation, signature
help, inline completion, formatting, diagnostics, code actions, navigation, inlay hints and lenses, folding, links
and colours, semantic tokens, a custom language, deferred grammars, every language Monaco ships (All Languages, which tests itself), and Monaco's bundled workers),
**Decorations and widgets**, and **Runtime and hosting** (options, events, actions and commands,
several documents, several *editors*, themes, a modal, remount, persisted history, the multi-editor
shell and the same shell as a whole page (Multi Editor Page, shaped like Mosaik's Build view), a
document's settings, and three pages that test themselves: the lifecycle page, editors in
pivot tabs and modals, and Collaboration (Yjs)). The sidebar sorts groups
alphabetically and pages by their `Order`.

Two consequences of a page being rebuilt on every visit, both of which cost a debugging round:

- **A page that names its models cannot just create them.** Monaco throws when a URI is claimed twice,
  so the second visit to a page calling `CreateModel(..., uri)` dies. `SamplesHelper.EnsureModel(...)`
  looks the URI up with `MonacoEditor.GetModel(...)` first and resets its text — which is what the
  Several Documents and Bundled Services pages use.
- **A page with no editor on it has to start the loader itself.** It is a component mounting that calls
  `LoadAsync()`, so on the Colorize page — highlighted markup and nothing else — `WhenLoaded(...)` would
  queue a callback that nothing ever runs. It calls `MonacoEditor.LoadAsync()` for that reason.

**The package follows Tesserae's theme by itself.** Tesserae is a dependency, so once Monaco loads it
subscribes to `Theme.OnThemeChanged` and answers every `Theme.Light()`, `Dark()`, `SetCustomTheme(...)` and
`Theme.Build()...Apply()` with `DefineThemes()` then `ApplyTheme()`. A host switches Tesserae's theme and
does nothing else. A custom theme such as `Tesserae.Themes.Curiosity` (root class `tss-theme-curiosity`)
needs no special case: `TesseraeThemeColors()` reads `Theme.*` through `Color.EvalVar`, which resolves
against the body, and `SetCustomTheme` raises the event only after the stylesheet that redefines the
`--tss-*` variables is in. The sidebar's palette button and `?theme=curiosity` exercise it in the sample.
Measured in Chromium across default/Curiosity x light/dark, at load and by switching at runtime: the editor
and hover backgrounds and the link colour follow (`#f9fafb`/`#ffffff` default light, `#ecedeb`/`#f4f4f2`
Curiosity light, `#161a1f`/`#111418` Curiosity dark), diff and tokens render, console clean. Curiosity needs
Tesserae 2026.10.x, which moves `Transpose.Core`/`BCL` to 26.9.5838/5840.

`ApplyTheme()` alone would not be enough when the theme changes at runtime. The editor
background is baked into the theme *definition*, which is derived from the Tesserae colours in force
when `DefineThemes()` last ran — so applying without redefining leaves a dark editor painted light.
That is why the theme listener calls both; a host only calls them itself after something Tesserae
does not announce, like `AddTokenColors`.

The same applies to `AddTokenColors`, and it is easy to miss because it depends on which page was
opened first. Token colours are folded into the themes when those are *defined*, which happens once as
Monaco loads — so a colour registered from a page opened later never appears. `RegisterLanguage` covers
this itself for a `LanguageDefinition`'s own `TokenColors`; `AddTokenColors` leaves it to the host, and
the Semantic Tokens page calls `DefineThemes()` and `ApplyTheme()` from `WhenLoaded(...)` for it. The
symptom is a provider that runs correctly and changes nothing on screen.

## Locked lines: refusing an edit before it happens

`CodeEditor.LockLines(...)` (`src/LockedLines/LockedLines.cs`) makes lines the user cannot change or delete
while everything around them stays editable — the gallery's **Locked Lines** page locks a markdown template's
headings with `LockLines(line => line.StartsWith("#"))`. A lock is a line, not a number: it is a model
decoration with `NeverGrowsWhenTypingAtEdges`, so it moves with edits above it, and Enter at its start or end
opens a line beside it without the lock swallowing it.

**Monaco has no read-only ranges and no "will change" event**, so the guard intercepts instead of reverting.
Every user edit — typing, IME, paste, cut, drag and drop, snippets, line commands, format — reaches the model
through `ITextModel.pushEditOperations`, and both of the cursor's callers treat a null answer as "nothing
happened" (`cursor.js`: `if (!selectionsAfter) selectionsAfter = ctx.selectionsBefore`, and `if (selections)`
in `executeEdits`). So the guard sets an own `pushEditOperations` on the model *instance*, shadowing the
prototype's, answers null for a batch that would touch a locked line, and removes itself with `Script.Delete`,
which puts Monaco's back. A refused edit never happens: no flicker, and the undo stack is untouched. The
alternative — reverting in `onDidChangeModelContent` — was rejected because a revert either lands on the undo
stack (Ctrl+Z re-applies the violation) or is merged into the element the user's typing is still building
(Ctrl+Z eats the typing — the trap "Persisting history" describes). Undo/redo, `setValue` and `applyEdits` do
not go through the method, so undo replays only states that were allowed, and a host's `Text` assignment or a
collaborator's remote edit is never blocked. On a pin bump, check `_innerExecuteCommands` and `executeEdits`
in `cursor/cursor.js` still tolerate a null result.

The rule, per edit against each locked line (ranges are the pre-edit document): an edit that ends where the
line begins is allowed only if the line still begins a line afterwards (inserted text ending in `\n`, or a
deletion starting at column 1); the mirror image for an edit starting where the line ends; anything
overlapping the text is refused. **Two edge edits on one line in one batch are refused too**: that is how
Alt+Down moves a line (insert the neighbour above, delete it below), and each half alone passes. Removing an
*empty* neighbouring line (Backspace on it, Delete at the heading's end) is allowed, deliberately — the
heading's text and its place among the non-empty lines are unchanged.

Host edits through `ApplyEdits`/`ExecuteEdits` are held to the same rule unless run in
`LockedLines.RunUnguarded(...)`. `setValue` drops every model decoration, so a flush re-applies the original
numbers and predicates to the new text; a remount re-locks the lines' *current* numbers (the predicates are
not re-run, so a heading the user wrote is never locked). After every change the decorations are normalised
back over whole lines, for edits that bypassed the guard. The refusal shows Monaco's own read-only bubble
(`messageController.showMessage`) in the focused editor, text from `BlockedMessage`; `OnBlocked` reports the
line. `_editors` is a `List<object>` because a BCL generic over an `[External]` interface cannot be built.

Verified with Playwright, Debug and Release, with real keystrokes: typing in, before and after a heading,
Backspace/Delete joining a non-empty line onto it, Backspace at its start, select-all + Delete, a selection
across it, Ctrl+X, Ctrl+Shift+K, Alt+Up/Down over it, and a paste across it are refused with the text
unchanged; Enter at its start or end, typing, Ctrl+X and Alt+Down on body lines, deleting whole lines between
headings and a paste below are allowed, with the locks following (33 checks); undo after an allowed edit
works; locking/unlocking the caret's line works; a remount keeps moved locks; Lifecycle (114) and Pivots and
Modals (174) pass; console clean.

## The AI variant: `AI()`, and marks per line or per sentence

Tesserae has one visual language for "a model made this": `AI()` on `Card`, `Button`, `TextBlock`, `TextArea`, ...
(the purple-to-blue `--tss-ai-*` tokens in Tesserae's `tss.ai.css`, and `AIBadge()`). The editor joins it at two
levels, both in `src/AI/`; the gallery page is **AI Variant** (`AIVariantSample`).

- **`AI(value, strongEffect, badge, editedText)` marks the whole editor**, with the same signature and rules as
  `TextArea.AI(...)` and its internal `AIFieldBadge`: the text when the variant is switched on (or at mount), and
  after every `SetText` (an `isFlush` change), is what the model wrote; the badge says `AI` while the editor
  holds it, `editedText` (default `Edited`) once it differs, and `AI` again if it is put back. The badge is a
  Tesserae `AIBadge()` in a Monaco **overlay widget** at `TopRightCorner`, which Monaco keeps clear of the
  minimap and the scrollbar by itself. The look is a `::after` over the container: Monaco paints an opaque
  background, so a tint *under* it (what `TextArea` does) would never show; the overlay is translucent and
  `pointer-events: none`, and the badge sits above it at `z-index: 7`. `AIEditorLook.Attach` detaches first —
  a re-enable over a live editor (the strong-effect toggle) used to add a second badge that Turn off then left
  behind.
- **`InsertAI(text, marking)` / `MarkAI(range, marking)` / `MarkAILines(a, b)` mark only what the model wrote**,
  through `AIAnnotations` (`editor.AIAnnotations`). `AIMarking.Lines` is one mark per line (tint behind the line,
  the gradient bar in the `linesDecorationsClassName` strip, dashed once edited); `Sentences` splits at `.`/`!`/`?`
  followed by whitespace and at line breaks (so `3.14` and `a.b` stay whole), one inline mark per sentence;
  `Range` is one inline mark. Each mark is a model decoration (`NeverGrowsWhenTypingAtEdges`) that remembers its
  original text; after every change it is compared again and redrawn as edited, or back, only when that flips.
  A whole-line mark compares the *line*, since typing at either end of it is outside the non-growing range but
  is still an edit of that line. A mark whose range collapses (its text deleted) is dropped; a flush drops all
  (Monaco clears decorations with the old content); a remount saves the ranges and redraws them. Marks also go to
  the overview ruler and the minimap (edited ones do not), with the accent read as a concrete colour from
  `--tss-ai-accent`, because those are drawn on a canvas that cannot resolve `var(...)`. That colour is read when
  a mark is drawn, so it does not follow a later theme switch; the tint, bar and underline do.
- **This feature injects a stylesheet** (`AIStyles`, one `<style id="tssm-ai-styles">`), which the rest of the
  package does not: a decoration can only name a class, and these visuals *are* the feature. Every colour in it
  is a Tesserae `--tss-ai-*` token, so it follows light/dark and a custom theme's AI hue. `YjsCursorStyles` is
  the precedent.
- `InsertAI` goes through `pushEditOperations` between two undo stops, so it is one undo step and `LockedLines`
  can refuse it (it returns null then). Hover text (`GeneratedHover`/`EditedHover`) and the badge's words are
  English properties for a host that translates.

`SamplePage.FormatName` keeps acronyms together ("AIVariant" -> "AI Variant"; it used to give "A I Variant").

Verified with Playwright, Debug and Release, real keystrokes: the badge goes AI -> Edited on typing, back to AI
on undo and on Regenerate (`SetText`); the strong effect toggles; Turn off removes look and badge; 3 pre-marked
lines; inserting a method adds 7 line marks; editing one line, or typing at an AI line's end, edits only it; a
line typed between AI lines is not marked; marks follow edits; the hover says AI-generated; Accept removes one
mark; deleting an AI line drops its mark; 2 pre-marked sentences + 3 continued; changing one word edits only that
sentence and undo restores it; Rewrite selection marks one span; a remount keeps the marks; dark mode clean
(26-27 checks); every page walks clean; Lifecycle (114) and Pivots and Modals (174) pass.

## Editor Settings: per-person preferences on the context menu

Every `CodeEditor` carries an **Editor Settings…** entry at the foot of its context menu (group `z_settings`, so
it sorts last, after the command palette). It opens `EditorSettingsDialog`, built from Tesserae components only,
over `EditorSettings`: font size, line numbers, word wrap, minimap, whitespace, indent/bracket guides, sticky
scroll, folding, ligatures, **inlay hints** (off / only while holding Ctrl+Alt / always), hover, parameter hints,
suggest-as-you-type, inline suggestions, code lenses, tab size and spaces, format on paste, smooth scrolling and
Ctrl+wheel zoom. Save writes one JSON record to `localStorage["tesserae-monaco-editor-settings"]`
(`EditorSettingsStore`); every live editor - and every other tab, through the `storage` event - follows without
a reload. The sample page is **Editor Settings**.

- **Saved settings win over the host.** They are written into the construction options after the typed setters
  and `Options(...)`, so a person's font size beats the application's. Before anything is saved, only what the
  host passed to `SettingsDefaults(EditorSettings)` applies, **and only the fields that differ from
  `new EditorSettings()`** (that is how an application turns inlay hints off: Monaco's own default is `on`, and a
  registered inlay-hints provider shows immediately). Applying all of them would overwrite the editor's own
  configuration - Mosaik's markdown editors call `.WordWrap()`, and a full record would have turned it off.
  With neither, the options are exactly what the host configured. A live reset re-layers the package defaults,
  the editor's own setters and `Options(...)`, then the host's differences. `NoUserSettings()` removes the entry.
- **Tab size is a global Monaco option, not a model option.** `Indentation()` goes through `model.updateOptions`,
  and Monaco's `ModelService` re-applies the *global* configuration to every model whenever any configuration
  changes - re-running `detectIndentation` and replacing the tab size with whatever the text looks like it uses.
  Found by tracing `onDidChangeOptions` on a reload: the model briefly had the saved 2, then 4. So
  `EditorSettings.WriteTo` sets `tabSize`, `insertSpaces` and `detectIndentation: false` as *editor* options too.
  The price: a saved tab size reaches every model on the page, `NoUserSettings()` editors included.
- **Nested options are changed in place** (`o.hover = o.hover ?? new HoverOptions(); o.hover.enabled = ...`) so the
  hover delay, the minimap side and `showToolbar` the editor configured survive.
- **The stored record is an `[ObjectLiteral]` with nullable fields** (`EditorSettingsRecord`): a key an older
  version never wrote reads as null and keeps the default it is read over.
- All text is English, through `EditorSettingsDialog.Translate` for a host that translates.

Verified in the gallery with Playwright: the menu entry is last; the dialog opens with inline hints "Off" (the
sample's `SettingsDefaults`); changing font size, tab size, word wrap, minimap and inline hints and pressing Save
updates both editors on the page at once (`getRawOptions()`, tab size on the model, hint text in the lines) and
writes the record; a reload keeps all of it, including the tab size; the dialog reopens with the saved values;
Reset removes the key and returns every editor to the sample's defaults; the lifecycle test still passes
(114 checks) and the console stays clean.

## Phones and tablets: what Monaco does with a finger, and what `src/Touch/` adds

Monaco's touch handling is `base/browser/touch.js` (`Gesture`) plus `editor/browser/controller/pointerHandler.js`.
`Gesture` listens for touch events on the **document**, turns them into three custom events dispatched on the
editor's text layer (`.lines-content`) - `-monaco-gesturetap`, `-monaco-gesturechange` (a pan, and afterwards its
momentum) and `-monaco-gesturecontextmenu` (a 700ms hold) - and `preventDefault`s the native touch events whenever it
dispatched one. `PointerHandler` picks `PointerEventHandler` on a phone UA (`isIOS`, or Android + "Mobi"; iPadOS reports
"Macintosh" and still counts, through `maxTouchPoints`) and `TouchHandler` elsewhere that has `TouchEvent`: a tap moves
the caret (a second one within 400ms selects a word, phone handler only), a pan calls `deltaScrollNow`, a hold opens
the context menu. Touches on the **gutter** are not `Gesture` targets: they reach the page natively, and a tap there
arrives as an ordinary `onMouseDown` (line numbers select the line, chevrons fold).

What that left a phone without, measured in Chromium device emulation (iPhone 13, Pixel 7, iPad Pro 11) on the
gallery before the change:

- **Scroll trap.** A pan that hits the editor's edge goes nowhere (editor at top, swipe down 300px: page 930 -> 930),
  and an auto-height viewer swallows every vertical pan (Auto Height page: 654 -> 654).
- **No touch selection** beyond a double tap on one word, and **nothing to copy with**: Monaco draws its own
  selection, so the OS callout never appears. A hold in a viewer did nothing at all (its context menu is off).
- **Pinch did nothing** - Monaco cancels the touches, so the page does not zoom either.
- **A read-only viewer raises the soft keyboard** on a tap: the focused input is Monaco's `EditContext` div, or its
  textarea, which Monaco only marks `readonly` when `domReadOnly` is also on.
- **A 390px phone spent 62 of a 300px editor on the gutter**, long lines ran off the right, and the folding chevrons
  never showed (they appear on hover).
- **iOS zooms into Monaco's 12px textarea** on focus (any field under 16px). Not reproducible in Chromium; from the
  source (`TextAreaEditContext._doRender` sets the editor's font size inline) and WebKit's documented rule.

`TouchSupport` (one per `EditorSurface`, so every editor, viewer and both diff sides) fixes the first four by
listening in the **capture phase on the editor's DOM node**. Monaco's gesture events do not bubble, but capture still
runs on an ancestor before the target, so each one can be seen first and stopped. A pan is applied *here* with
`setScrollPosition` instead of by Monaco, which is what reveals the part the editor clamped away, and that part goes to
the nearest scrollable ancestor (`document.scrollingElement` last), along the pan's main axis only. Momentum comes for
free: `Gesture`'s inertia is more change events on the same node. A hold of 450ms (shorter than Monaco's 700ms) starts
a selection - word under the finger, whole lines on the gutter - and from then until the next touchstart every gesture
event is stopped: the drag must not pan, and the hold must not also open the context menu. The raw `touchmove` listener
is non-passive only to `preventDefault` a selection drag or a pinch that began on the gutter, which Monaco would leave
to the page; Monaco already registers a non-passive one on the document, so it costs nothing new. A pen is left alone
(Monaco selects with one).

`TouchActionBar` is a Monaco content widget (so it lives in the shared overflow host and scrolls with the text) built
from Tesserae buttons. It takes no focus (`pointerdown`/`mousedown` are cancelled) so the soft keyboard of an editor
being typed into stays up, and it watches the document for a `pointerdown` elsewhere only while it is shown.
Copy/Paste go through `navigator.clipboard` (secure context). `TouchStyles` is the one stylesheet (the bar, the line
highlight, and the iOS textarea rule under `@supports (-webkit-touch-callout: none)`, which only iOS WebKit matches).

`Responsive` (on by default) is the layout half. It only switches when the editor is narrower than the breakpoint
**and** the device is coarse-pointer or the window itself is that narrow, so an editor in a desktop side panel keeps
the desktop layout - that, and writing Monaco's own defaults in the wide case, is what keeps desktop unchanged
(Code Viewer and Code Editor at 1366px, light and dark, before and after: 16 stray pixels differ outside the sidebar,
none in an editor). It re-decides on every `Layout()` (the `ResizeObserver`), and a typed setter for any key it writes wins:
the patch re-applies the host's setters for those keys only, so a pinch-zoomed font size survives a rotation.

Things that look like bugs and are not:

- **Monaco's `iPadShowKeyboard` widget** (a keyboard glyph, bottom right) appears in any editable editor on an iOS UA.
  It is Monaco's, it is left alone, and it covers a few characters on a phone.
- **`NotAllowedError: Failed to execute 'write' on 'Clipboard'` and an uncaught `Canceled`** on every click under an
  iOS UA in Chromium: Monaco's `BrowserClipboardService` installs its Safari workaround (a pending `clipboard.write`
  per click) from the UA. Real Safari accepts it; Chromium without the permission refuses. Emulation noise - grant
  `clipboard-read`/`clipboard-write` in the context.
- **The Lifecycle test fails "hover in alpha" (3 checks) under Pixel 7 emulation**, on `main` as well: pre-existing.
- **Monaco's context menu renders into a shadow root** (`useShadowDOM`, except on iOS), so
  `document.querySelector('.monaco-menu')` does not find an open one.

Driving it from Playwright: `newContext({ ...devices['Pixel 7'] })` and CDP `Input.dispatchTouchEvent` (touchStart /
touchMove / touchEnd, two `touchPoints` for a pinch); hold 600ms for a selection. `page.touchscreen.tap` cannot hold.
What emulation cannot show: the soft keyboard, the iOS focus zoom, IME on a real keyboard, Safari's clipboard prompts,
momentum feel. The **Phones and Tablets** page is the demo.

## Several surfaces on one page

The **Multiple Editors** page is the scope test: two `csharp` `CodeEditor`s, a read-only `CodeViewer`
and a `DiffViewer` (also `csharp`, modified side editable), all visible at once, each wired to its own
completion, hover, validator and keybindings, with a log naming whichever one answered. Everything
`monaco.editor.getEditors()` reports there is real — five editors for four components, since a diff is
two — which is what makes crosstalk visible rather than theoretical.

What is per component: every provider (gated on its own model by `ProviderHost.OwnsModel`), markers
(they belong to the model), decorations, widgets, view zones, actions, options, the undo stack — and,
since the fix above, keybindings from `AddCommand` and `OnSave`. What stays global, on purpose: the
themes, `RegisterLanguage`, `RegisterCommand` (one id, one handler — a second registration replaces the
first, so a hover command link that opens something needs either an id per editor or the editor's name
as its argument), and the overflow host.

Measured in the gallery with Playwright, Debug and Release: Ctrl+Space in alpha offers
`alphaOne`/`alphaTwo` and in beta `betaOne`/`betaTwo`, neither offers the other's, the diff's modified
side offers `diffOne`/`diffTwo`, and the viewer offers nothing (read-only, so Monaco builds no suggest
widget at all); hover answers in each editor for its own words and says nothing in the viewer;
`getModelMarkers` puts the `TODO` warning on alpha's model and the `FIXME` on beta's and leaves the
other three models clean; and Ctrl+Alt+K and Ctrl+S each run the handler of the editor that has the
focus — and an editor with no binding of its own (the viewer, the diff) does nothing rather than
borrowing another's, while a press with the focus on a page button or on `body` reaches the browser.
Also that `MultiEditor`'s Ctrl+S saves the tab in front rather than the tab opened last, and
that leaving the page and coming back leaves the keybindings following the focus.

## Verifying changes

`dotnet build` proves it compiles, not that it works. Monaco failures are almost all runtime, so drive
the sample in a browser (Chromium is preinstalled at `/opt/pw-browsers/`, and
`PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD=1` is set — do not run `playwright install`):

```bash
dotnet build Tesserae.Monaco.Sample/Tesserae.Monaco.Sample.csproj
python3 -m http.server 5002 --directory Tesserae.Monaco.Sample/bin/Debug/netstandard2.0/tps
```

The gallery gives every feature its own page and its own route, so a check goes straight to what it is
measuring: `#/view/Code%20Editor`, `#/view/Completion%20and%20Hover`, `#/view/Diagnostics`, and so on —
the route is the sidebar label with spaces percent-encoded. Loading a page directly is also the cheapest
way to isolate a failure, since only that page's editors exist.

Then check, with the console clean throughout: an editor renders and highlights (Code Editor);
completion opens and **inserts** on accept, and hover shows documentation on a real mouse hover
(Completion and Hover); the Format Document keybinding applies the formatter — **Ctrl+Shift+I** on
Linux, see above — (Formatting); a TODO squiggles about a second after typing stops (Diagnostics); the
diff shows both panes (Diff Viewer); the custom `greet` language colours its keywords (Custom
Language); and the suggest popup is not clipped inside the modal (Modal).

The provider pages each have one thing that either happens or does not, which makes them cheap to check
in a loop: the parameter-hints widget shows the signature (Signature Help), ghost text is offered
(Inline Completion), the lightbulb offers the fix and accepting it deletes the line (Code Actions), Go
to Definition jumps and the outline lists both symbols (Navigation), the `: color` hints and the two
lenses render (Inlay Hints and Lenses), Fold all collapses a region the tokenizer knows nothing about
(Folding), two colour swatches appear (Links and Colours), `MAX_ITEMS` comes out bold blue (Semantic
Tokens), five decorations land and follow the text (Decorations), the badge, the corner label and the
view zone are all on screen (Widgets), the custom action wraps the selection (Actions and Commands),
switching documents switches the language (Several Documents), and detaching then re-attaching keeps
the text (Remount).

Two of those double as worker checks, which nothing else covers: the diff's decorations come from the
editor worker, and the `json` editor produces a marker once its content is invalid. **The sample's own
JSON is valid**, so an empty marker list there is the correct result rather than a broken worker — the
Diagnostics page has a "Break the JSON" button for exactly this, and then a marker owned by `json`
should arrive. Bundled Services covers the same ground from the other side, with a document that is
invalid to begin with: markers owned by `json` (against a schema) and by `typescript` (against a `.d.ts`
handed to the worker) should both be there without touching anything. Its schema is scoped by
`fileMatch` to that page's own model URI on purpose — `"*"` would validate every JSON document in the
app, and the Diagnostics page's valid JSON would start reporting errors.

Navigating between pages is itself a check the old single-page sample could not make: every page is
built when it is opened and disposed when it is left, so a leak or a bad teardown shows up as a console
error while walking the sidebar. That is how the diff editor's `TextModel got disposed before
DiffEditorWidget model got reset` was found.

Note Playwright's Chromium refuses some ports (5060 is "unsafe"); 5000-5002 are fine.

Habits that each save a wasted round of debugging when driving these pages with Playwright:

- **Open the page you are measuring, then take `getEditors()[0]`.** One page holds one or two editors,
  so there is no ambiguity left to resolve — the trap this replaced was picking an editor out of nine on
  a single page by its content and finding a different section that seeded the same text. Where a page
  has two (Code Viewer, Auto Height, Diagnostics, Bundled Services, Editor Options) they are in DOM
  order, and the diff editor still reports its two inner editors. Note the count is only stable once the
  page you left has been torn down: sampling `getEditors().length` immediately after a navigation can
  still see the previous page's.
- **A popup's `offsetParent` is null, so it is not a visibility test.** Suggest, hover and
  parameter-hints widgets render into the shared body-mounted overflow host, which is `position:
  absolute; width: 0; height: 0` — so `offsetParent` is null even while the widget is on screen and
  populated. Filter on a non-zero `getBoundingClientRect()` instead. This cost a round of "signature
  help is broken" when the widget was in fact showing the right content.
- **Injected text renders its spaces as `\u00a0`.** Inlay hints and ghost text are injected text, so
  they appear in `.view-line` textContent rather than under a class of their own — and a match on
  `': number'` or `'value * 2'` fails against the non-breaking spaces Monaco actually wrote, while
  printing identically in a terminal. Normalise `\u00a0` before comparing. Ghost text is also split
  across several spans, so join them first. Both of these read as a dead provider.
- **Inlay hints and code lenses only render for an editor that is actually in view**, and hints often
  need a focus before Monaco asks the provider. Scroll the editor in and focus it before asserting, or a
  working provider reads as a dead one. Only the lines *in view* carry hints, too: the second half of the
  Inlay Hints document needs a `revealLine` before its `: number` hints exist at all.
- **Click a code lens with a real mouse, and before anything has scrolled.** The lens anchor sits inside
  the editor, so once the page has been scrolled the card furniture above it intercepts the click, and
  Playwright retries until it times out.
- **Inline completions are requested when the *user* types.** An edit applied from code is not that, so
  ghost text never appears for one unless the request is made explicitly, by triggering
  `editor.action.inlineSuggest.trigger` — which is what the Inline Completion page's button does after
  its edit.
- **Read the page only after the thing you are measuring has settled.** The diff's decorations arrive
  from the diff worker and the `greet` tokens after `RegisterLanguage` flushes; sampling immediately
  after load reports zero of either and looks like a real regression. Poll instead of sleeping once.

### Every language Monaco ships (in the gallery)

The **All Languages** page lists every language in Monaco's `src/languages/definitions` - 81 folders in 0.58.0,
registering 89 ids (`cpp` registers `c` and `cpp`, `systemverilog` also `verilog`, `freemarker2` seven syntax
variants, and `coffee`/`protobuf`/`solidity`/`sophia` register as `coffeescript`/`proto`/`sol`/`aes`), plus JSON from
Monaco's JSON language service. `LanguageCatalog.cs` holds one snippet per id. Its test (182 checks, a few seconds)
checks each id is registered, fails a language Monaco registers that the catalog does not list (ids from
`RegisterLanguage` excluded, through `MonacoEditor.IsCustomLanguage`), and that each snippet tokenizes into at least two
token types through `MonacoEditor.TokenizeAsync` - which waits for the grammar, since Monaco's own `tokenize` does not.
**So on a pin bump, a new upstream language shows up as a failing check here; add its snippet to the catalog.**

What it found: **JSON is not a Monarch grammar.** Its tokenizer is set by `jsonMode.setupMode`, which
`languages/features/json/register.js` imports from `onLanguage("json")` - i.e. once a JSON *model* exists - and
`colorize` / `tokenize` never encounter a language, they only resolve a registered tokenizer factory. So colorizing JSON
on a page that has not shown a JSON document gives plain text (the gallery's own JSON card does, on a first visit).
Monaco publishes no event for "this language's tokenizer is ready", so the package documents it rather than reaching into
`TokenizationRegistry`; the test creates a model per language first, as an editor would, and polls JSON's tokens until
the mode's import resolves.

Upstream `main` was one language ahead of 0.58.0 when this page was written: `diff` (unified diffs and `git format-patch`
mails, added 2026-11-30, not in any published build yet). It is deliberately not vendored - it arrives with the pin
bump that carries it, and the test flags it until then. `definitions/test` upstream is the tokenizer test runner, not a
language.

### The lifecycle test (in the gallery)

The **Lifecycle** page carries its own test: **Run lifecycle test** drives the page's buttons itself, from
C# in `LifecycleSample.cs`, and writes one `ok`/`FAIL` line per check under it, with a summary
(`passed: 114 checks`, or `FAILED: n of 114 checks`). Each of its 3 rounds opens and closes every kind
of surface around a *survivor* editor that never closes: a `CodeEditor`, a `CodeViewer`, a `MultiEditor`
with two tabs, a `DiffViewer`, an editor in a modal, and the survivor's history (a diff in a modal).
After every closing it checks completion and hover in the survivor; after each round it checks that
editors, diff editors, models, editor DOM nodes and the popup host's children are back to the
baseline. An uncaught error or unhandled rejection on the page during a step fails that step. It
takes about 11 seconds.

Run it by hand, or from Playwright: open `#/view/Lifecycle`, click the button, and wait for
`.tssm-test-summary` to read `passed` or `FAILED`; each line carries `tssm-test-ok` or
`tssm-test-fail`, and a failing line is also written to the console. Leave the page alone while it
runs: it moves the focus and opens popups. The machinery - the button, the lines, the waits, the error
capture, and reading the suggest list and the hover out of the page - is `SampleTest`
(`Samples/SampleTest.cs`), shared with the next page's test; a new self-testing page builds on it.

How it reads Monaco from inside the page: completion is opened with `editor.trigger(...,
"editor.action.triggerSuggest")` at the start of the document's empty last line, so every word the
provider offers shows, and the list is read from the DOM (`.suggest-widget .monaco-list-row .label-name`)
filtered to the widget with a non-zero `offsetHeight`, since every editor owns a hidden one in the shared
host. Hover is `editor.action.showHover` and `.monaco-hover`. Diff editors are counted as
`.monaco-diff-editor` nodes, because `monaco.editor.getDiffEditors` is not declared here. There is no
keybinding check: Monaco ignores a synthetic `KeyboardEvent`, and the Multiple Editors page covers that.

**The order of the round is the test.** Monaco consults some page-wide state only the first time an
editor needs it: an editor builds its suggest widget the first time completion is asked for. The
hover-delegate bug above only threw in an editor building that widget *after* a diff closed, and only
while the diff was the newest editor on the page. A first version, which completed in the survivor
first, passed against the unfixed bundle. So the round holds back each editor's first completion until
just after a diff closes, and opens the diff on its own button after the other editors, which makes it
the newest editor deterministically. Verified both ways: against the bundle from before the
hover-delegate fix it fails 6 checks (both closings, every round) with `InstantiationService has been
disposed`, and with `DiffViewer` no longer disposing its models it fails the baseline (models 5, 9, 13
against 1).

Its first run also found a bug nothing else had: `onDidChangeModelContent` was declared twice (see
"Extending the typed interop"), the compiler had moved the `$1` onto the copy `PersistHistory` calls,
and every editor with a history failed its setup, providers included. The survivor has a history, so
its completion and hover failed from the first check.

What it does not see: a provider registration leaked on a dead model. Each provider gates on its own
model and answers nothing for another, so a leak is invisible from the page, and Monaco does not expose
its registries. The models count is the nearest proxy.

### Editors in pivot tabs and modals (in the gallery)

The **Pivots and Modals** page tests what an editor keeps when a Tesserae container takes it out of
view, which depends on two things: whether the container hides its content or removes it from the
DOM, and whether the editor component is created once, outside the container, or inside the
container's content lambda. Five cases, 3 rounds each, 174 checks, about 10 seconds:

| Case | Out of view | Back in view |
|---|---|---|
| `Pivot` tab, `cached: true`, editor created outside | hidden (zero height), editor alive | the **same** editor: text, caret **and undo history** |
| `Pivot` tab, `cached: false`, editor created outside | removed, editor torn down | a **new** editor from the same component: text and caret, **no undo** |
| `Pivot` tab, `cached: false`, editor created in the lambda | removed, editor torn down | a new component: the document **starts over** |
| one `Modal`, `Hide()` then `Show()` again | removed, editor torn down | a new editor: text and caret, no undo |
| a new `Modal` each time around the same editor | removed, editor torn down | a new editor: text and caret, no undo |

What carries text and caret through a removal is `MonacoComponent`'s re-arm: leaving the DOM calls
`BeforeDispose` (which saves the text and the view state) and re-arms the mount observer, so being added
back builds a new editor and replays everything. Undo cannot come along, because Monaco's undo stack is
not serialisable (see "Persisting history"). Every round also checks that the editor is laid out and
drawing lines, that its completion offers exactly its own two words, that hover answers, and that
exactly one editor holds its document; at the end every count is back to the start. Verified by
mutation: with `HandleRemoved` no longer calling `ArmMountObserver()`, the three removal cases with an
editor created outside fail at their first re-show ("an editor came back at all"), while the cached tab
and the lambda-built editor still pass, which is the right split. It was also driven through the UI with
real clicks and keystrokes in Debug and Release: text typed by hand survived three tab switches and
three hide/show cycles in every case but the lambda-built one.

Two things it needed: the layout check is polled, because Monaco draws its first lines on the next
animation frame after the editor is created, and a single read in the same tick finds no `.view-line`
in an editor that is fine; and a tab title is `PivotTitle(...)`, since a bare `TextBlock` title has no
padding and the tab strip runs the names together.

Build in **Release** at least once before shipping: only a Release site is chunked, so a Debug-only
pass never loads the package's module entry or its chunks.

Serve the sample with `dotnet serve`. It is a long-running server that does not exit on its own, so
start it in the background and poll the port rather than waiting for the process to finish.

## Fixed: opening a modal with an editor in it froze the page

**Fixed.** The sample's "Inside a modal" section used to wedge the whole page - `requestAnimationFrame`
stopped firing, `document.timeline` stopped advancing, and every keystroke, click and screenshot hung
waiting for a frame that never came, until Chromium killed the tab. It read as a crash on *close*
because that is when a user notices, but the stall started at **open**, and the main thread stayed idle
and responsive throughout: `page.evaluate` answered instantly the whole time.

The cause is not this package's teardown, not Tesserae's `Modal`, and not a race in the usual sense:

- Monaco sizes its scroll layer, `.lines-content`, to **16,777,216 x 16,777,216 px** - measured on the
  stalled page.
- Chromium rasters a layer that is running a composited transform animation over its whole subtree
  rather than the part in view, and picks the raster scale from the animation.
- Tesserae's `tss-modal-animation` starts at `transform: scale(0)` - a **singular** matrix. With a
  16.7-million-pixel layer inside it, the raster work never converges and the renderer stops producing
  frames for the entire page.

Bisected in a blank page with a fresh browser per case, so none of it depends on the sample:

| Case | Frames |
|---|---|
| `scale(0)` -> `scale(1)` on a div containing a Monaco editor | **stall** |
| ...`scale(0.001)` start | **stall** |
| ...`scale(0.01)`, `0.05`, `0.5` start | fine |
| opacity-only, `translateY`, `scale(1)`->`1.05`->`1` | fine |
| `transform: scale(0)` **static**, no animation | fine |
| the animation with a *static clone* of the editor's DOM inside | fine |
| the animation over a plain div, a `will-change: transform` div, a `<canvas>` | fine |

The last two rows are what rule out "Monaco's CSS" and "big DOM": the identical markup, not driven by
Monaco, does not stall.

Fixed on both sides:

- **This package** waits for ancestor animations before creating the editor
  (`MonacoComponent.WaitForAncestorAnimationsAsync`). One frame is enough - the animation is out of the
  dangerous scale range by its second frame - but waiting for it to end also means Monaco's font
  measurement reads a container whose `getBoundingClientRect` is not scaled. Bounded on both sides: an
  animation that never ends (`endTime` of `Infinity` - a spinner, a shimmer) is ignored, and the loop
  gives up after a second, so a pathological ancestor delays the editor rather than withholding it. This
  is the fix that matters here, because the Tesserae pin cannot move (see above), so a fix in Tesserae's
  stylesheet does not reach this sample.
- **Tesserae** starts `tss-modal-animation` at `scale(0.05)` instead of `scale(0)`
  (`Tesserae/tps/assets/css/tss.modal.css`), which fixes it for every modal content with a large scroll
  layer, not just Monaco's. Verified independently: patching only the stylesheet, with the wait removed,
  also fixes the sample.

Verified with the wait in place and Tesserae's original `scale(0)` still in the CSS: three
open/interact/close rounds, ~60 frames during each open, the editor laying out at its real size, the
suggest popup open and unclipped inside the modal, the modal closing and its editor disposed, and a
clean console. Same in a Release build.

Two things worth keeping from the investigation:

- **A frozen page is not necessarily a busy main thread.** Ask `page.evaluate` for a
  `requestAnimationFrame` count and `document.timeline.currentTime` before assuming a loop in your own
  code: if script answers instantly while both are frozen, nothing on the main thread is looping and
  every main-thread hypothesis - observer feedback, DOM thrash, a dispose loop - is a dead end. That
  mistake cost this bug several rounds of ruling out innocent code.
- **`getBoundingClientRect()` reflects ancestor transforms.** During a modal's open animation the editor
  and every ancestor read `height: 0` even though Monaco had correctly written `height: 496px`. That is
  not a sizing bug - don't chase it. It stops being visible at all now that the editor is built after
  the animation.
