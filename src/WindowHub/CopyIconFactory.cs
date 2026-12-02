// SPDX-License-Identifier: MPL-2.0
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace WindowHub;

/// <summary>
/// Stable vector glyphs with a deliberate horizontal mirror of the v0.1.3 copy icon.
/// Copy: v0.1.3 glyph mirrored around its vertical centreline; only the direction changes.
/// Pencil: nib lower-left, eraser upper-right.
/// </summary>
internal static class CopyIconFactory
{
    private static readonly Color Dark = Color.FromArgb(255, 224, 232, 242);
    private static readonly Color Light = Color.FromArgb(255, 50, 64, 81);

    private static Microsoft.UI.Xaml.Shapes.Path MakePath(PathGeometry geometry, bool dark, double size) => new()
    {
        Data = geometry,
        Stroke = new SolidColorBrush(dark ? Dark : Light),
        StrokeThickness = 1.7,
        StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Stretch = Stretch.Uniform,
        Width = size,
        Height = size,
        IsHitTestVisible = false
    };

    public static UIElement Create(bool dark)
    {
        var geometry = new PathGeometry();
        // Back page: exposes its TOP and LEFT sides, behind the front page.
        var back = new PathFigure { StartPoint = new Point(16, 7), IsClosed = false };
        foreach (var p in new[]
        {
            new Point(16, 5), new Point(14, 3), new Point(5, 3),
            new Point(3, 5), new Point(3, 14), new Point(5, 16), new Point(7, 16)
        })
            back.Segments.Add(new LineSegment { Point = p });
        geometry.Figures.Add(back);
        // Front page: four intact sides, LOWER RIGHT, with small rounded corners.
        var front = new PathFigure { StartPoint = new Point(10, 8), IsClosed = true };
        foreach (var p in new[]
        {
            new Point(20, 8), new Point(22, 10), new Point(22, 20),
            new Point(20, 22), new Point(10, 22), new Point(8, 20), new Point(8, 10)
        })
            front.Segments.Add(new LineSegment { Point = p });
        geometry.Figures.Add(front);
        var icon = MakePath(geometry, dark, 19);
        // Explicitly mirror left-to-right around the vertical centreline.
        icon.RenderTransform = new ScaleTransform { ScaleX = -1, CenterX = 9.5 };
        return icon;
    }

    public static UIElement CreatePencil(bool dark)
    {
        // Familiar 45-degree pencil with nib at (3, 21), NOT a rotated font glyph.
        var geometry = new PathGeometry();
        var contour = new PathFigure { StartPoint = new Point(3, 21), IsClosed = true };
        foreach (var p in new[]
        {
            new Point(8.5, 19.5), new Point(21, 7),
            new Point(17, 3), new Point(4.5, 15.5)
        })
            contour.Segments.Add(new LineSegment { Point = p });
        geometry.Figures.Add(contour);
        var seam = new PathFigure { StartPoint = new Point(15, 5), IsClosed = false };
        seam.Segments.Add(new LineSegment { Point = new Point(19, 9) });
        geometry.Figures.Add(seam);
        return MakePath(geometry, dark, 17);
    }

    public static UIElement CreateSelectText(bool dark)
    {
        // "Scan Text" outline: four unmistakable corner marks enclose three
        // text strokes. Unlike the old glyph this cannot resemble a QR code.
        var geometry = new PathGeometry();

        static void AddStroke(PathGeometry path, params Point[] points)
        {
            var figure = new PathFigure { StartPoint = points[0], IsClosed = false };
            for (var i = 1; i < points.Length; i++)
                figure.Segments.Add(new LineSegment { Point = points[i] });
            path.Figures.Add(figure);
        }

        AddStroke(geometry, new Point(8, 3), new Point(5, 3), new Point(3, 5), new Point(3, 8));
        AddStroke(geometry, new Point(16, 3), new Point(19, 3), new Point(21, 5), new Point(21, 8));
        AddStroke(geometry, new Point(21, 16), new Point(21, 19), new Point(19, 21), new Point(16, 21));
        AddStroke(geometry, new Point(8, 21), new Point(5, 21), new Point(3, 19), new Point(3, 16));
        AddStroke(geometry, new Point(7, 9), new Point(17, 9));
        AddStroke(geometry, new Point(7, 13), new Point(17, 13));
        AddStroke(geometry, new Point(7, 17), new Point(14, 17));

        return MakePath(geometry, dark, 19);
    }
}
