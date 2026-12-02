using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TributaryGit.Views
{
    /// <summary>
    ///     Fork-style file-type glyph shown between the status badge and the file name:
    ///     "#" for stylesheets, code glyph for sources, picture for images, box for packages,
    ///     and a blue "mx" tile for Mendix model files (.mpr / .mxunit).
    /// </summary>
    public class FileTypeIcon : Control
    {
        public static readonly StyledProperty<string> PathProperty =
            AvaloniaProperty.Register<FileTypeIcon, string>(nameof(Path));

        public string Path
        {
            get => GetValue(PathProperty);
            set => SetValue(PathProperty, value);
        }

        static FileTypeIcon()
        {
            AffectsRender<FileTypeIcon>(PathProperty);
        }

        public override void Render(DrawingContext context)
        {
            var path = Path;
            if (string.IsNullOrEmpty(path) || Bounds.Width <= 0)
                return;

            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);

            if (ext is ".mpr" or ".mxunit")
            {
                // Mendix tile (like Fork shows for .mpr)
                context.DrawRectangle(s_mendixBlue, null, rect, 2.5, 2.5);
                var txt = new FormattedText("mx", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI,fonts:Inter#Inter"), FontStyle.Normal, FontWeight.Bold),
                    Bounds.Height * 0.62, Brushes.White);
                context.DrawText(txt, new Point((Bounds.Width - txt.Width) / 2, (Bounds.Height - txt.Height) / 2));
                return;
            }

            var key = ext switch
            {
                ".css" or ".scss" or ".sass" or ".less" => "Icons.Hash",
                ".js" or ".jsx" or ".ts" or ".tsx" or ".mjs" or ".cjs" or ".java" or ".cs" or ".py" or ".xml" or ".html" or ".htm"
                    or ".json" or ".yml" or ".yaml" or ".sh" or ".ps1" or ".axaml" or ".xaml" or ".sql" => "Icons.Code",
                ".png" or ".jpg" or ".jpeg" or ".gif" or ".svg" or ".ico" or ".bmp" or ".webp" => "Icons.FileType.Image",
                ".mpk" or ".jar" or ".zip" or ".gz" or ".tgz" or ".7z" or ".rar" or ".nupkg" => "Icons.Archive",
                ".md" or ".txt" or ".log" or ".csv" => "Icons.FileType.Text",
                _ => "Icons.File",
            };

            if (!this.TryFindResource(key, ActualThemeVariant, out var res) || res is not Geometry geo)
                return;
            if (!this.TryFindResource("Brush.FG1", ActualThemeVariant, out var b) || b is not IBrush brush)
                brush = Brushes.Gray;

            var bounds = geo.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            var scale = Math.Min(Bounds.Width / bounds.Width, Bounds.Height / bounds.Height);
            var dx = (Bounds.Width - bounds.Width * scale) / 2 - bounds.X * scale;
            var dy = (Bounds.Height - bounds.Height * scale) / 2 - bounds.Y * scale;
            using (context.PushOpacity(0.85))
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy)))
                context.DrawGeometry(brush, null, geo);
        }

        private static readonly IBrush s_mendixBlue = new SolidColorBrush(Color.FromRgb(0x14, 0x6F, 0xF4));
    }
}
