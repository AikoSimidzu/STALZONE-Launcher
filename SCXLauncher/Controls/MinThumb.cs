using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SCXLauncher.Controls
{
    /// <summary>
    /// Ползунок прокрутки, который не сжимается ниже MinHeight.
    /// Track в WPF считает длину ползунка сам и игнорирует MinHeight,
    /// а раскладка обрезает всё, что выходит за выделенный участок.
    /// Снимаем клип раскладки: минимальная длина остаётся видимой,
    /// центр ползунка совпадает с позицией прокрутки.
    /// </summary>
    public sealed class MinThumb : Thumb
    {
        protected override Geometry? GetLayoutClip(Size layoutSlotSize) => null;
    }
}
