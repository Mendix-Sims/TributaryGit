using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace TributaryGit.Converters
{
    public static class BoolConverters
    {
        public static readonly FuncValueConverter<bool, FontWeight> IsBoldToFontWeight =
            new(x => x ? FontWeight.Bold : FontWeight.Regular);

        public static readonly FuncValueConverter<bool, double> IsMergedToOpacity =
            new(x => x ? 1 : 0.65);

        /// <summary>Tooltip of the merge/rebase/cherry-pick band (red while conflicts are left, green when resolved).</summary>
        public static readonly FuncValueConverter<bool, string> ToInProgressBandTip =
            new(x => x
                ? "Conflicts left to resolve. Resolve them in Local Changes (or in Studio Pro for model conflicts), then commit or continue."
                : "All conflicts are resolved. Review the changes, then commit (or continue).");

        public static readonly FuncValueConverter<bool, IBrush> IsWarningToBrush =
            new(x => x ? Brushes.DarkGoldenrod : Application.Current?.FindResource("Brush.FG1") as IBrush);
    }
}
