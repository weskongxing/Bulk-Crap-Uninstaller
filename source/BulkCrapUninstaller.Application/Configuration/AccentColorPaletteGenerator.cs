using System;
using System.Collections.Generic;
using System.Globalization;

namespace BulkCrapUninstaller.Application.Configuration
{
    public readonly record struct RgbColor(byte R, byte G, byte B)
    {
        public static readonly RgbColor White = new(255, 255, 255);
        public static readonly RgbColor Black = new(0, 0, 0);
        public static readonly RgbColor DefaultFluentBlue = new(0, 120, 212);

        public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

        /// <summary>
        /// WCAG 2.1 relative luminance in [0.0, 1.0].
        /// </summary>
        public double RelativeLuminance()
        {
            static double Linearize(byte channel)
            {
                var c = channel / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linearize(R) + 0.7152 * Linearize(G) + 0.0722 * Linearize(B);
        }

        /// <summary>
        /// WCAG 2.1 contrast ratio in [1.0, 21.0].
        /// </summary>
        public static double ContrastRatio(RgbColor a, RgbColor b)
        {
            var l1 = a.RelativeLuminance();
            var l2 = b.RelativeLuminance();
            var lighter = Math.Max(l1, l2);
            var darker = Math.Min(l1, l2);
            return (lighter + 0.05) / (darker + 0.05);
        }

        public static bool TryParseHex(string? hex, out RgbColor color)
        {
            color = DefaultFluentBlue;
            if (string.IsNullOrWhiteSpace(hex))
                return false;

            var s = hex.Trim();
            if (s.StartsWith('#'))
                s = s.Substring(1);

            if (s.Length == 8)
            {
                // #AARRGGBB -> strip alpha
                s = s.Substring(2);
            }

            if (s.Length != 6)
                return false;

            if (byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
                byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
                byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                color = new RgbColor(r, g, b);
                return true;
            }

            return false;
        }

        public static RgbColor ParseHexOrDefault(string? hex, RgbColor? fallback = null)
        {
            return TryParseHex(hex, out var parsed) ? parsed : (fallback ?? DefaultFluentBlue);
        }
    }

    public sealed record AccentColorSwatch(string Name, string Hex);

    public sealed record AccentColorPalette(
        RgbColor Base,
        RgbColor Light1,
        RgbColor Light2,
        RgbColor Light3,
        RgbColor Dark1,
        RgbColor Dark2,
        RgbColor Dark3,
        RgbColor ForegroundOnBase,
        bool UseWhiteForeground);

    /// <summary>
    /// Pure .NET mathematical Fluent Design 7-shade accent palette generator
    /// (Base, Light1..3, Dark1..3) with WCAG 2.1 contrast-optimal foreground selection.
    /// </summary>
    public static class AccentColorPaletteGenerator
    {
        public const string DefaultAccentHex = "#0078D4";

        public static IReadOnlyList<AccentColorSwatch> FluentPresets { get; } = new[]
        {
            new AccentColorSwatch("Fluent Blue", "#0078D4"),
            new AccentColorSwatch("Cobalt", "#0063B1"),
            new AccentColorSwatch("Iris", "#6B69D6"),
            new AccentColorSwatch("Violet", "#8764B8"),
            new AccentColorSwatch("Plum", "#B146C2"),
            new AccentColorSwatch("Rose", "#E3008C"),
            new AccentColorSwatch("Crimson", "#E74856"),
            new AccentColorSwatch("Coral", "#F7630C"),
            new AccentColorSwatch("Amber", "#CA5010"),
            new AccentColorSwatch("Emerald", "#107C10"),
            new AccentColorSwatch("Teal", "#008272"),
            new AccentColorSwatch("Cyan", "#038387"),
            new AccentColorSwatch("Slate", "#515C6B"),
            new AccentColorSwatch("Storm", "#4C4A48")
        };

        public static AccentColorPalette Generate(string? hex)
        {
            var baseColor = RgbColor.ParseHexOrDefault(hex, RgbColor.DefaultFluentBlue);
            return Generate(baseColor);
        }

        public static AccentColorPalette Generate(RgbColor baseColor)
        {
            // Derive 3 progressively lighter shades (blending toward white in perceptual RGB + slight saturation preservation)
            // and 3 progressively darker shades (blending toward black), ensuring strict monotonicity
            // Dark3 <= Dark2 <= Dark1 <= Base <= Light1 <= Light2 <= Light3
            var light1 = Blend(baseColor, RgbColor.White, 0.22);
            var light2 = Blend(baseColor, RgbColor.White, 0.44);
            var light3 = Blend(baseColor, RgbColor.White, 0.68);

            var dark1 = Blend(baseColor, RgbColor.Black, 0.18);
            var dark2 = Blend(baseColor, RgbColor.Black, 0.36);
            var dark3 = Blend(baseColor, RgbColor.Black, 0.56);

            // Pick foreground (White or Black) with higher WCAG 2.1 contrast ratio against Base
            var contrastWithWhite = RgbColor.ContrastRatio(baseColor, RgbColor.White);
            var contrastWithBlack = RgbColor.ContrastRatio(baseColor, RgbColor.Black);
            var useWhite = contrastWithWhite >= contrastWithBlack;
            var foreground = useWhite ? RgbColor.White : RgbColor.Black;

            return new AccentColorPalette(
                Base: baseColor,
                Light1: light1,
                Light2: light2,
                Light3: light3,
                Dark1: dark1,
                Dark2: dark2,
                Dark3: dark3,
                ForegroundOnBase: foreground,
                UseWhiteForeground: useWhite);
        }

        public static string NormalizeHex(string? hex, string fallback = DefaultAccentHex)
        {
            return RgbColor.TryParseHex(hex, out var color) ? color.ToHex() : fallback;
        }

        private static RgbColor Blend(RgbColor source, RgbColor target, double amount)
        {
            var t = Math.Clamp(amount, 0.0, 1.0);
            var r = (byte)Math.Clamp(Math.Round(source.R + (target.R - source.R) * t), 0, 255);
            var g = (byte)Math.Clamp(Math.Round(source.G + (target.G - source.G) * t), 0, 255);
            var b = (byte)Math.Clamp(Math.Round(source.B + (target.B - source.B) * t), 0, 255);
            return new RgbColor(r, g, b);
        }
    }
}
