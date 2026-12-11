using static Transpose.Core.dom;

namespace Tesserae.Monaco
{
    /// <summary>
    /// The stylesheet the touch support and the line highlight need, injected the first time an editor is bound.
    /// Every colour is a Tesserae token, so it follows light, dark and a custom theme with no code here.
    /// </summary>
    internal static class TouchStyles
    {
        private const string STYLE_ID = "tssm-touch-styles";

        internal const string Bar           = "tssm-touch-bar";
        internal const string LineHighlight = "tssm-line-highlight";
        internal const string LineMarker    = "tssm-line-highlight-gutter";

        internal static void Ensure()
        {
            if (document.getElementById(STYLE_ID) != null) return;

            var style = document.createElement("style");

            style.id          = STYLE_ID;
            style.textContent =
                // The bar over a touch selection: a small raised strip in the popup colours, like the operating
                // system's own copy callout. Above the hover (z-index 50 in Monaco's overflow host).
                "." + Bar + " { display: flex; gap: 2px; padding: 3px; border-radius: 8px; z-index: 60;" +
                    " background: var(--tss-default-background-color); color: var(--tss-default-foreground-color);" +
                    " border: 1px solid var(--tss-default-border-color); box-shadow: var(--tss-box-shadow);" +
                    " white-space: nowrap; user-select: none; -webkit-user-select: none; touch-action: manipulation; }" +
                "." + Bar + " .tss-btn { min-height: 36px; padding: 0 10px; margin: 0; }" +

                // Lines a host highlighted - a permalink's target - in the selection colour, and marked in the gutter.
                "." + LineHighlight + " { background: var(--tss-primary-background-color-transparent); }" +
                "." + LineMarker + " { background: var(--tss-primary-background-color); width: 3px !important; margin-left: 3px; }" +

                // iOS Safari zooms the page into any focused field whose text is under 16px, and Monaco's hidden
                // textarea carries the editor's font size (12px here). The textarea is transparent, so its size is
                // never seen; the zoom is. Scoped to WebKit on iOS by a property only it supports.
                "@supports (-webkit-touch-callout: none) { .monaco-editor textarea.inputarea { font-size: 16px !important; } }";

            document.head.appendChild(style);
        }
    }
}
