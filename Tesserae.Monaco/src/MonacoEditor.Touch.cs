using static Transpose.Core.dom;

namespace Tesserae.Monaco
{
    public static partial class MonacoEditor
    {
        /// <summary>
        /// Whether the primary pointer is coarse - a finger rather than a mouse or a trackpad. A tablet with a
        /// keyboard and trackpad attached answers false. Read live, so it follows a device that changes.
        /// </summary>
        public static bool IsCoarsePointer => window.matchMedia("(pointer: coarse)").matches;

        /// <summary>Whether the primary pointer cannot hover, so nothing appears on hover (folding chevrons, tooltips).</summary>
        public static bool HasNoHover => window.matchMedia("(hover: none)").matches;

        /// <summary>Whether the device has a touch screen at all, whatever its primary pointer.</summary>
        public static bool IsTouchDevice => navigator.maxTouchPoints > 0;
    }
}
