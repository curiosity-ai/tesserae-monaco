using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tesserae;
using static Tesserae.UI;
using static Transpose.Core.dom;

namespace Tesserae.Monaco
{
    /// <summary>
    /// A tabbed editor shell: a tree of documents on the left, one tab per open document on the right, and
    /// everything that has to hold between them - unsaved-changes markers and the prompt before a dirty tab
    /// closes, Ctrl+S, the open set and the active tab mirrored into the URL, the tree's folders and the
    /// split width remembered across visits, a filter over the tree, a quick-open palette, and named
    /// <i>views</i> - saved subsets of the catalog to show while working on one thing (<see cref="Views"/>).
    ///
    /// It is composed from Tesserae rather than drawn from scratch: <see cref="SplitView"/>, <see cref="Tree"/>,
    /// <see cref="Pivot"/> (closeable, reorderable, cached tabs), <see cref="SearchBox"/>,
    /// <see cref="CommandPalette"/>, <see cref="TabSaveIndicator"/> and <see cref="UnsavedChangesGuard"/>. What
    /// this class adds is the wiring between them and the documents, which is what every hand-rolled editor
    /// shell ends up re-writing.
    ///
    /// A document opens as a <see cref="CodeEditor"/> by default, configured per document through
    /// <see cref="ConfigureEditor"/> - that is where a host attaches its providers. A document with
    /// <see cref="EditorDocument.Content"/> shows that instead, so a shell can mix code editors with forms and
    /// viewers. Hidden tabs stay mounted: switching away and back keeps the caret, the scroll offset, the undo
    /// history and the markers, and costs nothing to come back to.
    ///
    /// On a phone (<see cref="UI.Theme.IsMobileMode"/>) the tree and the documents take turns filling the
    /// shell instead of sharing it: opening a document shows it with a back bar above the tabs, and the bar's
    /// back button brings the tree back - the same shape as a <see cref="Sidebar"/> rendered as a page.
    /// </summary>
    [Transpose.Name("tssm.MultiEditor")]
    public sealed class MultiEditor : IComponent
    {
        private const string TAB_KIND          = "tssm-doc";
        private const int    SEARCH_DEBOUNCE_MS = 200;
        private const int    SCROLL_SAVE_MS     = 250;

        private readonly SplitView                          _split;
        private readonly Stack                              _treePane;
        private readonly Stack                              _treeHost;
        private readonly Stack                              _treeScroll;
        private readonly Tree                               _tree;
        private readonly SearchBox                          _searchBox;
        private readonly Stack                              _filterRow;
        private readonly Stack                              _treeHeader;
        private readonly Stack                              _rightPane;
        private readonly Stack                              _rightColumn;
        private readonly Stack                              _phoneBar;
        private readonly TextBlock                          _phoneBarTitle;
        private readonly Button                             _phoneBack;
        private readonly IComponent                         _splitter;
        private readonly Pivot                              _tabs;
        private readonly CommandPalette                     _palette;
        private readonly List<EditorDocument>               _catalog     = new List<EditorDocument>();
        private readonly Dictionary<string, EditorDocument> _documents   = new Dictionary<string, EditorDocument>();
        private readonly List<FolderSpec>                   _folderSpecs = new List<FolderSpec>();
        private readonly Dictionary<string, OpenTab>        _open        = new Dictionary<string, OpenTab>();
        private readonly List<string>                       _openOrder   = new List<string>();
        private readonly Dictionary<string, bool>           _expanded    = new Dictionary<string, bool>();
        private readonly Dictionary<string, Tree.Item>      _docItems    = new Dictionary<string, Tree.Item>();
        private          string                             _pendingTreeReveal;
        private readonly Dictionary<string, Tree.Item>      _folderItems = new Dictionary<string, Tree.Item>();
        private readonly Dictionary<Tree.Item, string>      _docByItem   = new Dictionary<Tree.Item, string>();
        private readonly List<string>                       _pendingOpen = new List<string>();

        private string                             _activeId;
        private string                             _pendingActive;
        private Func<IComponent>                   _landing;
        private Action<EditorDocument, CodeEditor> _configureEditor;
        private Action<EditorDocument>             _onActiveChanged;
        private Action<EditorDocument, CodeEditor> _onOpened;
        private Action<EditorDocument>             _onClosed;
        private Action<EditorDocument>             _onSaved;
        private Action<EditorDocument, bool>       _onDirtyChanged;
        private Func<string, Task<string[]>>       _searchProvider;
        private string                             _urlOpenKey;
        private string                             _urlActiveKey;
        private bool                               _urlRestored;
        private string                             _layoutKey;
        private DocumentSettingsText               _settingsText = new DocumentSettingsText();
        private bool                               _confirmClose = true;
        private bool                               _quickOpen    = true;
        private bool                               _showingTabs;
        private bool                               _mounted;
        private double                             _searchTimeout;
        private double                             _scrollTimeout;
        private int                                _searchGeneration;
        private string                             _searchTerm = "";
        private HashSet<string>                    _searchHits;
        private int                                _treeWidth = 320;
        private bool                               _phoneShowsTree = true;
        private bool                               _treeOutside;
        private Action<EditorDocument>             _onDocumentShown;

        // Views: named subsets of the catalog, kept in a store the host may replace.
        private readonly List<EditorView>              _views        = new List<EditorView>();
        private readonly Dictionary<Tree.Item, string> _folderByItem = new Dictionary<Tree.Item, string>();
        private readonly Stack                         _viewHeader;
        private readonly TextBlock                     _viewEmptyHint;
        private IEditorViewStore                       _viewStore;
        private string                                 _viewScope;
        private EditorView                             _activeView;
        private string                                 _pendingViewId;
        private bool                                   _viewsLoaded;
        private int                                    _viewsGeneration;
        private string                                 _urlViewKey;
        private Action<EditorView>                     _onViewChanged;
        private Dropdown                               _viewPicker;
        private Dropdown.Item                          _allDocumentsItem;

        /// <summary>
        /// Creates an empty shell. Give it documents with <see cref="Documents"/>, and size it with the
        /// usual helpers - it fills whatever it is given.
        /// </summary>
        public MultiEditor()
        {
            _tree = new Tree().Compact(!Theme.IsMobileMode);

            _searchBox = SearchBox("Filter...").SearchAsYouType().OnSearch((s, term) => ApplySearch(term));

            _viewEmptyHint = TextBlock("This view is empty. Switch to All documents and right-click a file or folder to add it.").Small().Secondary().P(12).Collapse();

            _treeScroll = VStack().WS().H(10).Grow().ScrollY().Children(_tree, _viewEmptyHint);

            _treeScroll.Render().addEventListener("scroll", _ => ScheduleScrollSave());

            // The views row is built and shown by Views(...); until then it takes no room.
            _viewHeader = HStack().WS().NoShrink().PL(8).PR(8).PT(8).AlignItemsCenter().Gap(4.px()).Collapse();

            // W(10).Grow() rather than WS(): a host's FilterActions sit beside the box, and a 100% width
            // would claim the whole row and squeeze them.
            _filterRow = HStack().WS().NoShrink().P(8).AlignItemsCenter().Gap(4.px()).Children(_searchBox.W(10).Grow());

            // Filled by TreeHeader(...); until then it takes no room.
            _treeHeader = VStack().WS().NoShrink().PL(8).PR(8).Collapse();

            _treePane = VStack().S().Children(
                _viewHeader,
                _filterRow,
                _treeHeader,
                _treeScroll);

            _tabs = Pivot().S().EnableCtrlTabSwitching().Reorderable()
               .OnNavigate((s, e) => OnTabSelected(e.TargetPivot))
               .OnReorder((s, e) => OnTabsReordered(e.TabIds));

            _rightPane = VStack().WS().H(10).Grow();

            // The bar a phone shows above the tabs, styled as Tesserae's SidebarPageBar so it matches the
            // app shell's own back bar. It is only shown on a phone, where the tree is a page of its own.
            _phoneBack     = Button().SetIcon(UIcons.AngleLeft).Class("tss-sidebar-page-bar-back").AriaLabel("Show the list of documents").OnClick(() => ShowTreeOnPhone());
            _phoneBarTitle = TextBlock().Class("tss-sidebar-page-bar-title").SemiBold().NoWrap();
            _phoneBar      = HStack().Class("tss-sidebar-page-bar").AlignItemsCenter().WS().NoShrink().Children(_phoneBack, _phoneBarTitle.W(10).Grow()).Collapse();

            _rightColumn = VStack().S().Children(_phoneBar, _rightPane);

            // SplitView styles the element it is given as the pane itself, so the tree panel sits in a host of
            // its own: the pane's width and collapse land on the host, and the panel can leave for somewhere
            // else (TreeOutside) without carrying them along.
            _treeHost = VStack().S().Children(_treePane);

            _split = SplitView().S().Resizable(width => OnSplitResized(width)).LeftIsSmaller(_treeWidth.px(), minLeftSize: 160.px())
               .Left(_treeHost, background: Theme.Secondary.Background)
               .Right(_rightColumn);

            _splitter = Raw(_split.Render().querySelector(":scope > .tss-splitter").As<HTMLElement>());

            _palette                   = new CommandPalette(_split);
            _palette.GlobalShortcutKey = "p";
            _palette.Placeholder       = "Open a document...";

            ShowLanding();

            // Ctrl+S from anywhere in the shell saves the visible document. Monaco answers the key itself
            // while the editor has focus, so a press that came from inside one is left to it.
            _split.Render().addEventListener("keydown", e => OnKeyDown(e.As<KeyboardEvent>()));

            ArmMountObserver();
        }

        /// <summary>The root element - the split view.</summary>
        public HTMLElement Render() => _split.Render();

        /// <summary>
        /// The tree with its filter box and views row - the left pane of the split. A host that puts it
        /// somewhere else calls <see cref="TreeOutside"/> and mounts this where it wants it.
        /// </summary>
        public IComponent TreePanel => _treePane;

        #region Documents and folders

        /// <summary>Every document in the catalog, in the order given.</summary>
        public IReadOnlyList<EditorDocument> Catalog => _catalog;

        /// <summary>The document with this id, or null.</summary>
        public EditorDocument GetDocument(string id) => id is object && _documents.TryGetValue(id, out var doc) ? doc : null;

        /// <summary>
        /// Replaces the catalog and rebuilds the tree. Tabs already open stay open - their document is
        /// re-bound by id, so a title or status that changed shows on the tab - and a document listed in the
        /// URL that was not in the catalog before is opened now, which is what lets a host mount the shell
        /// before its catalog has arrived from the server.
        /// </summary>
        public MultiEditor Documents(IEnumerable<EditorDocument> documents)
        {
            _catalog.Clear();
            _documents.Clear();

            foreach (var doc in documents ?? Enumerable.Empty<EditorDocument>())
            {
                if (doc is null || _documents.ContainsKey(doc.Id)) continue;

                _catalog.Add(doc);
                _documents[doc.Id] = doc;

                if (_open.TryGetValue(doc.Id, out var tab)) tab.Rebind(doc);
            }

            RebuildTree();
            RefreshPalette();
            RefreshPhoneBarTitle();
            OpenPending();
            UpdateUrl();

            return this;
        }

        /// <summary>Adds one document to the catalog, or replaces the one with the same id.</summary>
        public MultiEditor Add(EditorDocument document)
        {
            if (document is null) return this;

            var index = _catalog.FindIndex(d => d.Id == document.Id);

            if (index >= 0)
            {
                _catalog[index] = document;
            }
            else
            {
                _catalog.Add(document);
            }

            return Documents(_catalog.ToList());
        }

        /// <summary>Removes a document from the catalog. An open tab for it stays open until the user closes it.</summary>
        public MultiEditor Remove(string id)
        {
            if (_documents.ContainsKey(id)) Documents(_catalog.Where(d => d.Id != id).ToList());

            return this;
        }

        /// <summary>
        /// Describes a folder of the tree: its icon, and commands shown on its row - a "+" that creates a
        /// document in it, say. Folders documents mention are created on their own; declaring one here also
        /// makes it appear while it is still empty, and fixes its place: declared folders come first, in the
        /// order declared. <paramref name="path"/> is slash-separated, like <see cref="EditorDocument.Folder"/>.
        /// </summary>
        public MultiEditor Folder(string path, UIcons icon = UIcons.Folder, params TreeCommand[] commands)
        {
            var normalized = EditorDocument.NormalizeFolder(path);

            if (normalized.Length == 0) return this;

            _folderSpecs.RemoveAll(f => f.Path == normalized);
            _folderSpecs.Add(new FolderSpec { Path = normalized, Icon = icon, Commands = commands ?? new TreeCommand[0] });

            RebuildTree();

            return this;
        }

        /// <summary>
        /// Changes how a document stands - after a compile, say - on its row and its tab, without rebuilding
        /// anything. The message becomes the row's tooltip.
        /// </summary>
        public MultiEditor SetStatus(string id, DocumentStatus status, string message = null)
        {
            var doc = GetDocument(id);

            if (doc is null) return this;

            doc.Status        = status;
            doc.StatusMessage = message;

            if (_docItems.TryGetValue(id, out var item)) ApplyStatus(item, doc);
            if (_open.TryGetValue(id, out var tab)) tab.ApplyStatus();

            return this;
        }

        #endregion

        #region Tabs

        /// <summary>The ids of the open documents, in tab order.</summary>
        public string[] OpenDocumentIds => _openOrder.ToArray();

        /// <summary>The id of the document in front of the user, or null when no tab is open.</summary>
        public string ActiveDocumentId => _activeId;

        /// <summary>The document in front of the user, or null.</summary>
        public EditorDocument ActiveDocument => _activeId is object && _open.TryGetValue(_activeId, out var tab) ? tab.Document : null;

        /// <summary>Whether a document is open in a tab.</summary>
        public bool IsOpen(string id) => id is object && _open.ContainsKey(id);

        /// <summary>The editor showing a document, or null when it is not open or shows content of its own.</summary>
        public CodeEditor EditorOf(string id) => id is object && _open.TryGetValue(id, out var tab) ? tab.Editor : null;

        /// <summary>
        /// Opens a document of the catalog in a tab, or reveals the tab it is already open in. A document
        /// is never open twice: a second open of an id already showing brings that tab to the front and
        /// focuses its editor instead of building another one. Unknown ids are ignored.
        /// </summary>
        public MultiEditor Open(string id) => Open(GetDocument(id), focus: true);

        /// <summary>
        /// Opens a document in a tab, whether or not the catalog lists it - a "new file" that has no
        /// identity yet, say - or reveals the tab it is already open in, the same way <see cref="Open(string)"/>
        /// does. A document outside the catalog is not written to the URL, since nothing could re-open it
        /// from there.
        /// </summary>
        public MultiEditor Open(EditorDocument document) => Open(document, focus: true);

        /// <summary>
        /// One tab per document id, and one editor per tab. A document already open is revealed rather than
        /// opened again - <paramref name="focus"/> is what separates a user asking for it, who wants the
        /// caret where they clicked, from the URL restoring a tab set at load, which must not steal focus.
        /// </summary>
        private MultiEditor Open(EditorDocument document, bool focus)
        {
            if (document is null) return this;

            if (_open.TryGetValue(document.Id, out var existing))
            {
                existing.Rebind(document);
                ShowTabs();
                _tabs.Select(document.Id);
                ShowDocument(document);

                if (focus) existing.Focus();

                return this;
            }

            // A tab the strip still carries under this id - one whose close went through the pivot without
            // coming back around - would otherwise sit beside the new one under the same key. Removing it
            // first also disposes the editor it holds; the tab is not in _open, so OnTabClosed is a no-op
            // beyond that.
            if (_tabs.TabIds.Contains(document.Id)) _tabs.RemoveTab(document.Id);

            var tab = new OpenTab(this, document);

            _open[document.Id] = tab;
            _openOrder.Add(document.Id);

            _tabs.Pivot(document.Id, tab.BuildTitle, tab.BuildContent, cached: true, closeable: true, onClosed: () => OnTabClosed(tab), onBeforeClose: () => CanCloseAsync(tab));

            ShowTabs();

            // refresh: true, because the pivot keeps the id of the last tab it selected even after that
            // tab is closed - so re-opening the document that was closed last is a Select the pivot reads
            // as "already selected" and skips, which leaves the new tab's content unrendered and the pane
            // showing the closed tab's emptied-out cached node. A tab that has just been created has
            // nothing cached to re-render, so the refresh costs it nothing.
            _tabs.Select(document.Id, refresh: true);
            ShowDocument(document);

            if (focus) tab.Focus();

            UpdateUrl();

            return this;
        }

        /// <summary>Brings an open document's tab to the front.</summary>
        public MultiEditor Select(string id)
        {
            if (IsOpen(id)) _tabs.Select(id);

            return this;
        }

        /// <summary>
        /// Brings an open document's tab to the front and gives its editor keyboard focus - what clicking a
        /// document that is already open does. An editor still on its way is focused as soon as it exists,
        /// and a document that is not open is left alone: this reveals, it does not open.
        /// </summary>
        public MultiEditor Reveal(string id)
        {
            if (!_open.TryGetValue(id, out var tab)) return this;

            _tabs.Select(id);
            tab.Focus();

            return this;
        }

        /// <summary>
        /// Opens every folder above a document's row in the tree and scrolls the row into view, so the tree shows where
        /// the document in front lives. The folders stay open, as if the user had opened them. A document the catalog
        /// has not delivered yet is revealed when it arrives.
        /// </summary>
        public MultiEditor RevealInTree(string id)
        {
            if (!_docItems.TryGetValue(id ?? "", out var row))
            {
                _pendingTreeReveal = id;
                return this;
            }

            _pendingTreeReveal = null;

            var path = _documents[id].FolderPath;

            while (path.Length > 0)
            {
                if (_folderItems.TryGetValue(path, out var folder)) folder.Expanded();

                var slash = path.LastIndexOf('/');
                path = slash > 0 ? path.Substring(0, slash) : "";
            }

            //The rows of a folder opened just now are laid out on the next frame.
            requestAnimationFrame(_ => ScrollRowIntoView(row));

            return this;
        }

        private void ScrollRowIntoView(Tree.Item row)
        {
            var scroller = _treeScroll.Render();
            var element  = row.Render();
            var top      = element.getBoundingClientRect().As<DOMRect>().top - scroller.getBoundingClientRect().As<DOMRect>().top;
            var height   = element.querySelector(".tss-tree-item-content") is HTMLElement header ? header.offsetHeight : element.offsetHeight;

            if (top < 0 || top + height > scroller.clientHeight)
            {
                scroller.scrollTop += top - (scroller.clientHeight - height) / 2;
            }
        }

        /// <summary>
        /// Closes a document's tab. A dirty document asks first, the same way the tab's own cross does, unless
        /// <paramref name="discardChanges"/> says to drop them. Returns whether the tab closed.
        /// </summary>
        public async Task<bool> CloseAsync(string id, bool discardChanges = false)
        {
            if (!_open.TryGetValue(id, out var tab)) return true;

            if (!discardChanges && !await CanCloseAsync(tab)) return false;

            _tabs.RemoveTab(id);

            return true;
        }

        /// <summary>Closes every tab, asking about each dirty document in turn. Returns whether all of them closed.</summary>
        public async Task<bool> CloseAllAsync(bool discardChanges = false)
        {
            foreach (var id in _openOrder.ToArray())
            {
                if (!await CloseAsync(id, discardChanges)) return false;
            }

            return true;
        }

        #endregion

        #region Saving and unsaved changes

        /// <summary>Whether a document has changes not yet saved.</summary>
        public bool IsDirty(string id) => id is object && _open.TryGetValue(id, out var tab) && tab.IsDirty;

        /// <summary>Whether any open document has changes not yet saved.</summary>
        public bool HasUnsavedChanges => _open.Values.Any(t => t.IsDirty);

        /// <summary>
        /// Reports the dirty state of a document that shows <see cref="EditorDocument.Content"/> of its own -
        /// the shell cannot see inside that, so the content says. A code editor's state is tracked for it.
        ///
        /// This is the document's <i>body</i>; its settings are reported separately through
        /// <see cref="MarkSettingsDirty"/>, and the document is unsaved while either of them is. So marking
        /// the body clean does not clear a pending settings edit.
        /// </summary>
        public MultiEditor MarkDirty(string id, bool dirty = true)
        {
            if (id is object && _open.TryGetValue(id, out var tab)) tab.SetDirty(dirty);

            return this;
        }

        /// <summary>
        /// Reports that a document's <see cref="EditorDocument.Settings"/> differ from what was last saved,
        /// naming the ones that do. This is the seam for settings: the shell does not draw the form and
        /// cannot see inside it, so the host - which knows both the current values and the baseline it
        /// loaded - says what changed.
        ///
        /// The document then reads as unsaved exactly as a typed-in editor does: the tab shows its marker,
        /// Ctrl+S saves, and closing it asks first. What the names add is <i>which</i>: the settings button
        /// counts them and lists them in its tooltip, a summary chip for a named setting is accented, the
        /// overlay banners them, and the close prompt says whether the code changed as well. A host that
        /// does not track names can pass none and still get the marker.
        ///
        /// "Changed" means against what was <b>saved</b>, not against a setting's default - a document
        /// opened and left alone has nothing changed however far its values sit from the defaults.
        /// </summary>
        public MultiEditor MarkSettingsDirty(string id, params string[] changedSettings)
        {
            if (id is object && _open.TryGetValue(id, out var tab)) tab.SetSettingsDirty(true, changedSettings);

            return this;
        }

        /// <summary>
        /// Reports that a document's settings match what was saved - the counterpart of
        /// <see cref="MarkSettingsDirty"/>, for a host that undoes an edit by hand. A successful save clears
        /// it without being asked.
        /// </summary>
        public MultiEditor MarkSettingsClean(string id)
        {
            if (id is object && _open.TryGetValue(id, out var tab)) tab.SetSettingsDirty(false, null);

            return this;
        }

        /// <summary>
        /// Every word the settings surface says - the button's two labels, the overlay's buttons and its
        /// footer line, the dirty tab's hover text, the line the close prompt adds, and the palette
        /// section. The package ships the scaffold and none of the copy, so an application that translates
        /// its interface supplies its own; see <see cref="DocumentSettingsText"/>. Set it before the
        /// documents open - a tab already open keeps the text its surface was built with.
        /// </summary>
        public MultiEditor SettingsText(DocumentSettingsText text)
        {
            _settingsText = text ?? new DocumentSettingsText();

            return this;
        }

        /// <summary>Whether a document's settings have changes not yet saved.</summary>
        public bool AreSettingsDirty(string id) => id is object && _open.TryGetValue(id, out var tab) && tab.AreSettingsDirty;

        /// <summary>The settings a host last reported as changed on a document, newest report wins. Empty when it has none.</summary>
        public string[] ChangedSettings(string id) => id is object && _open.TryGetValue(id, out var tab) ? tab.ChangedSettings : new string[0];

        /// <summary>
        /// Opens a document's settings overlay - the active document's when no id is given, opening its tab
        /// first if it is not already open. Answers null for a document with no
        /// <see cref="EditorDocument.Settings"/>. The same thing the header's settings button, Ctrl+comma and
        /// the palette's Settings entries reach.
        /// </summary>
        public DocumentSettingsModal ShowSettings(string id = null)
        {
            id = id ?? _activeId;

            if (id is null) return null;

            if (!IsOpen(id) && GetDocument(id) is object) Open(id);

            return _open.TryGetValue(id, out var tab) ? tab.ShowSettings() : null;
        }

        /// <summary>Saves a document through its <see cref="EditorDocument.Save"/>; the active one when no id is given. Returns whether it saved.</summary>
        public Task<bool> SaveAsync(string id = null)
        {
            id = id ?? _activeId;

            return id is object && _open.TryGetValue(id, out var tab) ? tab.SaveAsync() : Task.FromResult(false);
        }

        /// <summary>Saves every dirty document. Returns whether all of them saved.</summary>
        public async Task<bool> SaveAllAsync()
        {
            var all = true;

            foreach (var tab in _open.Values.Where(t => t.IsDirty).ToArray())
            {
                if (!await tab.SaveAsync()) all = false;
            }

            return all;
        }

        /// <summary>
        /// Whether closing a dirty tab asks first (the default). Off, a dirty tab closes and its changes go;
        /// the guard against leaving the page still holds.
        /// </summary>
        public MultiEditor ConfirmClose(bool confirm = true)
        {
            _confirmClose = confirm;

            return this;
        }

        #endregion

        #region Configuration

        /// <summary>
        /// Runs for every code editor the shell creates, before its text arrives - the place to attach the
        /// language providers, options and keybindings a document needs. The document says which.
        /// </summary>
        public MultiEditor ConfigureEditor(Action<EditorDocument, CodeEditor> configure)
        {
            _configureEditor = configure;

            return this;
        }

        /// <summary>What the right pane shows while no tab is open. A one-line hint when unset.</summary>
        public MultiEditor Landing(Func<IComponent> landing)
        {
            _landing = landing;

            if (!_showingTabs) ShowLanding();

            return this;
        }

        /// <summary>The tree pane's starting width; a remembered width (<see cref="PersistLayout"/>) wins over it.</summary>
        public MultiEditor TreeWidth(int pixels)
        {
            _treeWidth = pixels;
            ApplyLayout();

            return this;
        }

        /// <summary>The placeholder of the filter box above the tree.</summary>
        public MultiEditor FilterPlaceholder(string placeholder)
        {
            _searchBox.Placeholder = placeholder ?? "";

            return this;
        }

        /// <summary>
        /// Puts the host's own controls on the filter row, to the right of the filter box - a button that
        /// opens the host's filters, say. They keep their own width; the box takes what is left.
        /// </summary>
        public MultiEditor FilterActions(params IComponent[] actions)
        {
            foreach (var action in actions ?? Array.Empty<IComponent>())
            {
                if (action is object) _filterRow.Add(action.NoShrink());
            }

            return this;
        }

        /// <summary>
        /// Puts the host's own components between the filter row and the tree - a loading line or a notice
        /// about what the tree is showing. The row takes no room while it has nothing in it.
        /// </summary>
        public MultiEditor TreeHeader(params IComponent[] components)
        {
            foreach (var component in components ?? Array.Empty<IComponent>())
            {
                if (component is null) continue;

                _treeHeader.Add(component);
                _treeHeader.Show();
            }

            return this;
        }

        /// <summary>
        /// Lets the filter box ask the host as well: the delegate is handed the term and answers with the ids
        /// of the documents that match - a search over their contents on the server, say. Its answer is
        /// added to the title match the shell does on its own. Debounced, and a late answer to an earlier
        /// term is dropped.
        /// </summary>
        public MultiEditor Search(Func<string, Task<string[]>> search)
        {
            _searchProvider = search;

            return this;
        }

        /// <summary>
        /// The quick-open palette, on Ctrl+P by default: type part of a title to open a document. Pass
        /// <c>false</c> to leave the key to the browser.
        /// </summary>
        public MultiEditor QuickOpen(bool enabled = true, string shortcutKey = "p")
        {
            _quickOpen                   = enabled;
            _palette.EnableGlobalShortcut = enabled;
            _palette.GlobalShortcutKey    = shortcutKey ?? "p";

            return this;
        }

        /// <summary>
        /// Mirrors the open tabs and the active one into the page's query string, so a refresh or a shared
        /// link lands on the same editors. The active tab is written under its own key and read back before
        /// the tabs are re-opened, since re-opening selects each in turn and would otherwise overwrite it.
        /// Only documents in the catalog are written; an id in the URL the catalog does not know is ignored.
        /// With <see cref="Views"/> on, the active view's id travels under <paramref name="viewKey"/> too.
        /// </summary>
        public MultiEditor PersistInUrl(string openKey = "open", string activeKey = "active", string viewKey = "view")
        {
            _urlOpenKey   = openKey;
            _urlActiveKey = activeKey;
            _urlViewKey   = string.IsNullOrEmpty(viewKey) ? null : viewKey;

            if (_mounted) RestoreFromUrl();

            return this;
        }

        /// <summary>
        /// Remembers the tree's layout in the browser's local storage under <paramref name="key"/>: which
        /// folders are open, how far the tree is scrolled, and how wide the tree pane is. One key per shell,
        /// or two shells share a layout.
        /// </summary>
        public MultiEditor PersistLayout(string key)
        {
            _layoutKey = string.IsNullOrWhiteSpace(key) ? null : key;

            if (_layoutKey is object) RestoreLayout();

            return this;
        }

        #endregion

        #region Events

        /// <summary>The tab in front of the user changed; null when the last tab closed.</summary>
        public MultiEditor OnActiveChanged(Action<EditorDocument> handler)
        {
            _onActiveChanged += handler;

            return this;
        }

        /// <summary>A document's tab opened and, for a code editor, the editor exists. Null editor for content of its own.</summary>
        public MultiEditor OnOpened(Action<EditorDocument, CodeEditor> handler)
        {
            _onOpened += handler;

            return this;
        }

        /// <summary>A document's tab closed.</summary>
        public MultiEditor OnClosed(Action<EditorDocument> handler)
        {
            _onClosed += handler;

            return this;
        }

        /// <summary>A document saved successfully.</summary>
        public MultiEditor OnSaved(Action<EditorDocument> handler)
        {
            _onSaved += handler;

            return this;
        }

        /// <summary>A document became dirty, or clean again.</summary>
        public MultiEditor OnDirtyChanged(Action<EditorDocument, bool> handler)
        {
            _onDirtyChanged += handler;

            return this;
        }

        #endregion

        #region Views

        /// <summary>
        /// Turns on views: named subsets of the catalog - the documents and folders someone wants to see
        /// while working on one thing. A row above the filter box picks the view, or "All documents"; the
        /// right-click menu of a file or folder adds it to a view or takes it out; a folder stands for
        /// everything under it, including documents created later.
        ///
        /// Views are kept per <paramref name="scope"/> - a user, a workspace, a project - in
        /// <paramref name="store"/>, which is the browser's local storage unless a host supplies another
        /// (<see cref="DelegateEditorViewStore"/> for a server). The list is loaded asynchronously; with
        /// <see cref="PersistInUrl"/> the active view follows the URL, and with <see cref="PersistLayout"/>
        /// the last one picked comes back on the next visit.
        /// </summary>
        public MultiEditor Views(string scope, IEditorViewStore store = null)
        {
            _viewScope = string.IsNullOrWhiteSpace(scope) ? "" : scope;
            _viewStore = store ?? LocalStorageViewStore.Default;

            _views.Clear();
            _viewsLoaded = false;

            if (_viewPicker is null) BuildViewHeader();

            _viewHeader.Show();
            RefreshViewPicker();

            // Rows built before this call have no view menu yet.
            RebuildTree();
            RefreshPalette();

            var generation = ++_viewsGeneration;

            LoadViewsAsync(generation).FireAndForget();

            return this;
        }

        /// <summary>The views loaded for the scope, sorted by name. Empty until the store has answered.</summary>
        public IReadOnlyList<EditorView> ViewList => _views;

        /// <summary>The view the tree is filtered to, or null for all documents.</summary>
        public EditorView ActiveView => _activeView;

        /// <summary>
        /// Filters the tree to the view with this id; null, or an id the scope does not have, shows all
        /// documents. Called before the list has loaded, the choice waits and is applied when it does.
        /// </summary>
        public MultiEditor SelectView(string id)
        {
            if (_viewStore is null) return this;

            if (!_viewsLoaded)
            {
                _pendingViewId = string.IsNullOrEmpty(id) ? null : id;
                UpdateUrl();

                return this;
            }

            var view = FindView(id);

            _pendingViewId = null;

            // Idempotent on purpose: the picker echoes a selection it was handed back through OnChange. The
            // URL is still rewritten, so an id the scope does not have is dropped from it.
            if ((view?.Id) == (_activeView?.Id))
            {
                UpdateUrl();

                return this;
            }

            _activeView = view;

            RefreshViewPicker();
            RefreshFilter();
            RefreshPalette();
            UpdateUrl();
            SaveActiveViewToLayout();

            _onViewChanged?.Invoke(view);

            return this;
        }

        /// <summary>The active view changed; null when it went back to all documents.</summary>
        public MultiEditor OnViewChanged(Action<EditorView> handler)
        {
            _onViewChanged += handler;

            return this;
        }

        /// <summary>
        /// Writes a view to the store - a new one, or one whose members or name changed - and shows the
        /// change: the picker, the palette and, when it is the active view, the tree. Fills in the scope,
        /// the id and the timestamp when they are missing. A store that fails is reported to the console
        /// and the view still takes effect for this session.
        /// </summary>
        public async Task<EditorView> SaveViewAsync(EditorView view)
        {
            if (view is null || _viewStore is null) return view;

            if (string.IsNullOrEmpty(view.Scope)) view.Scope = _viewScope;
            if (string.IsNullOrEmpty(view.Id))    view.Id    = EditorView.NewId();
            if (string.IsNullOrEmpty(view.Name))  view.Name  = "Untitled view";

            view.Timestamp = EditorHistory.Now();

            try
            {
                await _viewStore.SaveAsync(view);
            }
            catch (Exception exception)
            {
                console.warn("Tesserae.Monaco views: the store could not save a view", exception);
            }

            var index = _views.FindIndex(v => v.Id == view.Id);

            if (index >= 0)
            {
                _views[index] = view;
            }
            else
            {
                _views.Add(view);
            }

            SortViews();

            if (_activeView is object && _activeView.Id == view.Id)
            {
                _activeView = view;
                RefreshFilter();
            }

            RefreshViewPicker();
            RefreshPalette();

            return view;
        }

        /// <summary>Removes a view from the store. Deleting the active one shows all documents again.</summary>
        public async Task DeleteViewAsync(string id)
        {
            if (_viewStore is null || string.IsNullOrEmpty(id)) return;

            try
            {
                await _viewStore.DeleteAsync(_viewScope, id);
            }
            catch (Exception exception)
            {
                console.warn("Tesserae.Monaco views: the store could not delete a view", exception);
            }

            _views.RemoveAll(v => v.Id == id);

            if (_activeView is object && _activeView.Id == id)
            {
                SelectView(null);
            }
            else
            {
                RefreshViewPicker();
                RefreshPalette();
            }
        }

        /// <summary>
        /// Adds a document, a folder, or both to a view and saves it. The folder is slash-separated like
        /// <see cref="EditorDocument.Folder"/> and stands for everything under it. Returns null for an
        /// unknown view.
        /// </summary>
        public Task<EditorView> AddToViewAsync(string viewId, string documentId = null, string folder = null)
        {
            var view = FindView(viewId);

            if (view is null) return Task.FromResult<EditorView>(null);

            if (documentId is object) view.AddDocument(documentId);
            if (folder is object)     view.AddFolder(folder);

            return SaveViewAsync(view);
        }

        /// <summary>
        /// Takes a document, a folder, or both out of a view and saves it. Only what the view lists
        /// directly can be removed: a document that belongs through a folder member stays until the folder goes.
        /// </summary>
        public Task<EditorView> RemoveFromViewAsync(string viewId, string documentId = null, string folder = null)
        {
            var view = FindView(viewId);

            if (view is null) return Task.FromResult<EditorView>(null);

            if (documentId is object) view.RemoveDocument(documentId);
            if (folder is object)     view.RemoveFolder(folder);

            return SaveViewAsync(view);
        }

        private EditorView FindView(string id) => string.IsNullOrEmpty(id) ? null : _views.FirstOrDefault(v => v.Id == id);

        private void SortViews()
        {
            _views.Sort((left, right) => string.Compare((left.Name ?? "").ToLowerInvariant(), (right.Name ?? "").ToLowerInvariant()));
        }

        private async Task LoadViewsAsync(int generation)
        {
            EditorView[] loaded = null;

            try
            {
                loaded = await _viewStore.ListAsync(_viewScope);
            }
            catch (Exception exception)
            {
                console.warn("Tesserae.Monaco views: the store could not list the views", exception);
            }

            // A slower answer to an earlier Views(...) must not overwrite the current one.
            if (generation != _viewsGeneration) return;

            _views.Clear();

            foreach (var view in loaded ?? new EditorView[0])
            {
                if (view is object && !string.IsNullOrEmpty(view.Id) && FindView(view.Id) is null) _views.Add(view);
            }

            SortViews();

            _viewsLoaded = true;

            var pending = _pendingViewId;

            _pendingViewId = null;

            if (pending is object) SelectView(pending);

            // SelectView is a no-op for an id the scope does not have, so refresh here regardless - and drop
            // such an id from the URL.
            RefreshViewPicker();
            RefreshPalette();
            RefreshFilter();
            UpdateUrl();
        }

        private void ApplyPendingView()
        {
            if (!_viewsLoaded || _pendingViewId is null) return;

            SelectView(_pendingViewId);
        }

        private void BuildViewHeader()
        {
            _viewPicker = Dropdown().Single().WS().Grow();
            _viewPicker.OnChange((s, e) => OnViewPicked());

            var menu = Button(UIcons.MenuDots).NoShrink().Tooltip("New, rename or delete a view");

            menu.OnClick(() => ShowViewMenu(menu));

            _viewHeader.Add(_viewPicker);
            _viewHeader.Add(menu);
        }

        private void OnViewPicked()
        {
            var item = _viewPicker.SelectedItems.FirstOrDefault();

            SelectView(item is null || item == _allDocumentsItem ? null : item.Key);
        }

        // Always rebuilds through Items(...): marking a live item selected makes the dropdown report a change,
        // deferred through a timer, which would come back around as a SelectView.
        private void RefreshViewPicker()
        {
            if (_viewPicker is null) return;

            var items = new List<Dropdown.Item>();

            _allDocumentsItem = new Dropdown.Item("All documents", icon: UIcons.Folders).SelectedIf(_activeView is null);

            items.Add(_allDocumentsItem);

            foreach (var view in _views)
            {
                var id = view.Id;

                items.Add(new Dropdown.Item(view.Name ?? "", icon: UIcons.Eye).SetKey(id).SelectedIf(_activeView is object && _activeView.Id == id));
            }

            _viewPicker.Items(items.ToArray());
        }

        private void ShowViewMenu(IComponent anchor)
        {
            var hasActive = _activeView is object;

            ContextMenu().Items(
                ContextMenuItem("New view...").OnClick(() => NewViewAsync(null, null, select: true).FireAndForget()),
                ContextMenuItem("Rename view...").Disabled(!hasActive).OnClick(() => RenameActiveViewAsync().FireAndForget()),
                ContextMenuItem().Divider(),
                ContextMenuItem(TextBlock("Delete view").Danger()).Disabled(!hasActive).OnClick(() => DeleteActiveViewAsync().FireAndForget())
            ).ShowFor(anchor);
        }

        // The right-click menu of a file or folder row: add it to a view, or take it out of the active one.
        private void ShowRowViewMenu(MouseEvent e, Tree.Item item, string documentId, string folderPath)
        {
            if (_viewStore is null) return;

            // Rows nest - a file's element sits inside its folder's - so one right-click bubbles through every
            // ancestor's handler. Only the row that was clicked answers.
            var target = e.target.As<HTMLElement>();

            if (target is null || target.closest(".tss-tree-item") != item.Render()) return;

            e.preventDefault();
            e.stopPropagation();

            var doc   = documentId is object ? GetDocument(documentId) : null;
            var root  = ContextMenu();
            var items = new List<ContextMenu.Item>();
            var addTo = new List<ContextMenu.Item>();

            foreach (var view in _views)
            {
                var covered = documentId is object ? view.Contains(doc) : view.ContainsFolder(folderPath);

                if (covered) continue;

                var target_ = view;

                addTo.Add(ContextMenuItem(view.Name).OnClick(() =>
                {
                    root.Hide();
                    AddToViewAsync(target_.Id, documentId, folderPath).FireAndForget();
                }));
            }

            if (addTo.Count == 0 && _views.Count > 0) addTo.Add(ContextMenuItem("Already in every view").Disabled());
            if (addTo.Count > 0) addTo.Add(ContextMenuItem().Divider());

            // A view made from a row does not become the active one: whoever is doing this is picking rows
            // out of the full list, and switching would hide every row they were about to add next.
            addTo.Add(ContextMenuItem("New view...").OnClick(() =>
            {
                root.Hide();
                NewViewAsync(documentId, folderPath, select: false).FireAndForget();
            }));

            items.Add(ContextMenuItem("Add to view").SubMenu(ContextMenu().Items(addTo.ToArray())));

            var active = _activeView;

            if (active is object)
            {
                var listed = documentId is object ? active.ListsDocument(documentId) : active.ListsFolder(folderPath);

                if (listed)
                {
                    items.Add(ContextMenuItem("Remove from '" + active.Name + "'").OnClick(() =>
                    {
                        root.Hide();
                        RemoveFromViewAsync(active.Id, documentId, folderPath).FireAndForget();
                    }));
                }
                else
                {
                    var path = documentId is object ? doc?.FolderPath : folderPath;

                    if (path is object && active.ContainsFolder(path))
                    {
                        items.Add(ContextMenuItem("In '" + active.Name + "' through folder " + CoveringFolder(active, path)).Disabled());
                    }
                }
            }

            root.Items(items.ToArray());
            root.ShowAt((int)e.clientX, (int)e.clientY, 160);
        }

        private static string CoveringFolder(EditorView view, string path)
        {
            foreach (var folder in view.Folders)
            {
                if (path == folder || path.StartsWith(folder + "/")) return folder;
            }

            return path;
        }

        private async Task NewViewAsync(string documentId, string folderPath, bool select)
        {
            var name = await PromptNameAsync("New view", "");

            if (name is null) return;

            var view = new EditorView { Name = name, Scope = _viewScope };

            if (documentId is object) view.AddDocument(documentId);
            if (folderPath is object) view.AddFolder(folderPath);

            await SaveViewAsync(view);

            if (select) SelectView(view.Id);
        }

        private async Task RenameActiveViewAsync()
        {
            var view = _activeView;

            if (view is null) return;

            var name = await PromptNameAsync("Rename view", view.Name);

            if (name is null || name == view.Name) return;

            view.Name = name;

            await SaveViewAsync(view);
        }

        private async Task DeleteActiveViewAsync()
        {
            var view = _activeView;

            if (view is null) return;

            var dialog = new Dialog(
                TextBlock("Delete the view '" + view.Name + "'? The documents themselves are not touched."),
                TextBlock("Delete view").SemiBold());

            var response = await dialog.YesNoAsync(
                btnYes: b => b.SetText("Delete").Danger(),
                btnNo:  b => b.SetText("Cancel"));

            if (response != Dialog.Response.Yes) return;

            await DeleteViewAsync(view.Id);
        }

        private static async Task<string> PromptNameAsync(string title, string initial)
        {
            var name   = TextBox(initial ?? "").SetPlaceholder("View name").WS();
            var dialog = new Dialog(
                VStack().WS().Gap(8.px()).Children(TextBlock("Name").SemiBold(), name),
                TextBlock(title).SemiBold(),
                centerContent: false);

            name.WhenMounted(() => name.Focus());

            var response = await dialog.OkCancelAsync(btnOk: b => b.SetText("Save").Primary());

            if (response != Dialog.Response.Ok) return null;

            var text = (name.Text ?? "").Trim();

            return text.Length == 0 ? null : text;
        }

        #endregion

        #region Tree

        private void RebuildTree()
        {
            var scrollTop = _treeScroll.Render().scrollTop;

            // Tree.Clear keeps the filter, and every Add would re-apply it per row; lift it and apply once at the end.
            _tree.Clear();
            _tree.ClearFilter();
            _docItems.Clear();
            _folderItems.Clear();
            _docByItem.Clear();
            _folderByItem.Clear();

            foreach (var spec in _folderSpecs)
            {
                EnsureFolder(spec.Path);
            }

            foreach (var doc in _catalog)
            {
                if (doc.FolderPath.Length > 0) EnsureFolder(doc.FolderPath);
            }

            foreach (var doc in _catalog)
            {
                var item = MakeLeaf(doc);

                if (doc.FolderPath.Length == 0)
                {
                    _tree.Add(item);
                }
                else
                {
                    _folderItems[doc.FolderPath].Add(item);
                }
            }

            RefreshFilter();

            // The tree was emptied and refilled, which puts its scroll offset back to zero.
            _treeScroll.Render().scrollTop = scrollTop;

            if (_pendingTreeReveal is object) RevealInTree(_pendingTreeReveal);
        }

        private Tree.Item EnsureFolder(string path)
        {
            if (_folderItems.TryGetValue(path, out var existing)) return existing;

            var slash      = path.LastIndexOf('/');
            var parentPath = slash > 0 ? path.Substring(0, slash) : "";
            var name       = slash > 0 ? path.Substring(slash + 1) : path;
            var spec       = _folderSpecs.FirstOrDefault(f => f.Path == path);
            var item       = new Tree.Item(name, spec is object ? spec.Icon : UIcons.Folder, spec is object ? spec.Commands : new TreeCommand[0]);

            // Top-level folders start open, deeper ones closed, and what the user did last wins over both.
            item.Expanded(_expanded.TryGetValue(path, out var expanded) ? expanded : parentPath.Length == 0);

            item.OnExpanded(_ => RememberExpanded(path, true));
            item.OnCollapsed(_ => RememberExpanded(path, false));

            // clearPrevious: false keeps the handler Tree.Item adds for a host command that hooks the row's context menu.
            item.OnContextMenu((s, e) => ShowRowViewMenu(e, s, null, path), clearPrevious: false);

            _folderByItem[item] = path;

            if (parentPath.Length == 0)
            {
                _tree.Add(item);
            }
            else
            {
                EnsureFolder(parentPath).Add(item);
            }

            _folderItems[path] = item;

            return item;
        }

        private Tree.Item MakeLeaf(EditorDocument doc)
        {
            var commands = doc.Commands is object
                ? new[] { new TreeCommand(UIcons.MenuDots).Tooltip("More...").OnClickMenu(doc.Commands) }
                : new TreeCommand[0];

            var item = new Tree.Item(doc.Title, doc.Icon ?? UIcons.File, commands);

            item.OnClick((s, e) => Open(doc.Id));
            item.OnContextMenu((s, e) => ShowRowViewMenu(e, s, doc.Id, null), clearPrevious: false);

            ApplyStatus(item, doc);

            _docItems[doc.Id] = item;
            _docByItem[item]  = doc.Id;

            return item;
        }

        private static void ApplyStatus(Tree.Item item, EditorDocument doc)
        {
            item.Icon = StatusIcon(doc);
            item.IconColor(StatusColor(doc));

            if (!string.IsNullOrEmpty(doc.StatusMessage) && doc.Status != DocumentStatus.None)
            {
                item.Tooltip(doc.StatusMessage);
            }
        }

        internal static UIcons StatusIcon(EditorDocument doc)
        {
            switch (doc.Status)
            {
                case DocumentStatus.Error:   return UIcons.Bug;
                case DocumentStatus.Warning: return UIcons.TriangleWarning;
                default:                     return doc.Icon ?? UIcons.File;
            }
        }

        internal static string StatusColor(EditorDocument doc)
        {
            switch (doc.Status)
            {
                case DocumentStatus.Error:   return Theme.Danger.Background;
                case DocumentStatus.Warning: return Theme.Colors.Orange400;
                default:                     return null;
            }
        }

        private void RememberExpanded(string path, bool expanded)
        {
            _expanded[path] = expanded;
            SaveLayout();
        }

        private void ApplySearch(string term)
        {
            _searchTerm = (term ?? "").Trim();
            _searchHits = null;

            clearTimeout(_searchTimeout);

            RefreshFilter();

            if (_searchTerm.Length == 0 || _searchProvider is null) return;

            var generation = ++_searchGeneration;
            var searched   = _searchTerm;

            _searchTimeout = setTimeout(_ => SearchAsync(searched, generation).FireAndForget(), SEARCH_DEBOUNCE_MS);
        }

        private async Task SearchAsync(string term, int generation)
        {
            var ids = await _searchProvider(term);

            // A slower answer to an earlier term must not overwrite the current one.
            if (generation != _searchGeneration || _searchTerm != term) return;

            _searchHits = new HashSet<string>(ids ?? new string[0]);

            ApplyFilter();
        }

        // The one place the tree's filter is set or cleared: a search term, an active view, or both.
        private void RefreshFilter()
        {
            if (_searchTerm.Length == 0 && _activeView is null)
            {
                _tree.ClearFilter();
            }
            else
            {
                ApplyFilter();
            }

            var view  = _activeView;
            var empty = view is object && _searchTerm.Length == 0 && !_catalog.Any(d => view.Contains(d));

            if (empty)
            {
                _viewEmptyHint.Show();
            }
            else
            {
                _viewEmptyHint.Collapse();
            }
        }

        private void ApplyFilter()
        {
            var term = _searchTerm.ToLowerInvariant();
            var hits = _searchHits;
            var view = _activeView;

            _tree.Filter(item =>
            {
                if (_folderByItem.TryGetValue(item, out var path))
                {
                    // A folder the view lists matches, so an empty one stays visible and its subtree keeps
                    // the user's expansion - but only while nothing is searched: a match keeps its whole
                    // subtree, which would defeat the search.
                    return view is object && term.Length == 0 && hits is null && view.ContainsFolder(path);
                }

                if (!_docByItem.TryGetValue(item, out var id)) return false;

                var doc = GetDocument(id);

                if (doc is null) return false;
                if (view is object && !view.Contains(doc)) return false;
                if (hits is object && hits.Contains(id)) return true;

                return Matches(doc, term);
            });
        }

        private static bool Matches(EditorDocument doc, string term)
        {
            return (doc.Title ?? "").ToLowerInvariant().Contains(term)
                || (doc.Keywords ?? "").ToLowerInvariant().Contains(term)
                || doc.FolderPath.ToLowerInvariant().Contains(term);
        }

        private void RefreshPalette()
        {
            var actions = new List<CommandPaletteAction>(_catalog.Count);

            foreach (var doc in _catalog)
            {
                var id    = doc.Id;
                var slash = doc.FolderPath.IndexOf('/');

                actions.Add(new CommandPaletteAction(id, doc.Title)
                {
                    Subtitle = doc.FolderPath.Length > 0 ? doc.FolderPath : null,
                    Section  = doc.FolderPath.Length > 0 ? (slash > 0 ? doc.FolderPath.Substring(0, slash) : doc.FolderPath) : null,
                    Keywords = doc.Keywords,
                    Icon     = StatusIcon(doc),
                    Perform  = () => Open(id)
                });
            }

            // A document with settings is reachable by them too, which is the other way in besides the
            // header's button - and the only one for a document that is not open yet.
            foreach (var doc in _catalog.Where(d => d.Settings is object))
            {
                var id = doc.Id;

                actions.Add(new CommandPaletteAction("settings:" + id, doc.Title)
                {
                    Subtitle = _settingsText.PaletteSubtitle,
                    Section  = _settingsText.PaletteSection,
                    Keywords = doc.Keywords,
                    Icon     = UIcons.Settings,
                    Perform  = () => ShowSettings(id)
                });
            }

            // The palette lists the whole catalog whatever the view - it is how a hidden document is reached - and the views themselves.
            if (_viewStore is object && _views.Count > 0)
            {
                actions.Add(new CommandPaletteAction("view:", "All documents") { Section = "Views", Icon = UIcons.Folders, Perform = () => SelectView(null) });

                foreach (var view in _views)
                {
                    var viewId = view.Id;

                    actions.Add(new CommandPaletteAction("view:" + viewId, view.Name) { Section = "Views", Subtitle = "view", Icon = UIcons.Eye, Perform = () => SelectView(viewId) });
                }
            }

            _palette.SetActions(actions);
        }

        #endregion

        #region Right pane

        private void ShowLanding()
        {
            _showingTabs = false;
            _rightPane.Clear();

            var landing = _landing?.Invoke() ?? TextBlock("Open a document from the list").Secondary().TextCenter();

            _rightPane.Add(VStack().S().AlignItemsCenter().JustifyContent(ItemJustify.Center).Children(landing));
        }

        private void ShowTabs()
        {
            if (_showingTabs) return;

            _showingTabs = true;
            _rightPane.Clear();
            _rightPane.Add(_tabs);
        }

        private void OnTabSelected(string id)
        {
            if (_activeId == id) return;

            _activeId = id;

            RefreshPhoneBarTitle();

            UpdateUrl();

            _onActiveChanged?.Invoke(ActiveDocument);
        }

        private void OnTabsReordered(string[] ids)
        {
            _openOrder.Clear();
            _openOrder.AddRange(ids.Where(id => _open.ContainsKey(id)));

            UpdateUrl();
        }

        private async Task<bool> CanCloseAsync(OpenTab tab)
        {
            if (!tab.IsDirty || !_confirmClose) return true;

            var body = VStack().Gap(6.px()).Children(
                TextBlock("Save the changes to " + tab.Document.Title + " before closing?"));

            // Which half is unsaved, since the tab's marker is one dot for the whole document. The wording
            // is the host's - see DocumentSettingsText.
            var what = tab.UnsavedSummaryLine();

            if (!string.IsNullOrEmpty(what)) body.Add(TextBlock(what).Small().Secondary());

            var dialog = new Dialog(body, TextBlock("Unsaved changes").SemiBold());

            var response = await dialog.YesNoCancelAsync(
                btnYes:    b => b.SetText("Save and close").Primary(),
                btnNo:     b => b.SetText("Close without saving").Danger(),
                btnCancel: b => b.SetText("Cancel"));

            switch (response)
            {
                case Dialog.Response.Yes: return await tab.SaveAsync();
                case Dialog.Response.No:  return true;
                default:                  return false;
            }
        }

        private void OnTabClosed(OpenTab tab)
        {
            var id = tab.Document.Id;

            _open.Remove(id);
            _openOrder.Remove(id);
            tab.Dispose();

            if (_openOrder.Count == 0)
            {
                _activeId = null;
                ShowLanding();
                ShowTreeOnPhone();
                _onActiveChanged?.Invoke(null);
            }

            UpdateUrl();

            _onClosed?.Invoke(tab.Document);
        }

        private void OnKeyDown(KeyboardEvent e)
        {
            var save     = KeyboardShortcut.Matches(e, "Ctrl", "S");
            var settings = !save && KeyboardShortcut.Matches(e, "Ctrl", ",");

            if (!save && !settings) return;

            // Inside Monaco the editor's own binding already ran; outside it the browser would offer to save
            // the page (Ctrl+S) or open its own settings (Ctrl+comma).
            var target = e.target.As<HTMLElement>();

            if (target is object && target.closest(".monaco-editor") is object) return;

            e.preventDefault();

            if (_activeId is null) return;

            if (save) SaveAsync(_activeId).FireAndForget(); else ShowSettings(_activeId);
        }

        #endregion

        #region Phone layout

        /// <summary>
        /// The label of the back button a phone shows above an open document, read by screen readers and
        /// browser automation. The button is an icon, so the label is all a host needs to translate.
        /// </summary>
        public MultiEditor PhoneBackLabel(string label)
        {
            _phoneBack.AriaLabel(label);

            return this;
        }

        /// <summary>
        /// On a phone, brings the tree back over the documents - what the back button above an open document
        /// does. The open tabs stay open. Does nothing on a wider screen, where both are always on screen.
        /// </summary>
        public MultiEditor ShowTreeOnPhone()
        {
            _phoneShowsTree = true;
            ApplyLayout();

            return this;
        }

        /// <summary>
        /// Shows only the documents: the host has mounted <see cref="TreePanel"/> somewhere of its own - the
        /// app's sidebar while it is a page, on a phone - and its own page bar is the way back to it, so the
        /// shell draws neither the tree nor its phone back bar. Pass false to take the tree back.
        /// </summary>
        public MultiEditor TreeOutside(bool outside = true)
        {
            if (_treeOutside == outside) return this;

            _treeOutside = outside;

            // The panel is moved out by the host mounting it; moving it back is putting it in its host again.
            if (!outside && _treePane.Render().parentElement != _treeHost.Render())
            {
                _treeHost.Clear();
                _treeHost.Add(_treePane);
            }

            ApplyLayout();

            return this;
        }

        /// <summary>
        /// A document was brought to the front - opened, revealed again, or restored from the URL. A host
        /// that keeps the tree outside the shell (<see cref="TreeOutside"/>) steps its list aside here, the
        /// way a page-mode sidebar does when a row is picked in it.
        /// </summary>
        public MultiEditor OnDocumentShown(Action<EditorDocument> handler)
        {
            _onDocumentShown += handler;

            return this;
        }

        private void ShowDocument(EditorDocument document)
        {
            _phoneShowsTree = false;
            ApplyLayout();

            _onDocumentShown?.Invoke(document);
        }

        private void RefreshPhoneBarTitle()
        {
            _phoneBarTitle.Text = ActiveDocument?.Title ?? "";
        }

        /// <summary>
        /// Lays the split out for the window: the tree beside the documents on a wide screen, and one of the
        /// two filling the shell on a phone. Only the panes' visibility and widths change, so an editor is
        /// never moved in the DOM - which would tear it down - when the phone switches between them.
        /// </summary>
        private void ApplyLayout()
        {
            // A file explorer's density on a desktop; on a phone the rows are touch targets, so the tree
            // keeps Tesserae's regular density there, wherever it is mounted.
            _tree.Compact(!Theme.IsMobileMode);

            if (_treeOutside)
            {
                _split.LeftIsSmaller(_treeWidth.px(), minLeftSize: 160.px());
                _split.Close();
                _splitter.Collapse();
                _rightColumn.Show();
                _phoneBar.Collapse();
                return;
            }

            if (!Theme.IsMobileMode)
            {
                _split.LeftIsSmaller(_treeWidth.px(), minLeftSize: 160.px());
                _split.Open();
                _splitter.Show();
                _rightColumn.Show();
                _phoneBar.Collapse();
                return;
            }

            _splitter.Collapse();

            // With no document open there is nothing to switch to, so the tree is the page.
            if (_phoneShowsTree || !_showingTabs)
            {
                _split.LeftIsSmaller(100.percent());
                _split.Open();
                _rightColumn.Collapse();
            }
            else
            {
                // A pixel width gives the right pane its flex-grow back, so it fills what the tree leaves.
                _split.LeftIsSmaller(_treeWidth.px(), minLeftSize: 160.px());
                _split.Close();
                _rightColumn.Show();
                RefreshPhoneBarTitle();
                _phoneBar.Show();
            }
        }

        #endregion

        #region URL and layout persistence

        private void ArmMountObserver()
        {
            DomObserver.WhenMounted(_split.Render(), () =>
            {
                _mounted = true;

                if (_layoutKey is object) RestoreLayout();
                if (_urlOpenKey is object) RestoreFromUrl();

                UnsavedChangesGuard.TrackOpenTabs();

                // The phone layout follows the window for as long as the shell is on the page.
                Theme.OnMobileModeChanged += ApplyLayout;
                ApplyLayout();

                DomObserver.WhenRemoved(_split.Render(), () =>
                {
                    _mounted = false;
                    Theme.OnMobileModeChanged -= ApplyLayout;
                    UnsavedChangesGuard.ForgetOpenTabs();
                    ArmMountObserver();
                });
            });
        }

        private void RestoreFromUrl()
        {
            if (_urlRestored || _urlOpenKey is null) return;

            _urlRestored = true;

            var parameters = Router.GetQueryParameters();

            if (_urlViewKey is object && parameters.TryGetValue(_urlViewKey, out var viewId) && !string.IsNullOrEmpty(viewId))
            {
                _pendingViewId = viewId;
                ApplyPendingView();
            }

            if (!parameters.TryGetValue(_urlOpenKey, out var open) || string.IsNullOrEmpty(open)) return;

            // Read before re-opening: each Select below rewrites the query string.
            parameters.TryGetValue(_urlActiveKey, out var active);

            _pendingActive = string.IsNullOrEmpty(active) ? null : active;

            foreach (var id in open.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!_pendingOpen.Contains(id)) _pendingOpen.Add(id);
            }

            OpenPending();
        }

        // Ids the URL named that the catalog has not delivered yet are kept until it does.
        private void OpenPending()
        {
            if (_pendingOpen.Count == 0) return;

            var opened = false;

            foreach (var id in _pendingOpen.ToArray())
            {
                if (!_documents.ContainsKey(id)) continue;

                _pendingOpen.Remove(id);
                Open(GetDocument(id), focus: false);
                opened = true;
            }

            if (!opened) return;

            if (_pendingActive is object && _open.ContainsKey(_pendingActive))
            {
                Select(_pendingActive);
                _pendingActive = null;
            }
        }

        private void UpdateUrl()
        {
            if (_urlOpenKey is null || !_urlRestored) return;

            var ids      = _openOrder.Where(id => _documents.ContainsKey(id)).ToList();
            var activeId = _activeId is object && ids.Contains(_activeId) ? _activeId : null;
            var openKey  = _urlOpenKey;
            var active   = _urlActiveKey;
            var viewKey  = _viewStore is object ? _urlViewKey : null;

            // The view id still waiting for the list to load is written too: re-opening the tabs rewrites
            // the query string several times before the store answers, and each rewrite would erase it.
            var viewId = _activeView?.Id ?? _pendingViewId;

            Router.ReplaceQueryParameters(p =>
            {
                p = ids.Count == 0 ? p.Remove(openKey) : p.With(openKey, string.Join(",", ids));

                if (active is object)
                {
                    p = activeId is object ? p.With(active, activeId) : p.Remove(active);
                }

                if (viewKey is object)
                {
                    p = viewId is object ? p.With(viewKey, viewId) : p.Remove(viewKey);
                }

                return p;
            });
        }

        private void OnSplitResized(int width)
        {
            if (width > 0) _treeWidth = width;

            if (_layoutKey is object && width > 0) window.localStorage.setItem(_layoutKey + ":width", width.ToString());
        }

        private void ScheduleScrollSave()
        {
            if (_layoutKey is null) return;

            clearTimeout(_scrollTimeout);
            _scrollTimeout = setTimeout(_ => window.localStorage.setItem(_layoutKey + ":scroll", _treeScroll.Render().scrollTop.ToString()), SCROLL_SAVE_MS);
        }

        private void SaveLayout()
        {
            if (_layoutKey is null) return;

            var expanded  = string.Join("\n", _expanded.Where(kv => kv.Value).Select(kv => kv.Key));
            var collapsed = string.Join("\n", _expanded.Where(kv => !kv.Value).Select(kv => kv.Key));

            window.localStorage.setItem(_layoutKey + ":expanded",  expanded);
            window.localStorage.setItem(_layoutKey + ":collapsed", collapsed);
        }

        private void RestoreLayout()
        {
            var width = window.localStorage.getItem(_layoutKey + ":width");

            if (int.TryParse(width ?? "", out var pixels) && pixels >= 160)
            {
                _treeWidth = pixels;
                ApplyLayout();
            }

            foreach (var path in Split(window.localStorage.getItem(_layoutKey + ":expanded")))
            {
                _expanded[path] = true;
            }

            foreach (var path in Split(window.localStorage.getItem(_layoutKey + ":collapsed")))
            {
                _expanded[path] = false;
            }

            foreach (var kv in _expanded)
            {
                if (_folderItems.TryGetValue(kv.Key, out var item)) item.Expanded(kv.Value);
            }

            var scroll = window.localStorage.getItem(_layoutKey + ":scroll");

            if (double.TryParse(scroll ?? "", out var scrollTop)) _treeScroll.Render().scrollTop = scrollTop;

            // The view last picked here, unless the URL names one - a shared link should show what it says.
            var view = window.localStorage.getItem(_layoutKey + ":view");

            if (!string.IsNullOrEmpty(view) && _pendingViewId is null && _activeView is null && !UrlNamesView())
            {
                _pendingViewId = view;
                ApplyPendingView();
            }
        }

        private bool UrlNamesView()
        {
            return _urlViewKey is object && Router.GetQueryParameters().TryGetValue(_urlViewKey, out var id) && !string.IsNullOrEmpty(id);
        }

        private void SaveActiveViewToLayout()
        {
            if (_layoutKey is null) return;

            if (_activeView is object)
            {
                window.localStorage.setItem(_layoutKey + ":view", _activeView.Id);
            }
            else
            {
                window.localStorage.removeItem(_layoutKey + ":view");
            }
        }

        private static string[] Split(string joined) => string.IsNullOrEmpty(joined) ? new string[0] : joined.Split('\n');

        #endregion

        private sealed class FolderSpec
        {
            public string        Path;
            public UIcons        Icon;
            public TreeCommand[] Commands;
        }

        /// <summary>
        /// One open tab: the document, its editor or content, and its dirty state. The title is built once
        /// and updated in place, since the pivot has no way to re-render a title.
        /// </summary>
        private sealed class OpenTab
        {
            private readonly MultiEditor           _owner;
            private readonly string                _indicatorId;
            private          Icon                  _titleIcon;
            private          TextBlock             _titleText;
            private          Stack                 _titleRoot;
            private          DocumentHeader        _header;
            private          DocumentSettingsModal _settingsModal;
            private          string                _savedText;
            private          bool                  _bodyDirty;
            private          bool                  _settingsDirty;
            private          string[]              _changedSettings = new string[0];
            private          bool                  _dirty;
            private          bool                  _disposed;
            private          bool        _focusWhenReady;
            private          IComponent  _content;

            public OpenTab(MultiEditor owner, EditorDocument document)
            {
                _owner       = owner;
                Document     = document;
                _indicatorId = TabSaveIndicator.TabId(TAB_KIND, document.Id);

                TabSaveIndicator.OnSave(_indicatorId, SaveAsync);
            }

            public EditorDocument Document { get; private set; }
            public CodeEditor     Editor   { get; private set; }

            // A document is unsaved while either half is: its body (the editor's text, or a Content tab
            // saying so) or its settings. One marker on the tab, two things that can raise it.
            public bool     IsDirty          => _bodyDirty || _settingsDirty;
            public bool     AreSettingsDirty => _settingsDirty;
            public string[] ChangedSettings  => _changedSettings;

            /// <summary>
            /// Focuses the editor, or - while its text is still on its way - the editor that is about to
            /// exist. A tab showing content of its own has nothing to focus and is left to the component.
            /// </summary>
            public void Focus()
            {
                if (Editor is object)
                {
                    Editor.Focus();
                }
                else if (Document.Content is null)
                {
                    _focusWhenReady = true;
                }
            }

            public void Rebind(EditorDocument document)
            {
                Document = document;

                if (_titleText is object) _titleText.Text = document.Title;

                ApplyStatus();
                ApplyTabTooltip();
            }

            public IComponent BuildTitle()
            {
                _titleIcon = Icon(StatusIcon(Document));
                _titleText = TextBlock(Document.Title).NoWrap().Ellipsis().MaxWidth(220.px());

                ApplyStatus();

                _titleRoot = HStack().AlignItemsCenter().Gap(6.px()).PT(6).PB(6).PL(12).PR(12).Id(_indicatorId).Children(_titleIcon, _titleText);

                ApplyTabTooltip();

                return _titleRoot;
            }

            public void ApplyStatus()
            {
                ApplyTabTooltip();

                if (_titleIcon is null) return;

                _titleIcon.SetIcon(StatusIcon(Document));
                _titleIcon.Foreground(StatusColor(Document) ?? "");
            }

            public IComponent BuildContent()
            {
                var body = BuildBody();

                if (Document.Settings is null) return body;

                _header = new DocumentHeader(_owner._settingsText).OnOpenSettings(() => ShowSettings());

                RefreshSummary();
                _header.Changed(_settingsDirty, _changedSettings);

                // The editor grows under the strip; MinHeight(0) because a flex item's automatic minimum is
                // its content's, and Monaco's scroll layer is 16.7 million pixels tall.
                return VStack().S().Children(_header, VStack().WS().Grow().MinHeight(0.px()).Children(body));
            }

            private IComponent BuildBody()
            {
                if (Document.Content is object)
                {
                    var content = Document.Content();

                    _content = content;

                    _owner._onOpened?.Invoke(Document, null);

                    return content;
                }

                _content = Defer(async () =>
                {
                    var text = Document.Load is object ? await Document.Load() : Document.Text;

                    // The tab may have been closed while the text was on its way.
                    if (_disposed) return Raw();

                    _savedText = text ?? "";

                    var editor = MonacoEditor.Editor()
                       .SetText(_savedText)
                       .ReadOnly(Document.ReadOnly || Document.Save is null);

                    if (!string.IsNullOrEmpty(Document.Language))
                    {
                        editor.SetLanguage(Document.Language);
                    }
                    else if (Document.Extension is object)
                    {
                        editor.SetLanguageByExtension(Document.Extension);
                    }

                    editor.OnChanged(() => SetDirty(editor.Text != _savedText));

                    if (Document.Save is object) editor.OnSave(() => SaveAsync());

                    // Monaco answers keys before the shell does, so a focused editor needs its own binding.
                    if (Document.Settings is object) editor.AddCommand(KeyMod.With(KeyMod.CtrlCmd, KeyCode.Comma), () => ShowSettings());

                    _owner._configureEditor?.Invoke(Document, editor);

                    Editor = editor;

                    // Focus asked for before the editor existed, applied once it does - a click on a
                    // document whose text was still loading still lands the caret in it.
                    editor.OnRendered(e =>
                    {
                        if (!_focusWhenReady) return;

                        _focusWhenReady = false;
                        e.Focus();
                    });

                    _owner._onOpened?.Invoke(Document, editor);

                    return editor.S();
                }).S();

                return _content;
            }

            /// <summary>The body half - the editor's text, or a Content tab reporting itself.</summary>
            public void SetDirty(bool dirty)
            {
                if (dirty == _bodyDirty) return;

                _bodyDirty = dirty;

                ApplyDirty();
            }

            /// <summary>The settings half - what the host reports through MarkSettingsDirty.</summary>
            public void SetSettingsDirty(bool dirty, string[] changedSettings)
            {
                var changed = changedSettings ?? new string[0];

                if (dirty == _settingsDirty && SameSettings(changed)) return;

                _settingsDirty   = dirty;
                _changedSettings = dirty ? changed : new string[0];

                ApplyDirty();
            }

            private bool SameSettings(string[] changed)
            {
                if (changed.Length != _changedSettings.Length) return false;

                for (var i = 0; i < changed.Length; i++)
                {
                    if (changed[i] != _changedSettings[i]) return false;
                }

                return true;
            }

            private void ApplyDirty()
            {
                // The summary is re-read before the changed set is applied to it, so a chip shows the pending
                // value and the accent lands on the right chip.
                RefreshSummary();

                _header?.Changed(_settingsDirty, _changedSettings);

                ApplyTabTooltip();

                var dirty = IsDirty;

                if (dirty == _dirty) return;

                _dirty = dirty;

                if (dirty)
                {
                    TabSaveIndicator.MarkDirty(_indicatorId);
                }
                else
                {
                    TabSaveIndicator.MarkClean(_indicatorId);
                }

                _owner._onDirtyChanged?.Invoke(Document, dirty);
            }

            private void RefreshSummary()
            {
                if (_header is null || Document.SettingsSummary is null) return;

                _header.Summary(Document.SettingsSummary());
            }

            /// <summary>
            /// Opens the settings overlay, building it the first time. Both it and the host's form are kept
            /// for as long as the tab is, rather than rebuilt per opening: whatever the form holds - a
            /// half-typed value, a scroll offset - is still there when it comes back, the same way a hidden
            /// tab keeps its editor.
            /// </summary>
            public DocumentSettingsModal ShowSettings()
            {
                if (Document.Settings is null || _disposed) return null;

                if (_settingsModal is null)
                {
                    _settingsModal = new DocumentSettingsModal(
                            Document.SettingsTitle ?? DocumentSettingsText.Of(_owner._settingsText.Title, Document.Title),
                            Document.Settings(),
                            _owner._settingsText.SaveButton)
                       .OnSave(SaveAsync);
                }

                return _settingsModal.Show();
            }

            private void ApplyTabTooltip()
            {
                if (_titleRoot is null) return;

                var unsaved = UnsavedDescription();
                var status  = Document.Status != DocumentStatus.None ? Document.StatusMessage : null;

                _titleRoot.Render().title = (string.IsNullOrEmpty(unsaved) ? null : unsaved) ?? status ?? Document.Id ?? "";
            }

            private string UnsavedDescription()
            {
                if (!IsDirty) return null;

                return DocumentSettingsText.Of(_owner._settingsText.TabTooltip, _bodyDirty, _changedSettings);
            }

            /// <summary>The line the close prompt adds, or null when the host has nothing to say about it.</summary>
            public string UnsavedSummaryLine()
            {
                if (!IsDirty) return null;

                return DocumentSettingsText.Of(_owner._settingsText.ClosePrompt, _bodyDirty, _changedSettings);
            }

            public async Task<bool> SaveAsync()
            {
                if (Document.Save is null || _disposed) return false;

                var text  = Editor?.Text;
                var saved = await Document.Save(text);

                if (!saved) return false;

                // The host's Save persists the code and the settings together, so both halves come clean.
                SetSettingsDirty(false, null);

                if (Editor is object)
                {
                    _savedText = text;
                    SetDirty(Editor.Text != _savedText);
                }
                else
                {
                    SetDirty(false);
                }

                _owner._onSaved?.Invoke(Document);

                return true;
            }

            public void Dispose()
            {
                _disposed = true;

                TabSaveIndicator.Forget(_indicatorId);

                _settingsModal?.Hide();
                _settingsModal = null;

                // The tab is gone for good: a plain removal would only tear the editor down until its next mount.
                Editor?.Dispose();
                Editor = null;

                // The pivot removes a closed tab's title but not its cached content - hiding cached nodes is
                // all it does with them - so the pane would keep this tab's content, live and hidden, for the
                // rest of the session. Taking it out is also what lets a Content tab's component see that it
                // has left the DOM.
                _content?.Render().remove();
                _content = null;
            }
        }
    }
}
