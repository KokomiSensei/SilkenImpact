using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SilkenImpact {
    [Serializable]
    public class ConfigEntry {
        [JsonProperty] public string key;
        [JsonProperty] public string description;
    }

    [Serializable]
    public class ConfigSection {
        [JsonProperty] public string name;
        [JsonProperty] public Dictionary<string, ConfigEntry> entries = new Dictionary<string, ConfigEntry>();

        public ConfigEntry this[string key] => entries[key];

        // Helper method for creating chain-friendly tuple
        public (string key, string description) Get(string key) {
            var entry = entries[key];
            return (entry.key, entry.description);
        }
    }

    [Serializable]
    public class LocalizationData {
        [JsonProperty("sections")]
        private Dictionary<string, ConfigSection> sections = new Dictionary<string, ConfigSection>();

        public ConfigSection this[string sectionName] => sections[sectionName];
    }

    internal class LocalizedConfigs {
        private static LocalizationData localization;
        private static LanguageOption? loadedLanguage = null;
        protected static string JsonFileName(LanguageOption option) {
            return option switch {
                LanguageOption.English => "en.json",
                LanguageOption.简体中文 => "zh.json",
                LanguageOption.Deutsch => "de.json",
                LanguageOption.Español => "es.json",
                LanguageOption.Français => "fr.json",
                LanguageOption.Italiano => "it.json",
                LanguageOption.日本語 => "ja.json",
                LanguageOption.한국어 => "ko.json",
                LanguageOption.Português => "pt.json",
                LanguageOption.Русский => "ru.json",
                _ => "en.json",
            };
        }

        private static void LoadLocalizationIfNeeded(LanguageOption option) {
            if (loadedLanguage == null || loadedLanguage != option) {
                loadedLanguage = option;
            }
            try {
                string path = Path.Combine(Plugin.AssetsFolder, "Localization", JsonFileName(loadedLanguage.Value));
                string json = File.ReadAllText(path);
                localization = JsonConvert.DeserializeObject<LocalizationData>(json);
            } catch (Exception e) {
                loadedLanguage = null;
                throw e;
            }
        }
        public static void Load(Configs configs, LanguageOption option) {
            try {
                LoadLocalizationIfNeeded(option);
            } catch (Exception e) {
                PluginLogger.LogFatal($"[LocalizedConfigs][Load] Load failed, language={option} error={e}");
                return;
            }
            var configFile = Plugin.Instance.Config;
            // Health Bar Sizes
            var barSizes = localization["User: Health Bar Sizes"];
            new MyConfigSection(barSizes.name, Plugin.Instance.Config)
                .AddEntry(ref configs.shortBarWidth, 2f, barSizes.Get("Short Bar Width"))
                .AddEntry(ref configs.mediumBarWidth, 4f, barSizes.Get("Medium Bar Width"))
                .AddEntry(ref configs.longBarWidth, 6f, barSizes.Get("Long Bar Width"))
                .AddEntry(ref configs.bossBarWidth, 13f, barSizes.Get("Boss Bar Width"));

            // Visibility Control
            var visibility = localization["User: Visibility Control"];
            new MyConfigSection(visibility.name, configFile)
                .AddEntry(ref configs.displayMobHpBar, true, visibility.Get("Display Mob HP Bar"))
                .AddEntry(ref configs.displayBossHpBar, true, visibility.Get("Display Boss HP Bar"))
                .AddEntry(ref configs.displayDamageText, true, visibility.Get("Display Damage Text"))
                .AddEntry(ref configs.displayHealText, true, visibility.Get("Display Heal Text"))
                .AddEntry(ref configs.displayHpNumbers, false, visibility.Get("Display Health Numbers"));

            // Health Bar Thresholds
            var thresholds = localization["User: Health Bar Thresholds"];
            new MyConfigSection(thresholds.name, configFile)
                .AddAdvancedEntry(ref configs.minMobHp, 5f, thresholds.Get("Min Mob HP"))
                .AddAdvancedEntry(ref configs.minMediumBarHp, 50f, thresholds.Get("Min Medium Bar HP"))
                .AddAdvancedEntry(ref configs.minLongBarHp, 100f, thresholds.Get("Min Long Bar HP"))
                .AddAdvancedEntry(ref configs.minBossBarHp, 120f, thresholds.Get("Min Boss Bar HP"));

            // Health Bar Shape
            var shapes = localization["User: Health Bar Shapes"];
            new MyConfigSection(shapes.name, configFile)
                .AddEntry(ref configs.healthBarShape, HealthBarShape.Diamond, shapes.Get("Health Bar Shape"));

            // Health Bar Colors
            var colors = localization["User: Health Bar Colors"];
            new MyConfigSection(colors.name, configFile)
                .AddEntry(ref configs.hpColor, ColourPalette.HP, colors.Get("HP Color"))
                .AddDebugOnlyEntry(ref configs.lifebloodHpColor, ColourPalette.Hydro, colors.Get("Lifeblood HP Color"))
                .AddEntry(ref configs.delayedEffectColor, ColourPalette.DelayedEffect, colors.Get("Delayed Effect Color"))
                .AddEntry(ref configs.hpBarBackgroundColor, ColourPalette.HpBarBackground, colors.Get("HP Bar Background Color"))
                .AddEntry(ref configs.hpNumberColor, ColourPalette.HpNumber, colors.Get("HP Number Color"));

            // Health Bar Font Size
            var fontSizes = localization["User: Health Bar Font Size"];
            new MyConfigSection(fontSizes.name, configFile)
                .AddSliderEntry(ref configs.hpNumberFontSizeScaler, 1f, fontSizes.Get("HP Number Font Size Scaler"), minValue: 0.1f, maxValue: 2f)
                .AddSliderEntry(ref configs.bossNameFontSizeScaler, 1f, fontSizes.Get("Boss Name Font Size Scaler"), minValue: 0.1f, maxValue: 2f);

            // Damage Text Colors
            var textColors = localization["User: Damage Text Colors"];
            new MyConfigSection(textColors.name, configFile)
                .AddEntry(ref configs.defaultColor, ColourPalette.HornetDress, textColors.Get("Default Color"))
                .AddEntry(ref configs.critHitColor, ColourPalette.Geo, textColors.Get("Crit Hit Color"))
                .AddEntry(ref configs.poisonColor, ColourPalette.Electro, textColors.Get("Poison Color"))
                .AddEntry(ref configs.fireColor, ColourPalette.Pyro, textColors.Get("Fire Color"))
                .AddEntry(ref configs.healTextColor, ColourPalette.HealTextColor, textColors.Get("Heal Color"));

            // Damage Text Settings
            var damageTextSettings = localization["User: Damage Text Settings"];
            new MyConfigSection(damageTextSettings.name, configFile)
                .AddSliderEntry(ref configs.damageFontSizeScaler, 1f, damageTextSettings.Get("Damage Font Scaler"), minValue: 0.1f, maxValue: 2f)
                .AddDebugOnlyEntry(ref configs.weightOfNewHit, 0.2f, damageTextSettings.Get("Weight Of New Hit"));

            // Font Configs
            var fontSettings = localization["User: Font Settings"];
            new MyConfigSection(fontSettings.name, configFile)
                .AddEntry(ref configs.damageFont, FontOption.SmileySans, fontSettings.Get("Damage Font"))
                .AddEntry(ref configs.damageOsFontName, "Arial", fontSettings.Get("Damage OS Font Name"))
                .AddEntry(ref configs.hpBarFont, FontOption.SmileySans, fontSettings.Get("HP Bar Font"))
                .AddEntry(ref configs.hpBarOsFontName, "Arial", fontSettings.Get("HP Bar OS Font Name"))
                .AddEntry(ref configs.enableTextOutline, true, fontSettings.Get("Enable Text Outline"));

            // Developer Settings
            var visibilitySettings = localization["Dev: Visibility Controller Settings"];
            new MyConfigSection(visibilitySettings.name, configFile)
                .AddDebugOnlyEntry(ref configs.maxZPosition, 1.1f, visibilitySettings.Get("Max Z Position"))
                .AddDebugOnlyEntry(ref configs.visibleCacheSeconds, 0.5f, visibilitySettings.Get("Visible Cache Seconds"))
                .AddDebugOnlyEntry(ref configs.invisibleCacheSeconds, 0.5f, visibilitySettings.Get("Invisible Cache Seconds"))
                .AddDebugOnlyEntry(ref configs.infHp, 10000f, visibilitySettings.Get("Infinite HP Threshold"))
                .AddDebugOnlyEntry(ref configs.spriteTrackerZOffset, -1.5f, visibilitySettings.Get("Sprite Tracker Z Offset"))
                .AddDebugOnlyEntry(ref configs.textOutlineBrightnessMultiplier, TextOutlineEffect.DefaultBrightnessMultiplier, "Text Outline Brightness Multiplier", "HSV value (brightness) multiplier for colored text outlines (white/gray always uses black)")
                .AddDebugOnlyEntry(ref configs.textOutlineSaturationMultiplier, TextOutlineEffect.DefaultSaturationMultiplier, "Text Outline Saturation Multiplier", "HSV saturation multiplier for colored text outlines (lower = more muted/dim)")
                .AddDebugOnlyEntry(ref configs.textOutlineThicknessRatio, TextOutlineEffect.DefaultThicknessRatio, "Text Outline Thickness Ratio", "Outline offset relative to text fontSize (0 disables outline)");



        }
    }
}