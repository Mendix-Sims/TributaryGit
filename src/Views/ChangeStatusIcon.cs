using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TributaryGit.Views
{
    public class ChangeStatusIcon : Control
    {
        private static readonly string[] INDICATOR = ["?", "M", "T", "+", "−", "➜", "❏", "?", "!"];
        // Fork-style flat status colors (index = Models.ChangeState)
        private static readonly Color[] COLOR =
        [
            Colors.Transparent,
            Color.FromRgb(0xFF, 0xD6, 0x00), // Modified
            Color.FromRgb(0xFF, 0xD6, 0x00), // TypeChanged
            Color.FromRgb(0x09, 0xC6, 0x26), // Added
            Color.FromRgb(0xFF, 0x5B, 0x6F), // Deleted
            Color.FromRgb(0xB0, 0x7C, 0xF0), // Renamed
            Color.FromRgb(0xFF, 0xD6, 0x00), // Copied
            Color.FromRgb(0x3E, 0xA5, 0xFF), // Untracked
            Color.FromRgb(0xFF, 0x8A, 0x00), // Conflicted
        ];

        public static readonly DirectProperty<ChangeStatusIcon, bool> IsUnstagedChangeProperty =
            AvaloniaProperty.RegisterDirect<ChangeStatusIcon, bool>(
                nameof(IsUnstagedChange),
                static o => o.IsUnstagedChange,
                static (o, v) => o.IsUnstagedChange = v);

        public bool IsUnstagedChange
        {
            get => _isUnstagedChange;
            set => SetAndRaise(IsUnstagedChangeProperty, ref _isUnstagedChange, value);
        }

        public static readonly DirectProperty<ChangeStatusIcon, Models.Change> ChangeProperty =
            AvaloniaProperty.RegisterDirect<ChangeStatusIcon, Models.Change>(
                nameof(Change),
                static o => o.Change,
                static (o, v) => o.Change = v);

        public Models.Change Change
        {
            get => _change;
            set => SetAndRaise(ChangeProperty, ref _change, value);
        }

        public override void Render(DrawingContext context)
        {
            if (_change == null || Bounds.Width <= 0)
                return;

            var typeface = new Typeface(new FontFamily("Segoe UI,fonts:Inter#Inter"), FontStyle.Normal, FontWeight.Bold);
            var idx = (int)(_isUnstagedChange ? _change.WorkTree : _change.Index);
            var indicator = INDICATOR[idx];
            var color = COLOR[idx];

            // Fork style: flat square; dark glyph on light colors (yellow), white glyph otherwise.
            var lum = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
            IBrush fg = lum > 170 ? new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A)) : Brushes.White;

            var txt = new FormattedText(
                indicator,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                Bounds.Width * 0.72,
                fg);

            var corner = (float)Math.Max(2, Bounds.Width / 7);
            var textOrigin = new Point((Bounds.Width - txt.Width) * 0.5, (Bounds.Height - txt.Height) * 0.5);
            context.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, Bounds.Width, Bounds.Height), corner, corner);
            context.DrawText(txt, textOrigin);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == IsUnstagedChangeProperty || change.Property == ChangeProperty)
                InvalidateVisual();
            else if (change.Property.Name == nameof(ActualThemeVariant) && change.NewValue != null)
                InvalidateVisual();
        }

        private bool _isUnstagedChange = false;
        private Models.Change _change = null;
    }
}
