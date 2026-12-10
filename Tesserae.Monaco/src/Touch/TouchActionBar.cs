using System;
using Transpose;
using Tesserae;
using static Transpose.Core.dom;
using static Tesserae.UI;

namespace Tesserae.Monaco
{
    /// <summary>
    /// The bar shown above a selection made by touch: Copy and Select all, Cut and Paste when the editor is
    /// editable, Info when a hover provider is wired, and the editor's own context menu when it has one.
    ///
    /// It stands in for the operating system's copy callout, which never appears over Monaco: the selection is
    /// drawn by Monaco, not by the browser. It is a Monaco content widget anchored to the selection's start, so it
    /// scrolls with the text and is placed above it (below, when there is no room), and it renders into the
    /// shared overflow host, so a clipping ancestor does not cut it off. Built from Tesserae buttons, so it follows
    /// the theme.
    /// </summary>
    internal sealed class TouchActionBar
    {
        private const string WIDGET_ID = "tssm.touchActionBar";

        private readonly IStandaloneCodeEditor _editor;
        private readonly HTMLElement           _root;
        private readonly Button                _cut, _paste, _info, _menu;
        private readonly ContentWidget         _widget;
        private          bool                  _added;

        internal TouchActionBar(IStandaloneCodeEditor editor)
        {
            _editor = editor;

            var copy      = Button(TouchText.Copy).OnClick(() => Run(CopyAsync(cut: false)));
            var selectAll = Button(TouchText.SelectAll).OnClick(SelectAll);

            _cut   = Button(TouchText.Cut).OnClick(() => Run(CopyAsync(cut: true)));
            _paste = Button(TouchText.Paste).OnClick(() => Run(PasteAsync()));
            _info  = Button(TouchText.Info).OnClick(() => Trigger("editor.action.showHover"));
            _menu  = Button().SetIcon(UIcons.MenuDots).OnClick(() => Trigger("editor.action.showContextMenu"));
            _menu.Render().setAttribute("aria-label", TouchText.More);

            _root           = document.createElement("div").As<HTMLElement>();
            _root.className = TouchStyles.Bar;
            _root.setAttribute("role", "toolbar");

            foreach (var button in new IComponent[] { _cut, copy, _paste, selectAll, _info, _menu })
            {
                _root.appendChild(button.Render());
            }

            // A tap on a button must not take the focus from the editor: that would close the soft keyboard of an
            // editor being typed into, and blur the selection the bar acts on.
            _root.addEventListener("pointerdown", e => e.preventDefault());
            _root.addEventListener("mousedown",   e => e.preventDefault());

            _widget = new ContentWidget(WIDGET_ID, _root, null)
            {
                Preferences         = new[] { ContentWidgetPosition.Above, ContentWidgetPosition.Below },
                AllowEditorOverflow = true
            };
        }

        internal bool IsShown => _added;

        /// <summary>The bar's element, for telling a touch on it from a touch elsewhere.</summary>
        internal HTMLElement Element => _root;

        /// <summary>True while one of the bar's own actions changes the selection, which must not dismiss it.</summary>
        internal bool IsActing { get; private set; }

        internal void Show(bool editable, bool info, bool menu)
        {
            Toggle(_cut,   editable);
            Toggle(_paste, editable);
            Toggle(_info,  info);
            Toggle(_menu,  menu);

            _widget.Position = Anchor();

            if (_added)
            {
                _editor.layoutContentWidget(_widget.Descriptor());
            }
            else
            {
                _editor.addContentWidget(_widget.Descriptor());
                _added = true;
            }
        }

        internal void Reposition()
        {
            if (!_added) return;

            _widget.Position = Anchor();
            _editor.layoutContentWidget(_widget.Descriptor());
        }

        internal void Hide()
        {
            if (!_added) return;

            _added = false;
            _editor.removeContentWidget(_widget.Descriptor());
        }

        private Position Anchor()
        {
            var range = Selections.ToRange(_editor.getSelection());

            return range is null ? null : new Position { lineNumber = range.startLineNumber, column = range.startColumn };
        }

        private static void Toggle(Button button, bool visible)
        {
            if (visible) button.Show();
            else         button.Collapse();
        }

        private string SelectedText()
        {
            var range = Selections.ToRange(_editor.getSelection());

            return range is null ? "" : _editor.getModel().getValueInRange(range);
        }

        private async System.Threading.Tasks.Task CopyAsync(bool cut)
        {
            var text = SelectedText();

            if (text.Length == 0) return;

            await navigator.clipboard.writeText(text).ToTask();

            if (cut) Replace("");

            Hide();
        }

        private async System.Threading.Tasks.Task PasteAsync()
        {
            var text = await navigator.clipboard.readText().ToTask();

            Replace(text ?? "");
            Hide();
        }

        private void Replace(string text)
        {
            var range = Selections.ToRange(_editor.getSelection());

            if (range is null) return;

            _editor.pushUndoStop();
            _editor.executeEdits("tssm-touch", new[] { new TextEdit { range = range, text = text } });
            _editor.pushUndoStop();
        }

        private void SelectAll()
        {
            IsActing = true;
            _editor.setSelection(_editor.getModel().getFullModelRange());
            IsActing = false;

            Reposition();
        }

        private void Trigger(string action)
        {
            Hide();
            _editor.trigger("touch", action, null);
        }

        private static void Run(System.Threading.Tasks.Task task) => task.FireAndForget();
    }
}
