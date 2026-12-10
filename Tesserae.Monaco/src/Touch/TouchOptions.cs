using System;

namespace Tesserae.Monaco
{
    /// <summary>
    /// How an editor answers a finger. Every behaviour is on by default and only ever reacts to touch
    /// input, so a desktop with a mouse sees no difference; turn one off when a host has its own answer
    /// for the same gesture.
    ///
    /// Monaco handles touch itself only as far as a tap (move the caret), a double tap (select a word) and
    /// a one-finger pan (scroll the editor). These fill in what a phone user expects on top of that.
    /// </summary>
    public sealed class TouchOptions
    {
        /// <summary>
        /// A pan that reaches the editor's edge keeps going and scrolls the page around it, momentum
        /// included. Without it Monaco swallows the pan, so a page whose visible part is an editor - or
        /// an auto-height editor, which has nothing of its own to scroll - cannot be scrolled from it.
        /// </summary>
        public bool ScrollChaining { get; set; } = true;

        /// <summary>
        /// Press and hold selects the word under the finger, and dragging without lifting extends the
        /// selection (whole lines when the press started on the line numbers). Monaco has no touch
        /// selection of its own beyond a double tap.
        /// </summary>
        public bool LongPressToSelect { get; set; } = true;

        /// <summary>
        /// A small bar of actions - Copy, Select all, and Cut and Paste in an editable editor - shown above
        /// a selection made by touch. The operating system's own copy menu never appears for Monaco, which
        /// draws its selection itself.
        /// </summary>
        public bool ActionBar { get; set; } = true;

        /// <summary>Two fingers change the editor's font size. Without it a pinch on the editor does nothing.</summary>
        public bool PinchToZoom { get; set; } = true;

        /// <summary>The smallest font size a pinch reaches, in pixels.</summary>
        public double MinFontSize { get; set; } = 8;

        /// <summary>The largest font size a pinch reaches, in pixels.</summary>
        public double MaxFontSize { get; set; } = 32;

        /// <summary>Raised after a pinch changed the font size, with the new size.</summary>
        public Action<double> OnFontSizeChanged { get; set; }

        /// <summary>Every behaviour on.</summary>
        public static TouchOptions Default() => new TouchOptions();

        /// <summary>Every behaviour off: the editor handles touch exactly as Monaco does.</summary>
        public static TouchOptions None() => new TouchOptions
        {
            ScrollChaining    = false,
            LongPressToSelect = false,
            ActionBar         = false,
            PinchToZoom       = false
        };
    }

    /// <summary>
    /// A click or tap on the line numbers - or, by touch, a press-and-drag down them - naming the lines it
    /// chose. <see cref="FromLine"/> is never after <see cref="ToLine"/>.
    ///
    /// Shaped for line permalinks: a single line is <c>#L12</c>, a range <c>#L12-L20</c>.
    /// </summary>
    public sealed class LineNumberClick
    {
        public LineNumberClick(int fromLine, int toLine, bool extended, bool byTouch)
        {
            FromLine = Math.Min(fromLine, toLine);
            ToLine   = Math.Max(fromLine, toLine);
            Extended = extended;
            ByTouch  = byTouch;
        }

        /// <summary>The first line chosen.</summary>
        public int FromLine { get; }

        /// <summary>The last line chosen - equal to <see cref="FromLine"/> for a single line.</summary>
        public int ToLine { get; }

        /// <summary>
        /// Whether the range grew from an earlier click: Shift held with the mouse, or a drag down the
        /// line numbers by touch.
        /// </summary>
        public bool Extended { get; }

        /// <summary>Whether a finger chose the lines rather than a mouse or a pen.</summary>
        public bool ByTouch { get; }

        /// <summary>Whether more than one line was chosen.</summary>
        public bool IsRange => ToLine > FromLine;
    }

    /// <summary>The words on the bar shown over a touch selection, for a host that translates.</summary>
    public static class TouchText
    {
        public static string Copy      { get; set; } = "Copy";
        public static string Cut       { get; set; } = "Cut";
        public static string Paste     { get; set; } = "Paste";
        public static string SelectAll { get; set; } = "Select all";
        public static string Info      { get; set; } = "Info";
        public static string More      { get; set; } = "More actions";
    }
}
