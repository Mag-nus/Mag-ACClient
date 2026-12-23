using System;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The scroll position of a list or a text, in pixels.
    /// </summary>
    // retail: UIElement_Scrollable, with the steps of UIElement_ListBox::InqScrollDelta and UIElement_Text::InqScrollDelta
    public sealed class ScrollState
    {
        private readonly bool isText;
        private int contentSize;
        private int stepSize;

        public ScrollState(bool isText = false)
        {
            this.isText = isText;
        }

        /// <summary>
        /// Can be set past the end while the content is not measured yet, <see cref="Measure"/> brings it back.
        /// </summary>
        public int Offset { get; set; }
        public int ViewSize { get; private set; }
        public int MaxOffset => Math.Max(0, contentSize - ViewSize);
        public bool IsAtEnd => Offset >= MaxOffset;

        /// <param name="step">The height of a text line, or the average size of a list's rows.</param>
        public void Measure(int content, int step, int view)
        {
            contentSize = content;
            stepSize = step;
            ViewSize = view;
            MoveTo(Offset);
        }

        public void MoveTo(int offset) => Offset = Math.Clamp(offset, 0, MaxOffset);

        public void StepBy(int steps) => MoveTo(Offset + steps * Math.Min(stepSize, ViewSize));

        /// <summary>
        /// A page is the whole view for a list, and one line less for a text.
        /// </summary>
        public void PageBy(int pages) => MoveTo(Offset + pages * (isText ? Math.Max(ViewSize - stepSize, stepSize) : ViewSize));

        /// <summary>
        /// Scrolls by the least amount that shows a part of the content.
        /// </summary>
        public void Show(int start, int size)
        {
            if (start < Offset)
                MoveTo(start);
            else if (start + size > Offset + ViewSize)
                MoveTo(start + size - ViewSize);
        }

        /// <summary>
        /// Keeps the same content in view after some was taken off its start.
        /// </summary>
        public void RemoveFromStart(int size)
        {
            contentSize = Math.Max(0, contentSize - size);
            MoveTo(Offset - size);
        }
    }
}
