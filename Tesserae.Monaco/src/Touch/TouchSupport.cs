using System;
using System.Collections.Generic;
using Transpose;
using Tesserae;
using static Transpose.Core.dom;

namespace Tesserae.Monaco
{
    /// <summary>
    /// What one editor does with a finger, beyond what Monaco does itself.
    ///
    /// Monaco's touch handling (<c>base/browser/touch.js</c>, <c>pointerHandler.js</c>) turns touch events into
    /// three gesture events dispatched on the text layer: a tap moves the caret (a second one selects a word), a
    /// pan scrolls the editor with momentum, and a hold of 700ms opens the context menu. It cancels the native
    /// touch events while it does, so the page never sees them. What that leaves a phone user without, each
    /// measured in Chromium's device emulation:
    ///
    /// - <b>The page cannot be scrolled from the editor.</b> A pan past the editor's edge goes nowhere, and an
    ///   auto-height editor - which has nothing of its own to scroll - swallows every vertical pan.
    /// - <b>There is no way to select by touch</b> beyond a double tap on one word, and nothing to copy with:
    ///   Monaco draws its own selection, so the operating system's copy menu never appears.
    /// - <b>A pinch does nothing</b>: the page zoom is cancelled with everything else.
    /// - <b>A read-only editor raises the soft keyboard</b> on a tap, because the caret's input element is
    ///   still an editable one.
    ///
    /// The fix intercepts Monaco's own gesture events rather than re-implementing gesture recognition: they are
    /// dispatched on the text layer, which is inside the editor's DOM node, so a <b>capture-phase</b> listener
    /// on that node sees each one first and can stop it (the events do not bubble, but capture still runs). A
    /// pan is applied here instead of by Monaco - the same scroll, but the part the editor could not use is
    /// known and handed to the scrollable ancestor. Selection and pinch need the raw touch events too, also in
    /// capture on the same node, and both stop Monaco's pan while they run.
    ///
    /// Everything is driven by touch input only. A mouse never reaches any of it, so desktop behaviour is
    /// untouched; a pen is left to Monaco, which selects with it.
    /// </summary>
    internal sealed class TouchSupport
    {
        // Monaco's gesture event names (base/browser/touch.js, EventType).
        private const string GESTURE_TAP          = "-monaco-gesturetap";
        private const string GESTURE_CHANGE       = "-monaco-gesturechange";
        private const string GESTURE_CONTEXT_MENU = "-monaco-gesturecontextmenu";

        // Shorter than Monaco's 700ms context-menu hold, so the selection starts first.
        private const int    LONG_PRESS_MS     = 450;
        private const double MOVE_TOLERANCE_PX = 10;
        private const double EDGE_SCROLL_PX    = 28;
        private const int    EDGE_SCROLL_MS    = 40;

        private enum Mode { None, Selecting, SelectingLines, Pinching, Finished }

        private readonly IStandaloneCodeEditor _editor;
        private readonly HTMLElement           _node;
        private readonly DisposableBag         _disposables;

        private readonly List<Action<LineNumberClick>> _lineHandlers = new List<Action<LineNumberClick>>();

        private Mode     _mode;
        private bool     _isPen;
        private double   _startX, _startY, _lastX, _lastY;
        private double   _holdTimer;
        private double   _edgeTimer;
        private Position _anchorStart, _anchorEnd;
        private int      _anchorLine;
        private string   _selectionAtStart;
        private bool     _touchActive;
        private double   _pinchDistance, _pinchFontSize, _pendingFontSize;
        private bool     _fontFramePending;
        private int      _panAxis;       // 0 undecided, 1 vertical, 2 horizontal
        private double   _panTotalX, _panTotalY;
        private int      _lastClickedLine;
        private bool     _lineSubscriptionAdded;
        private TouchActionBar _bar;
        private bool           _watchingOutside;
        private readonly Action<Event> _onPointerDownAnywhere;

        internal TouchSupport(IStandaloneCodeEditor editor, DisposableBag disposables)
        {
            _editor      = editor;
            _node        = editor.getDomNode();
            _disposables = disposables;

            _onPointerDownAnywhere = OnPointerDownAnywhere;

            if (_node is null) return;

            TouchStyles.Ensure();

            Listen("pointerdown",        e => _isPen = e.As<PointerEvent>().pointerType == "pen", passive: true);
            Listen("touchstart",         OnTouchStart,  passive: true);
            Listen("touchmove",          OnTouchMove,   passive: false);
            Listen("touchend",           OnTouchEnd,    passive: true);
            Listen("touchcancel",        OnTouchEnd,    passive: true);
            Listen(GESTURE_CHANGE,       OnGestureChange,      passive: false);
            Listen(GESTURE_TAP,          OnGestureTap,         passive: false);
            Listen(GESTURE_CONTEXT_MENU, OnGestureContextMenu, passive: false);

            _disposables.Add(editor.onDidChangeConfiguration(ApplyKeyboardPolicy));
            _disposables.Add(editor.onDidChangeCursorSelection(_ => OnSelectionChanged()));
            _disposables.Add(editor.onDidChangeModelContent(_ => HideBar()));

            _disposables.Add(() =>
            {
                CancelHold();
                StopEdgeScroll();
                HideBar();
            });

            ApplyKeyboardPolicy();
        }

        /// <summary>The behaviours in force. Read on every gesture, so a change applies to the next one.</summary>
        internal TouchOptions Options { get; set; } = TouchOptions.Default();

        /// <summary>Whether the bar offers "Info" (Monaco's hover at the selection) - true when a hover provider is wired.</summary>
        internal Func<bool> OffersInfo { get; set; }

        private void Listen(string type, Action<Event> handler, bool passive)
        {
            _node.addEventListener(type, handler, new AddEventListenerOptions { capture = true, passive = passive });
            _disposables.Add(() => _node.removeEventListener(type, handler, true));
        }

        #region Raw touch events

        private void OnTouchStart(Event e)
        {
            var touches = e.As<TouchEvent>().touches;

            _touchActive = true;

            if (touches.length >= 2)
            {
                CancelHold();
                StopEdgeScroll();

                if (Options.PinchToZoom && _mode != Mode.Selecting && _mode != Mode.SelectingLines) BeginPinch(touches);

                return;
            }

            // A fresh gesture: whatever the last one suppressed is over.
            _mode             = Mode.None;
            _panAxis          = 0;
            _panTotalX        = 0;
            _panTotalY        = 0;
            _startX           = _lastX = touches[0].clientX;
            _startY           = _lastY = touches[0].clientY;
            _selectionAtStart = SelectionKey();

            HideBar();

            if (_isPen || !Options.LongPressToSelect) return;

            CancelHold();
            _holdTimer = window.setTimeout(_ => BeginSelection(), LONG_PRESS_MS);
        }

        private void OnTouchMove(Event e)
        {
            var touches = e.As<TouchEvent>().touches;

            if (_mode == Mode.Pinching)
            {
                // The page would pinch-zoom from a touch that began on the gutter, which Monaco does not cancel.
                e.preventDefault();

                if (touches.length >= 2) UpdatePinch(touches);

                return;
            }

            if (touches.length == 0) return;

            _lastX = touches[0].clientX;
            _lastY = touches[0].clientY;

            if (_mode == Mode.Selecting || _mode == Mode.SelectingLines)
            {
                // Monaco cancels a move that started on the text, but not one that started on the gutter, which
                // would scroll the page under the finger.
                e.preventDefault();
                UpdateSelection();

                return;
            }

            if (_holdTimer != 0 && (Math.Abs(_lastX - _startX) > MOVE_TOLERANCE_PX || Math.Abs(_lastY - _startY) > MOVE_TOLERANCE_PX))
            {
                CancelHold();
            }
        }

        private void OnTouchEnd(Event e)
        {
            var remaining = e.As<TouchEvent>().touches.length;

            CancelHold();

            if (_mode == Mode.Pinching)
            {
                // The finger still down must neither pan nor tap when it lifts.
                if (remaining < 2) _mode = Mode.Finished;

                return;
            }

            if (_mode == Mode.Selecting || _mode == Mode.SelectingLines)
            {
                var lines = _mode == Mode.SelectingLines;

                StopEdgeScroll();

                // Swallows the context menu Monaco opens for a long hold, and the momentum it starts for a drag.
                _mode = Mode.Finished;

                if (lines)
                {
                    var selection = _editor.getSelection();

                    if (selection is object) RaiseLines(Selections.ToRange(selection).startLineNumber, LastSelectedLine(selection), extended: true, byTouch: true);
                }

                ShowBar();

                return;
            }

            if (remaining > 0) return;

            // Monaco answers the tap from its own touchend listener on the document, after this one: a double tap
            // selects a word there. Look once it has.
            window.setTimeout(_ =>
            {
                _touchActive = false;

                if (SelectionKey() != _selectionAtStart && HasSelection()) ShowBar();
            }, 0);
        }

        #endregion

        #region Monaco's gesture events

        private void OnGestureChange(Event e)
        {
            if (_mode != Mode.None)
            {
                // Selecting, pinching, or the tail (momentum included) of a gesture that did one of those.
                e.stopPropagation();

                return;
            }

            // A pen pans to select in Monaco; a finger is the only thing applied here.
            if (_isPen || !Options.ScrollChaining) return;

            e.stopPropagation();

            var gesture = e.As<IGestureEvent>();

            ScrollBy(-gesture.translationX, -gesture.translationY);
        }

        private void OnGestureTap(Event e)
        {
            if (_mode == Mode.Finished) e.stopPropagation();
        }

        private void OnGestureContextMenu(Event e)
        {
            if (_mode == Mode.Finished) e.stopPropagation();
        }

        #endregion

        #region Scrolling, and handing the rest to the page

        /// <summary>
        /// Scrolls the editor by a pan's movement and passes on what it could not use. Monaco's own handler does
        /// the first half (<c>deltaScrollNow</c>); doing it here is what tells the part the editor clamped away.
        /// Only the pan's main axis is passed on - a vertical swipe with a sideways wobble does not nudge the page
        /// sideways - and the axis is settled once per gesture, like the browser's own scroll rails.
        /// </summary>
        private void ScrollBy(double dx, double dy)
        {
            var top  = _editor.getScrollTop();
            var left = _editor.getScrollLeft();

            _editor.setScrollPosition(new ScrollPositionChange { scrollTop = top + dy, scrollLeft = left + dx }, 1);

            var restX = (left + dx) - _editor.getScrollLeft();
            var restY = (top + dy) - _editor.getScrollTop();

            _panTotalX += Math.Abs(dx);
            _panTotalY += Math.Abs(dy);

            if (_panAxis == 0 && _panTotalX + _panTotalY > 6) _panAxis = _panTotalY >= _panTotalX ? 1 : 2;

            if (_panAxis == 1 && Math.Abs(restY) >= 0.5) ScrollAncestor(vertical: true,  restY);
            if (_panAxis == 2 && Math.Abs(restX) >= 0.5) ScrollAncestor(vertical: false, restX);
        }

        private void ScrollAncestor(bool vertical, double delta)
        {
            var element = _node.parentElement;

            while (element != null)
            {
                if (CanScroll(element, vertical, delta, requireOverflow: true)) break;

                element = element.parentElement;
            }

            if (element is null)
            {
                var root = document.scrollingElement.As<HTMLElement>();

                if (root is null || !CanScroll(root, vertical, delta, requireOverflow: false)) return;

                element = root;
            }

            if (vertical) element.scrollTop  += delta;
            else          element.scrollLeft += delta;
        }

        private static bool CanScroll(HTMLElement element, bool vertical, double delta, bool requireOverflow)
        {
            if (requireOverflow)
            {
                var style    = window.getComputedStyle(element);
                var overflow = vertical ? style.overflowY : style.overflowX;

                if (overflow != "auto" && overflow != "scroll" && overflow != "overlay") return false;
            }

            var position = vertical ? element.scrollTop : element.scrollLeft;
            var max      = vertical ? element.scrollHeight - element.clientHeight : element.scrollWidth - element.clientWidth;

            return delta < 0 ? position > 0 : position < max - 0.5;
        }

        #endregion

        #region Press-and-hold selection

        private void BeginSelection()
        {
            _holdTimer = 0;

            if (_mode != Mode.None) return;

            var target = TargetAt(_lastX, _lastY);

            if (target is null || target.position is null) return;

            var model = _editor.getModel();

            if (model is null) return;

            var type = (MouseTargetType)target.type;

            if (type == MouseTargetType.GutterLineNumbers || type == MouseTargetType.GutterLineDecorations || type == MouseTargetType.GutterGlyphMargin)
            {
                _mode       = Mode.SelectingLines;
                _anchorLine = target.position.lineNumber;

                SelectLines(_anchorLine, _anchorLine);
            }
            else if (type == MouseTargetType.Content || type == MouseTargetType.ContentEmpty)
            {
                _mode = Mode.Selecting;

                var position = target.position;
                var word     = model.getWordAtPosition(position);

                _anchorStart = word is object ? new Position { lineNumber = position.lineNumber, column = word.startColumn } : position;
                _anchorEnd   = word is object ? new Position { lineNumber = position.lineNumber, column = word.endColumn }   : position;

                _editor.setSelection(Selection(_anchorStart, _anchorEnd));
            }
            else
            {
                return;
            }

            _edgeTimer = window.setInterval(_ => ScrollAtEdge(), EDGE_SCROLL_MS);
        }

        private void UpdateSelection()
        {
            if (_mode == Mode.SelectingLines)
            {
                var line = LineAt(_lastY);

                if (line > 0) SelectLines(_anchorLine, line);

                return;
            }

            var target = TargetAt(_lastX, _lastY);

            if (target is null || target.position is null) return;

            var position = target.position;

            if (Before(position, _anchorStart))
            {
                _editor.setSelection(Selection(_anchorEnd, position));
            }
            else if (Before(_anchorEnd, position))
            {
                _editor.setSelection(Selection(_anchorStart, position));
            }
            else
            {
                _editor.setSelection(Selection(_anchorStart, _anchorEnd));
            }
        }

        // Holding the finger near the top or bottom edge scrolls on, so a selection can grow past the view.
        private void ScrollAtEdge()
        {
            if (_mode != Mode.Selecting && _mode != Mode.SelectingLines) return;

            var rect = _node.getBoundingClientRect().As<DOMRect>();
            var step = _editor.getNumberOption(MonacoApi.editor.EditorOption.lineHeight) / 2;

            if      (_lastY < rect.top + EDGE_SCROLL_PX)    _editor.setScrollTop(_editor.getScrollTop() - step);
            else if (_lastY > rect.bottom - EDGE_SCROLL_PX) _editor.setScrollTop(_editor.getScrollTop() + step);
            else return;

            UpdateSelection();
        }

        private void SelectLines(int a, int b)
        {
            var first = Math.Min(a, b);
            var last  = Math.Max(a, b);
            var model = _editor.getModel();
            var count = model.getLineCount();

            var end = last < count
                ? new Position { lineNumber = last + 1, column = 1 }
                : new Position { lineNumber = last, column = model.getLineContent(last).Length + 1 };

            var start = new Position { lineNumber = first, column = 1 };

            _editor.setSelection(b < a ? Selection(end, start) : Selection(start, end));
        }

        // A whole-line selection ends at column 1 of the line after it, which is not a line it selected.
        private static int LastSelectedLine(TextSelection selection)
        {
            var range = Selections.ToRange(selection);

            return range.endColumn == 1 && range.endLineNumber > range.startLineNumber ? range.endLineNumber - 1 : range.endLineNumber;
        }

        private int LineAt(double clientY)
        {
            var rect   = _node.getBoundingClientRect().As<DOMRect>();
            var layout = _editor.getLayoutInfo();
            var target = TargetAt(rect.left + layout.contentLeft + 1, clientY);

            return target?.position is object ? target.position.lineNumber : 0;
        }

        // The finger can leave the editor while it drags; the target is read at the nearest point still inside it.
        private IMouseTarget TargetAt(double clientX, double clientY)
        {
            var rect = _node.getBoundingClientRect().As<DOMRect>();
            var x    = Math.Max(rect.left + 1, Math.Min(rect.right - 2, clientX));
            var y    = Math.Max(rect.top + 1, Math.Min(rect.bottom - 2, clientY));

            return _editor.getTargetAtClientPoint(x, y);
        }

        private static bool Before(Position a, Position b)
            => a.lineNumber < b.lineNumber || (a.lineNumber == b.lineNumber && a.column < b.column);

        private static TextSelection Selection(Position anchor, Position active) => new TextSelection
        {
            selectionStartLineNumber = anchor.lineNumber,
            selectionStartColumn     = anchor.column,
            positionLineNumber       = active.lineNumber,
            positionColumn           = active.column
        };

        private void CancelHold()
        {
            if (_holdTimer != 0) window.clearTimeout(_holdTimer);

            _holdTimer = 0;
        }

        private void StopEdgeScroll()
        {
            if (_edgeTimer != 0) window.clearInterval(_edgeTimer);

            _edgeTimer = 0;
        }

        #endregion

        #region Pinch

        private void BeginPinch(TouchList touches)
        {
            _mode          = Mode.Pinching;
            _pinchDistance = Distance(touches);
            _pinchFontSize = _editor.getNumberOption(MonacoApi.editor.EditorOption.fontSize);
        }

        private void UpdatePinch(TouchList touches)
        {
            if (_pinchDistance <= 0) return;

            var size = _pinchFontSize * Distance(touches) / _pinchDistance;

            size = Math.Max(Options.MinFontSize, Math.Min(Options.MaxFontSize, Math.Round(size * 2) / 2));

            _pendingFontSize = size;

            if (_fontFramePending) return;

            // A relayout per frame at most: every touchmove would re-measure the whole editor.
            _fontFramePending = true;

            window.requestAnimationFrame(_ =>
            {
                _fontFramePending = false;

                if (_pendingFontSize == _editor.getNumberOption(MonacoApi.editor.EditorOption.fontSize)) return;

                _editor.updateOptions(new EditorOptions { fontSize = _pendingFontSize });
                Options.OnFontSizeChanged?.Invoke(_pendingFontSize);
            });
        }

        private static double Distance(TouchList touches)
        {
            var dx = touches[0].clientX - touches[1].clientX;
            var dy = touches[0].clientY - touches[1].clientY;

            return Math.Sqrt(dx * dx + dy * dy);
        }

        #endregion

        #region The action bar

        private void ShowBar()
        {
            if (!Options.ActionBar || !HasSelection()) return;

            var readOnly    = ((IBoolOptions)_editor).getOption(MonacoApi.editor.EditorOption.readOnly);
            var contextMenu = ((IBoolOptions)_editor).getOption(MonacoApi.editor.EditorOption.contextmenu);

            _bar = _bar ?? new TouchActionBar(_editor);
            _bar.Show(editable: !readOnly, info: OffersInfo?.Invoke() == true, menu: contextMenu);

            if (!_watchingOutside)
            {
                _watchingOutside = true;
                document.addEventListener("pointerdown", _onPointerDownAnywhere, true);
            }
        }

        private void HideBar()
        {
            _bar?.Hide();

            if (_watchingOutside)
            {
                _watchingOutside = false;
                document.removeEventListener("pointerdown", _onPointerDownAnywhere, true);
            }
        }

        // A touch anywhere but this editor and its bar puts the bar away, as the system's own callout does - another
        // editor, the page, a button. Listened for only while the bar is up.
        private void OnPointerDownAnywhere(Event e)
        {
            var target = e.target.As<Node>();

            if (target is null || _node.contains(target) || (_bar is object && _bar.Element.contains(target))) return;

            HideBar();
        }

        // The bar belongs to a touch selection: a selection the keyboard or a mouse changes takes it away.
        private void OnSelectionChanged()
        {
            if (_bar is null || !_bar.IsShown) return;

            if (!HasSelection())
            {
                HideBar();

                return;
            }

            if (_bar.IsActing) return;

            if (_mode == Mode.None && !_touchActive) HideBar();
            else _bar.Reposition();
        }

        private bool HasSelection()
        {
            var selection = _editor.getSelection();

            return selection is object && (selection.selectionStartLineNumber != selection.positionLineNumber || selection.selectionStartColumn != selection.positionColumn);
        }

        private string SelectionKey()
        {
            var s = _editor.getSelection();

            return s is null ? "" : s.selectionStartLineNumber + ":" + s.selectionStartColumn + ":" + s.positionLineNumber + ":" + s.positionColumn;
        }

        #endregion

        #region Read-only and the soft keyboard

        /// <summary>
        /// A read-only editor still focuses an editable element on a tap - Monaco's <c>EditContext</c> node, or its
        /// textarea, which it only marks <c>readonly</c> when <c>domReadOnly</c> is also set - so a phone raises the
        /// keyboard over text nobody can type into. <c>inputmode="none"</c> keeps it down on both, and
        /// <c>virtualkeyboardpolicy="manual"</c> is Chromium's switch for an <c>EditContext</c> element.
        /// </summary>
        private void ApplyKeyboardPolicy()
        {
            var readOnly = ((IBoolOptions)_editor).getOption(MonacoApi.editor.EditorOption.readOnly);
            var inputs   = _node.querySelectorAll(".native-edit-context, textarea.inputarea, textarea.ime-text-area");

            for (var i = 0; i < inputs.length; i++)
            {
                var input = inputs[i].As<HTMLElement>();

                if (readOnly)
                {
                    input.setAttribute("inputmode", "none");
                    input.setAttribute("virtualkeyboardpolicy", "manual");
                }
                else
                {
                    input.removeAttribute("inputmode");
                    input.removeAttribute("virtualkeyboardpolicy");
                }
            }
        }

        #endregion

        #region Line numbers

        /// <summary>
        /// Reports clicks on the line numbers. A tap on them already reaches Monaco as a mouse down (Monaco does
        /// not cancel touches outside the text layer), so one subscription covers mouse, pen and finger; a
        /// press-and-drag down them by touch is reported from <see cref="OnTouchEnd"/>.
        /// </summary>
        internal void OnLineNumberClick(Action<LineNumberClick> handler)
        {
            if (handler is null) return;

            _lineHandlers.Add(handler);

            if (_lineSubscriptionAdded) return;

            _lineSubscriptionAdded = true;

            _disposables.Add(_editor.onMouseDown(e =>
            {
                if (e.target is null || e.target.type != (int)MouseTargetType.GutterLineNumbers || e.target.position is null) return;

                var line     = e.target.position.lineNumber;
                var extended = e.@event.shiftKey && _lastClickedLine > 0;

                RaiseLines(extended ? _lastClickedLine : line, line, extended, byTouch: _touchActive);
            }));

            _disposables.Add(() => _lineHandlers.Clear());
        }

        private void RaiseLines(int from, int to, bool extended, bool byTouch)
        {
            if (!extended) _lastClickedLine = from;

            var click = new LineNumberClick(from, to, extended && from != to, byTouch);

            foreach (var handler in _lineHandlers.ToArray()) handler(click);
        }

        #endregion
    }

    /// <summary>The fields Monaco adds to its gesture events (<c>base/browser/touch.js</c>, <c>GestureEvent</c>).</summary>
    [External]
    [Convention(Notation.None)]
    internal interface IGestureEvent
    {
        double translationX { get; }
        double translationY { get; }
        double pageX { get; }
        double pageY { get; }
        int    tapCount { get; }
    }
}
