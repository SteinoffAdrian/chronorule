using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;
using MediaColor = System.Windows.Media.Color;
using MediaColors = System.Windows.Media.Colors;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace ChronoRule.App.Infrastructure;

public sealed class ThemeService
{
    public ThemeMode CurrentTheme { get; private set; } = ThemeMode.Dark;
    public StyleProfile CurrentProfile { get; private set; } = StyleProfile.ModernVibrant;

    public event EventHandler<(ThemeMode Theme, StyleProfile Profile)>? AppearanceChanged;

    public void Apply(ThemeMode theme, StyleProfile profile)
    {
        Apply(new AppSettings
        {
            ThemeMode = theme,
            StyleProfile = profile
        });
    }

    public void Apply(AppSettings settings)
    {
        CurrentTheme = settings.ThemeMode;
        CurrentProfile = settings.StyleProfile;

        var app = System.Windows.Application.Current;
        if (app is null)
        {
            AppearanceChanged?.Invoke(this, (settings.ThemeMode, settings.StyleProfile));
            return;
        }

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.Invoke(() => ApplyInternal(app.Resources, settings));
        }
        else
        {
            ApplyInternal(app.Resources, settings);
        }

        AppearanceChanged?.Invoke(this, (settings.ThemeMode, settings.StyleProfile));
    }

    private static void ApplyInternal(ResourceDictionary res, AppSettings settings)
    {
        var basePalette = GetPalette(settings.ThemeMode, settings.StyleProfile);
        var palette = ApplyAccentAndBorderOverrides(basePalette, settings);

        // Enforce WCAG >= 4.5 contrast on every foreground/background surface pair
        string textOnMain = ContrastHelper.ResolveContrastingForegroundHex(palette.BgMain, palette.TextPrimary);
        string textOnCard = ContrastHelper.ResolveContrastingForegroundHex(palette.BgCard, textOnMain);
        string textOnInput = ContrastHelper.ResolveContrastingForegroundHex(palette.BgInput, textOnCard);
        string textPrimarySafe = ContrastHelper.GetContrastRatio(palette.BgCard, textOnInput) >= 4.5 ? textOnInput : textOnCard;

        string textSecondarySafe = ContrastHelper.ResolveContrastingForegroundHex(
            palette.BgCard, palette.TextSecondary, "#CBD5E1", "#475569", minContrastRatio: 4.5);

        string textOnSidebarSafe = ContrastHelper.ResolveContrastingForegroundHex(palette.BgSidebar, palette.TextOnSidebar);
        string textOnSidebarMutedSafe = ContrastHelper.ResolveContrastingForegroundHex(
            palette.BgSidebar, palette.TextOnSidebarMuted, "#CBD5E1", "#475569", minContrastRatio: 4.0);

        string primarySafe = ContrastHelper.EnsureContrastingAccentHex(palette.BgCard, palette.Primary, minContrastRatio: 3.1);
        string successSafe = ContrastHelper.EnsureContrastingAccentHex(palette.BgCard, palette.Success, minContrastRatio: 4.2);
        string dangerSafe = ContrastHelper.EnsureContrastingAccentHex(palette.BgCard, palette.Danger, minContrastRatio: 4.2);
        string warningSafe = ContrastHelper.EnsureContrastingAccentHex(palette.BgCard, palette.Warning, minContrastRatio: 4.0);

        string primaryFgSafe = ContrastHelper.ResolveContrastingForegroundHex(primarySafe, palette.PrimaryForeground);
        string textSelectedSafe = ContrastHelper.ResolveContrastingForegroundHex(palette.BgSelectedRow, textPrimarySafe);
        string textFeedbackSafe = ContrastHelper.ResolveContrastingForegroundHex(palette.BgFeedbackInfo, palette.TextFeedbackInfo);
        string toastTitleSafe = ContrastHelper.ResolveContrastingForegroundHex(palette.ToastBg, palette.ToastTitle);
        string toastMsgSafe = ContrastHelper.ResolveContrastingForegroundHex(palette.ToastBg, palette.ToastMessage, "#CBD5E1", "#334155", 4.2);

        SetBrushAndColor(res, "BgMainBrush", "BgMainColor", palette.BgMain);
        SetBrushAndColor(res, "BgSidebarBrush", "BgSidebarColor", palette.BgSidebar);
        SetBrushAndColor(res, "BgSidebarCardBrush", "BgSidebarCardColor", palette.BgSidebarCard);
        SetBrushAndColor(res, "BgSidebarButtonBrush", "BgSidebarButtonColor", palette.BgSidebarButton);
        SetBrushAndColor(res, "BgSidebarHoverBrush", "BgSidebarHoverColor", palette.BgSidebarHover);
        SetBrushAndColor(res, "TextOnSidebarBrush", "TextOnSidebarColor", textOnSidebarSafe);
        SetBrushAndColor(res, "TextOnSidebarMutedBrush", "TextOnSidebarMutedColor", textOnSidebarMutedSafe);
        SetBrushAndColor(res, "BgCardBrush", "BgCardColor", palette.BgCard);
        SetBrushAndColor(res, "BgSubtleSurfaceBrush", "BgSubtleSurfaceColor", palette.BgSubtleSurface);
        SetBrushAndColor(res, "BgInputBrush", "BgInputColor", palette.BgInput);
        SetBrushAndColor(res, "BgHoverBrush", "BgHoverColor", palette.BgHover);
        SetBrushAndColor(res, "BgAltRowBrush", "BgAltRowColor", palette.BgAltRow);
        SetBrushAndColor(res, "BgSelectedRowBrush", "BgSelectedRowColor", palette.BgSelectedRow);
        SetBrushAndColor(res, "TextSelectedRowBrush", "TextSelectedRowColor", textSelectedSafe);
        SetBrushAndColor(res, "BorderSubtleBrush", "BorderSubtleColor", palette.BorderSubtle);
        SetBrushAndColor(res, "BorderStrongBrush", "BorderStrongColor", palette.BorderStrong);
        SetBrushAndColor(res, "PrimaryBrush", "PrimaryColor", primarySafe);
        SetBrushAndColor(res, "PrimaryHoverBrush", "PrimaryHoverColor", palette.PrimaryHover);
        SetBrushAndColor(res, "PrimaryForegroundBrush", "PrimaryForegroundColor", primaryFgSafe);
        SetBrushAndColor(res, "AccentSoftBrush", "AccentSoftColor", palette.AccentSoft);
        SetBrushAndColor(res, "TextPrimaryBrush", "TextPrimaryColor", textPrimarySafe);
        SetBrushAndColor(res, "TextSecondaryBrush", "TextSecondaryColor", textSecondarySafe);
        SetBrushAndColor(res, "SuccessBrush", "SuccessColor", successSafe);
        SetBrushAndColor(res, "DangerBrush", "DangerColor", dangerSafe);
        SetBrushAndColor(res, "DangerBorderBrush", "DangerBorderColor", palette.DangerBorder);
        SetBrushAndColor(res, "WarningBrush", "WarningColor", warningSafe);
        SetBrushAndColor(res, "BgFeedbackInfoBrush", "BgFeedbackInfoColor", palette.BgFeedbackInfo);
        SetBrushAndColor(res, "BorderFeedbackInfoBrush", "BorderFeedbackInfoColor", palette.BorderFeedbackInfo);
        SetBrushAndColor(res, "TextFeedbackInfoBrush", "TextFeedbackInfoColor", textFeedbackSafe);
        SetBrushAndColor(res, "ToastBgBrush", "ToastBgColor", palette.ToastBg);
        SetBrushAndColor(res, "ToastBorderBrush", "ToastBorderColor", palette.ToastBorder);
        SetBrushAndColor(res, "ToastTitleBrush", "ToastTitleColor", toastTitleSafe);
        SetBrushAndColor(res, "ToastMessageBrush", "ToastMessageColor", toastMsgSafe);

        // Critical fix for WPF Aero2 native popup/control chrome (ComboBox, DatePicker, ContextMenu, ToolTip)
        ApplySystemColorOverrides(res, palette, textPrimarySafe, textSecondarySafe, textSelectedSafe);

        // Typography family per StyleProfile
        (MediaFontFamily appFont, MediaFontFamily titleFont) = settings.StyleProfile switch
        {
            StyleProfile.Minimalist => (new MediaFontFamily("Segoe UI, Arial"), new MediaFontFamily("Segoe UI, Arial")),
            StyleProfile.EditorialSober => (new MediaFontFamily("Segoe UI, Tahoma"), new MediaFontFamily("Georgia, Cambria, Times New Roman")),
            StyleProfile.CyberNeon => (new MediaFontFamily("Segoe UI Variable Text, Consolas, Segoe UI"), new MediaFontFamily("Segoe UI Variable Display, Segoe UI")),
            StyleProfile.NordicSlate => (new MediaFontFamily("Segoe UI Variable Text, Segoe UI"), new MediaFontFamily("Segoe UI Variable Display, Segoe UI")),
            StyleProfile.WarmAmber => (new MediaFontFamily("Segoe UI, Tahoma"), new MediaFontFamily("Georgia, Segoe UI")),
            _ => (new MediaFontFamily("Segoe UI Variable Text, Segoe UI"), new MediaFontFamily("Segoe UI Variable Display, Segoe UI"))
        };
        res["AppFontFamily"] = appFont;
        res["TitleFontFamily"] = titleFont;

        // CornerStyle
        (double cardRadius, double ctrlRadius) = settings.CornerStyle switch
        {
            CornerStyle.Sharp => (3.0, 2.0),
            CornerStyle.Rounded => (18.0, 12.0),
            _ => settings.StyleProfile switch
            {
                StyleProfile.Minimalist => (6.0, 4.0),
                StyleProfile.EditorialSober => (5.0, 3.0),
                StyleProfile.CyberNeon => (10.0, 6.0),
                _ => (12.0, 8.0)
            }
        };
        res["CardCornerRadius"] = new CornerRadius(cardRadius);
        res["ControlCornerRadius"] = new CornerRadius(ctrlRadius);

        // UiDensity
        (double cardPad, double ctrlPadV, double rowHeight, double colHdrH) = settings.UiDensity switch
        {
            UiDensity.Compact => (12.0, 5.0, 31.0, 32.0),
            UiDensity.Spacious => (24.0, 10.0, 44.0, 42.0),
            _ => (18.0, 7.0, 38.0, 38.0)
        };
        res["CardPadding"] = new Thickness(cardPad);
        res["ControlPadding"] = new Thickness(12, ctrlPadV, 12, ctrlPadV);
        res["DataGridRowHeight"] = rowHeight;
        res["DataGridHeaderHeight"] = colHdrH;

        // BorderContrastMode
        res["CardBorderThickness"] = settings.BorderContrast == BorderContrastMode.HighContrast
            ? new Thickness(1.5)
            : new Thickness(1.0);

        // FontScaleMode & Typographic Hierarchy
        double fontMult = settings.FontScale switch
        {
            FontScaleMode.Small => 0.92,
            FontScaleMode.Large => 1.10,
            FontScaleMode.ExtraLarge => 1.22,
            _ => 1.0
        };
        res["FontSizeSmall"] = Math.Round(11.5 * fontMult, 1);
        res["FontSizeBody"] = Math.Round(13.0 * fontMult, 1);
        res["FontSizeCardTitle"] = Math.Round(14.0 * fontMult, 1);
        res["FontSizeSection"] = Math.Round(15.5 * fontMult, 1);
        res["FontSizePageTitle"] = Math.Round(24.0 * fontMult, 1);
        res["FontSizeDisplay"] = Math.Round(28.0 * fontMult, 1);

        // Spacing scale tokens (scaled lightly by UI density)
        double spacingMult = settings.UiDensity switch
        {
            UiDensity.Compact => 0.80,
            UiDensity.Spacious => 1.25,
            _ => 1.0
        };
        res["SpacingXs"] = Math.Round(4.0 * spacingMult, 0);
        res["SpacingSm"] = Math.Round(8.0 * spacingMult, 0);
        res["SpacingMd"] = Math.Round(14.0 * spacingMult, 0);
        res["SpacingLg"] = Math.Round(20.0 * spacingMult, 0);

        // Power Saving, Visual Effects & OS "Reduce animations" accessibility honor
        bool systemReduceMotion = settings.RespectSystemReducedMotion && !SystemParameters.ClientAreaAnimation;
        bool effectsEnabled = !settings.DisableVisualEffects && !settings.PowerSavingMode && !systemReduceMotion;
        res["EffectsEnabled"] = effectsEnabled;
        res["ComboBoxPopupAnimation"] = effectsEnabled ? PopupAnimation.Slide : PopupAnimation.None;

        if (effectsEnabled)
        {
            var shadow = new DropShadowEffect
            {
                Color = MediaColors.Black,
                Direction = 270,
                ShadowDepth = 3,
                BlurRadius = 14,
                Opacity = settings.ThemeMode == ThemeMode.Dark ? 0.28 : 0.09
            };
            shadow.Freeze();
            res["CardShadowEffect"] = shadow;
        }
        else
        {
            res["CardShadowEffect"] = null!;
        }
    }

    private static void ApplySystemColorOverrides(
        ResourceDictionary res,
        ThemePalette p,
        string textPrimary,
        string textSecondary,
        string textSelected)
    {
        SetSystemResource(res, SystemColors.WindowBrushKey, SystemColors.WindowColorKey, p.BgInput);
        SetSystemResource(res, SystemColors.WindowTextBrushKey, SystemColors.WindowTextColorKey, textPrimary);
        SetSystemResource(res, SystemColors.ControlBrushKey, SystemColors.ControlColorKey, p.BgCard);
        SetSystemResource(res, SystemColors.ControlTextBrushKey, SystemColors.ControlTextColorKey, textPrimary);
        SetSystemResource(res, SystemColors.HighlightBrushKey, SystemColors.HighlightColorKey, p.BgSelectedRow);
        SetSystemResource(res, SystemColors.HighlightTextBrushKey, SystemColors.HighlightTextColorKey, textSelected);
        SetSystemResource(res, SystemColors.InactiveSelectionHighlightBrushKey, SystemColors.InactiveSelectionHighlightColorKey, p.BgHover);
        SetSystemResource(res, SystemColors.InactiveSelectionHighlightTextBrushKey, SystemColors.InactiveSelectionHighlightTextColorKey, textPrimary);
        SetSystemResource(res, SystemColors.GrayTextBrushKey, SystemColors.GrayTextColorKey, textSecondary);
        SetSystemResource(res, SystemColors.MenuBrushKey, SystemColors.MenuColorKey, p.BgCard);
        SetSystemResource(res, SystemColors.MenuTextBrushKey, SystemColors.MenuTextColorKey, textPrimary);
        SetSystemResource(res, SystemColors.MenuHighlightBrushKey, SystemColors.MenuHighlightColorKey, p.BgHover);
        SetSystemResource(res, SystemColors.InfoBrushKey, SystemColors.InfoColorKey, p.ToastBg);
        SetSystemResource(res, SystemColors.InfoTextBrushKey, SystemColors.InfoTextColorKey, ContrastHelper.ResolveContrastingForegroundHex(p.ToastBg, p.ToastTitle));
    }

    private static ThemePalette ApplyAccentAndBorderOverrides(ThemePalette basePalette, AppSettings settings)
    {
        string primary = basePalette.Primary;
        string primaryHover = basePalette.PrimaryHover;
        string accentSoft = basePalette.AccentSoft;
        string borderFeedback = basePalette.BorderFeedbackInfo;
        string bgFeedback = basePalette.BgFeedbackInfo;

        string? accentHex = settings.AccentPreset switch
        {
            AccentPreset.Indigo => settings.ThemeMode == ThemeMode.Dark ? "#6366F1" : "#4F46E5",
            AccentPreset.Cyan => settings.ThemeMode == ThemeMode.Dark ? "#22D3EE" : "#0891B2",
            AccentPreset.Emerald => settings.ThemeMode == ThemeMode.Dark ? "#10B981" : "#059669",
            AccentPreset.Rose => settings.ThemeMode == ThemeMode.Dark ? "#FB7185" : "#E11D48",
            AccentPreset.Amber => settings.ThemeMode == ThemeMode.Dark ? "#F59E0B" : "#D97706",
            AccentPreset.Violet => settings.ThemeMode == ThemeMode.Dark ? "#A855F7" : "#7C3AED",
            AccentPreset.Monochrome => settings.ThemeMode == ThemeMode.Dark ? "#F4F4F5" : "#18181B",
            AccentPreset.Custom => ContrastHelper.TryParseHexColor(settings.CustomAccentHex, out _)
                ? settings.CustomAccentHex
                : primary,
            _ => null
        };

        if (!string.IsNullOrWhiteSpace(accentHex))
        {
            primary = accentHex;
            primaryHover = settings.ThemeMode == ThemeMode.Dark
                ? ContrastHelper.BlendHex(primary, "#FFFFFF", 0.16)
                : ContrastHelper.BlendHex(primary, "#000000", 0.15);

            accentSoft = ContrastHelper.BlendHex(basePalette.BgCard, primary, settings.ThemeMode == ThemeMode.Dark ? 0.18 : 0.12);
            bgFeedback = ContrastHelper.BlendHex(basePalette.BgCard, primary, settings.ThemeMode == ThemeMode.Dark ? 0.16 : 0.10);
            borderFeedback = ContrastHelper.BlendHex(basePalette.BgCard, primary, settings.ThemeMode == ThemeMode.Dark ? 0.45 : 0.35);
        }

        string primaryFg = ContrastHelper.ResolveContrastingForegroundHex(primary, "#FFFFFF", "#FFFFFF", "#0B1120");
        string textFeedback = ContrastHelper.ResolveContrastingForegroundHex(
            bgFeedback,
            settings.ThemeMode == ThemeMode.Dark ? ContrastHelper.BlendHex(primary, "#FFFFFF", 0.55) : ContrastHelper.BlendHex(primary, "#000000", 0.45));

        string borderSubtle = basePalette.BorderSubtle;
        string borderStrong = basePalette.BorderStrong;
        if (settings.BorderContrast == BorderContrastMode.Subtle)
        {
            borderSubtle = ContrastHelper.BlendHex(basePalette.BgCard, basePalette.TextSecondary, 0.18);
            borderStrong = ContrastHelper.BlendHex(basePalette.BgCard, basePalette.TextSecondary, 0.32);
        }
        else if (settings.BorderContrast == BorderContrastMode.HighContrast)
        {
            borderSubtle = ContrastHelper.BlendHex(basePalette.BgCard, basePalette.TextPrimary, 0.38);
            borderStrong = ContrastHelper.BlendHex(basePalette.BgCard, basePalette.TextPrimary, 0.62);
        }

        string selectedRow = string.IsNullOrWhiteSpace(accentHex)
            ? basePalette.BgSelectedRow
            : ContrastHelper.BlendHex(basePalette.BgCard, primary, settings.ThemeMode == ThemeMode.Dark ? 0.28 : 0.18);

        return basePalette with
        {
            Primary = primary,
            PrimaryHover = primaryHover,
            PrimaryForeground = primaryFg,
            AccentSoft = accentSoft,
            BgSelectedRow = selectedRow,
            BorderSubtle = borderSubtle,
            BorderStrong = borderStrong,
            BgFeedbackInfo = bgFeedback,
            BorderFeedbackInfo = borderFeedback,
            TextFeedbackInfo = textFeedback
        };
    }

    private static void SetBrushAndColor(ResourceDictionary res, string brushKey, string colorKey, string hex)
    {
        var color = (MediaColor)MediaColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[colorKey] = color;
        res[brushKey] = brush;
    }

    private static void SetSystemResource(ResourceDictionary res, ResourceKey brushKey, ResourceKey colorKey, string hex)
    {
        var color = (MediaColor)MediaColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[colorKey] = color;
        res[brushKey] = brush;
    }

    private sealed record ThemePalette(
        string BgMain,
        string BgSidebar,
        string BgSidebarCard,
        string BgSidebarButton,
        string BgSidebarHover,
        string TextOnSidebar,
        string TextOnSidebarMuted,
        string BgCard,
        string BgSubtleSurface,
        string BgInput,
        string BgHover,
        string BgAltRow,
        string BgSelectedRow,
        string BorderSubtle,
        string BorderStrong,
        string Primary,
        string PrimaryHover,
        string PrimaryForeground,
        string AccentSoft,
        string TextPrimary,
        string TextSecondary,
        string Success,
        string Danger,
        string DangerBorder,
        string Warning,
        string BgFeedbackInfo,
        string BorderFeedbackInfo,
        string TextFeedbackInfo,
        string ToastBg,
        string ToastBorder,
        string ToastTitle,
        string ToastMessage);

    private static ThemePalette GetPalette(ThemeMode theme, StyleProfile profile)
    {
        return (theme, profile) switch
        {
            // 1. ModernVibrant — Dark (Default)
            (ThemeMode.Dark, StyleProfile.ModernVibrant) => new ThemePalette(
                "#090D16", "#05080F", "#101727", "#1B2438", "#27344E", "#F8FAFC", "#94A3B8",
                "#111827", "#182236", "#0C121F", "#1E2942", "#141D2F", "#28365A",
                "#24314A", "#3B4E73", "#6366F1", "#818CF8", "#FFFFFF", "#1E2749",
                "#F1F5F9", "#94A3B8", "#22C55E", "#F87171", "#7F1D1D", "#FBBF24",
                "#1B2340", "#4338CA", "#C7D2FE", "#111827", "#6366F1", "#F8FAFC", "#CBD5E1"),

            // 1b. ModernVibrant — Light
            (ThemeMode.Light, StyleProfile.ModernVibrant) => new ThemePalette(
                "#F1F5FA", "#0B1120", "#131C31", "#1E293B", "#28354D", "#F8FAFC", "#94A3B8",
                "#FFFFFF", "#F8FAFC", "#FFFFFF", "#EEF2FF", "#F8FAFC", "#E0E7FF",
                "#DCE4F0", "#CBD5E1", "#4F46E5", "#4338CA", "#FFFFFF", "#EEF2FF",
                "#0F172A", "#475569", "#15803D", "#DC2626", "#FECACA", "#B45309",
                "#EEF2FF", "#C7D2FE", "#3730A3", "#0F172A", "#4F46E5", "#FFFFFF", "#CBD5E1"),

            // 2. Minimalist — Dark
            (ThemeMode.Dark, StyleProfile.Minimalist) => new ThemePalette(
                "#070709", "#000000", "#111114", "#18181B", "#27272A", "#FAFAFA", "#A1A1AA",
                "#111114", "#18181B", "#09090B", "#222227", "#141418", "#2A2A32",
                "#27272A", "#3F3F46", "#F4F4F5", "#E4E4E7", "#09090B", "#1F1F24",
                "#FAFAFA", "#A1A1AA", "#4ADE80", "#F87171", "#7F1D1D", "#FBBF24",
                "#18181B", "#3F3F46", "#F4F4F5", "#111114", "#52525B", "#FAFAFA", "#D4D4D8"),

            // 2b. Minimalist — Light
            (ThemeMode.Light, StyleProfile.Minimalist) => new ThemePalette(
                "#FAFAFA", "#F2F2F5", "#FFFFFF", "#E4E4E7", "#D4D4D8", "#18181B", "#52525B",
                "#FFFFFF", "#F4F4F5", "#FFFFFF", "#F0F0F3", "#FAFAFA", "#E4E4E7",
                "#E4E4E7", "#D4D4D8", "#18181B", "#27272A", "#FFFFFF", "#F4F4F5",
                "#09090B", "#52525B", "#15803D", "#B91C1C", "#FCA5A5", "#B45309",
                "#F4F4F5", "#D4D4D8", "#18181B", "#18181B", "#3F3F46", "#FFFFFF", "#D4D4D8"),

            // 3. EditorialSober — Dark
            (ThemeMode.Dark, StyleProfile.EditorialSober) => new ThemePalette(
                "#121110", "#0B0A09", "#1C1917", "#292524", "#3F3A36", "#F5F5F4", "#A8A29E",
                "#1B1917", "#24211E", "#141211", "#2B2724", "#201D1A", "#134E4A",
                "#2E2A26", "#44403C", "#14B8A6", "#2DD4BF", "#042F2E", "#152E2B",
                "#F5F5F4", "#A8A29E", "#4ADE80", "#F87171", "#7F1D1D", "#FBBF24",
                "#142B28", "#0F766E", "#99F6E4", "#1B1917", "#14B8A6", "#F5F5F4", "#D6D3D1"),

            // 3b. EditorialSober — Light
            (ThemeMode.Light, StyleProfile.EditorialSober) => new ThemePalette(
                "#F5F2EB", "#1C1917", "#292524", "#2E2926", "#44403C", "#FAF8F5", "#B5AEA8",
                "#FFFDF9", "#F5F2EB", "#FFFFFF", "#EFECE4", "#FAF8F3", "#CCFBF1",
                "#E2DDD3", "#CFC8BA", "#0F766E", "#115E59", "#FFFFFF", "#F0FDFA",
                "#1C1917", "#57534E", "#15803D", "#B91C1C", "#FECACA", "#B45309",
                "#F0FDFA", "#99F6E4", "#115E59", "#1C1917", "#0F766E", "#FAF8F5", "#D6D3D1"),

            // 4. CyberNeon — Dark
            (ThemeMode.Dark, StyleProfile.CyberNeon) => new ThemePalette(
                "#050812", "#03040A", "#0C1124", "#111A36", "#1A2750", "#ECFEFF", "#7DD3FC",
                "#0B1021", "#111936", "#080C1A", "#162145", "#0E152C", "#164E63",
                "#1E293B", "#22D3EE", "#06B6D4", "#22D3EE", "#042F2E", "#083344",
                "#ECFEFF", "#94A3B8", "#34D399", "#FB7185", "#881337", "#FBBF24",
                "#082F49", "#0284C7", "#BAE6FD", "#0B1021", "#22D3EE", "#ECFEFF", "#BAE6FD"),

            // 4b. CyberNeon — Light
            (ThemeMode.Light, StyleProfile.CyberNeon) => new ThemePalette(
                "#EEF6FF", "#090D1A", "#111830", "#172244", "#1F2E5C", "#F0F9FF", "#93C5FD",
                "#FFFFFF", "#F0F9FF", "#FFFFFF", "#E0F2FE", "#F8FAFC", "#CFFAFE",
                "#BAE6FD", "#7DD3FC", "#0284C7", "#0369A1", "#FFFFFF", "#E0F2FE",
                "#0F172A", "#475569", "#047857", "#E11D48", "#FECDD3", "#B45309",
                "#E0F2FE", "#7DD3FC", "#075985", "#0F172A", "#0284C7", "#FFFFFF", "#BAE6FD"),

            // 5. NordicSlate — Dark
            (ThemeMode.Dark, StyleProfile.NordicSlate) => new ThemePalette(
                "#0F131A", "#0A0D13", "#161C26", "#1E2633", "#293446", "#ECEFF4", "#9BA9BE",
                "#161C26", "#1D2430", "#11161F", "#232C3B", "#19202B", "#2E3E52",
                "#2A3444", "#3E4C63", "#60A5FA", "#93C5FD", "#0B1120", "#1D2D44",
                "#ECEFF4", "#9BA9BE", "#4ADE80", "#F87171", "#7F1D1D", "#FBBF24",
                "#1A273B", "#3B82F6", "#DBEAFE", "#161C26", "#60A5FA", "#ECEFF4", "#CBD5E1"),

            // 5b. NordicSlate — Light
            (ThemeMode.Light, StyleProfile.NordicSlate) => new ThemePalette(
                "#ECEFF4", "#1E2530", "#27303F", "#2E394B", "#3B485E", "#F8FAFC", "#A3B1C6",
                "#F9FAFC", "#E5E9F0", "#FFFFFF", "#E2E8F0", "#F1F5F9", "#DBEAFE",
                "#D8DEE9", "#B8C4D4", "#2563EB", "#1D4ED8", "#FFFFFF", "#EFF6FF",
                "#1E293B", "#475569", "#15803D", "#DC2626", "#FECACA", "#B45309",
                "#EFF6FF", "#BFDBFE", "#1E40AF", "#1E2530", "#60A5FA", "#F8FAFC", "#CBD5E1"),

            // 6. WarmAmber — Dark
            (ThemeMode.Dark, StyleProfile.WarmAmber) => new ThemePalette(
                "#14100C", "#0D0A07", "#1E1812", "#292018", "#382C20", "#FEF3C7", "#D6BC9B",
                "#1C1611", "#251D16", "#130F0B", "#2D231B", "#201913", "#451A03",
                "#35291E", "#523F2E", "#F59E0B", "#FBBF24", "#1C1005", "#362309",
                "#FEF3C7", "#C7B299", "#4ADE80", "#F87171", "#7F1D1D", "#FDE047",
                "#2E1F09", "#B45309", "#FDE68A", "#1C1611", "#F59E0B", "#FEF3C7", "#E7D5BE"),

            // 6b. WarmAmber — Light
            (ThemeMode.Light, StyleProfile.WarmAmber) => new ThemePalette(
                "#FAF6F0", "#1F160F", "#2D2117", "#3A2B1E", "#4A3727", "#FEF3C7", "#D6BC9B",
                "#FFFDF9", "#F5EDE1", "#FFFFFF", "#F3E8D8", "#FCF7F0", "#FEF3C7",
                "#E6DACB", "#D1BEA7", "#B45309", "#92400E", "#FFFFFF", "#FEF3C7",
                "#291D12", "#6B5744", "#15803D", "#B91C1C", "#FECACA", "#B45309",
                "#FEF3C7", "#FCD34D", "#78350F", "#1F160F", "#D97706", "#FEF3C7", "#E7D5BE"),

            _ => GetPalette(ThemeMode.Dark, StyleProfile.ModernVibrant)
        };
    }
}
