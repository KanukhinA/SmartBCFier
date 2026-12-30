using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Bcfier.Themes
{
    /// <summary>
    /// Горизонтальная WrapPanel, которая распределяет оставшееся свободное место каждой строки
    /// поровну между элементами этой строки, чтобы текстбоксы заполняли доступную ширину.
    /// </summary>
    public class StretchWrapPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            double maxWidth = double.IsInfinity(availableSize.Width)
                ? double.PositiveInfinity
                : Math.Max(0, availableSize.Width);

            double curLineWidth = 0;
            double curLineHeight = 0;
            double totalWidth = 0;
            double totalHeight = 0;

            var childConstraint = new Size(maxWidth, double.PositiveInfinity);

            foreach (UIElement child in InternalChildren)
            {
                if (child == null || child.Visibility == Visibility.Collapsed)
                    continue;

                child.Measure(childConstraint);
                Size sz = child.DesiredSize;

                if (curLineWidth > 0 && curLineWidth + sz.Width > maxWidth)
                {
                    totalWidth = Math.Max(totalWidth, curLineWidth);
                    totalHeight += curLineHeight;
                    curLineWidth = sz.Width;
                    curLineHeight = sz.Height;
                }
                else
                {
                    curLineWidth += sz.Width;
                    curLineHeight = Math.Max(curLineHeight, sz.Height);
                }
            }

            totalWidth = Math.Max(totalWidth, curLineWidth);
            totalHeight += curLineHeight;

            double desiredWidth = double.IsInfinity(availableSize.Width)
                ? totalWidth
                : Math.Min(availableSize.Width, Math.Max(totalWidth, availableSize.Width));
            return new Size(desiredWidth, totalHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double maxWidth = Math.Max(0, finalSize.Width);
            var lines = new List<List<UIElement>>();
            var lineWidths = new List<double>();
            var lineHeights = new List<double>();

            var currentLine = new List<UIElement>();
            double curW = 0;
            double curH = 0;

            foreach (UIElement child in InternalChildren)
            {
                if (child == null || child.Visibility == Visibility.Collapsed)
                    continue;

                Size sz = child.DesiredSize;
                if (currentLine.Count > 0 && curW + sz.Width > maxWidth)
                {
                    lines.Add(currentLine);
                    lineWidths.Add(curW);
                    lineHeights.Add(curH);

                    currentLine = new List<UIElement> { child };
                    curW = sz.Width;
                    curH = sz.Height;
                }
                else
                {
                    currentLine.Add(child);
                    curW += sz.Width;
                    curH = Math.Max(curH, sz.Height);
                }
            }

            if (currentLine.Count > 0)
            {
                lines.Add(currentLine);
                lineWidths.Add(curW);
                lineHeights.Add(curH);
            }

            double y = 0;
            for (int lineIdx = 0; lineIdx < lines.Count; lineIdx++)
            {
                List<UIElement> line = lines[lineIdx];
                double usedW = lineWidths[lineIdx];
                double rowH = lineHeights[lineIdx];
                double extraPerItem = maxWidth > usedW && line.Count > 0
                    ? (maxWidth - usedW) / line.Count
                    : 0;

                double x = 0;
                for (int i = 0; i < line.Count; i++)
                {
                    UIElement child = line[i];
                    double w = child.DesiredSize.Width + extraPerItem;
                    if (i == line.Count - 1 && maxWidth > x)
                        w = Math.Max(child.DesiredSize.Width, maxWidth - x);
                    if (x + w > maxWidth && maxWidth > x)
                        w = maxWidth - x;

                    child.Arrange(new Rect(x, y, Math.Max(0, w), rowH));
                    x += w;
                }

                y += rowH;
            }

            return new Size(finalSize.Width, y);
        }
    }
}
