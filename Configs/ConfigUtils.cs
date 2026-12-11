using BepInEx.Configuration;
using System.Collections.Generic;

namespace SilkenImpact {
    public readonly struct DebugConfigValue<T> {
        private readonly T defaultValue;
#if DEBUG
        private readonly ConfigEntry<T> entry;

        public DebugConfigValue(ConfigEntry<T> entry, T defaultValue) {
            this.entry = entry;
            this.defaultValue = defaultValue;
        }

        public T Value => entry != null ? entry.Value : defaultValue;
#else
        public DebugConfigValue(T defaultValue) {
            this.defaultValue = defaultValue;
        }

        public T Value => defaultValue;
#endif
    }

    class MyConfigEntry<T> {
        public string Section;
        public string Key;
        public T DefaultValue;
        public string Description;
        public bool IsAdvanced;
        public int Order;
        public bool Browsable;

        public ConfigEntry<T> Bind(ConfigFile config) {
            var entry = config.Bind(Section, Key, DefaultValue, new ConfigDescription(Description, null, new ConfigurationManagerAttributes {
                IsAdvanced = IsAdvanced,
                Order = Order,
                Browsable = Browsable
            }));
            return entry;
        }
    }

    class MyConfigSliderEntry<T> : MyConfigEntry<T> where T : System.IComparable {
        public T MinValue;
        public T MaxValue;

        public new ConfigEntry<T> Bind(ConfigFile config) {
            var entry = config.Bind(Section, Key, DefaultValue, new ConfigDescription(Description, new AcceptableValueRange<T>(MinValue, MaxValue), new ConfigurationManagerAttributes {
                IsAdvanced = IsAdvanced,
                Order = Order,
                Browsable = Browsable
            }));
            return entry;
        }
    }

    class MyConfigSection {
        public string Name { get; }
        public ConfigFile configFile;
        private int _nextOrder = int.MaxValue;

        public MyConfigSection(string name, ConfigFile configFile) {
            Name = name;
            this.configFile = configFile;
        }

        public MyConfigSection AddEntry<T>(ref ConfigEntry<T> entry, T defaultValue, string key, string description, bool isAdvanced = false, bool browsable = true) {
            int order = _nextOrder--;
            var myEntry = new MyConfigEntry<T> {
                Section = Name,
                Key = key,
                DefaultValue = defaultValue,
                Description = description,
                IsAdvanced = isAdvanced,
                Order = order,
                Browsable = browsable
            };
            entry = myEntry.Bind(configFile);
            return this;
        }

        public MyConfigSection AddSliderEntry<T>(ref ConfigEntry<T> entry, T defaultValue, string key, string description, T minValue, T maxValue, bool isAdvanced = false, bool browsable = true) where T : System.IComparable {
            int order = _nextOrder--;
            var myEntry = new MyConfigSliderEntry<T> {
                Section = Name,
                Key = key,
                DefaultValue = defaultValue,
                Description = description,
                IsAdvanced = isAdvanced,
                Order = order,
                Browsable = browsable,
                MinValue = minValue,
                MaxValue = maxValue
            };
            entry = myEntry.Bind(configFile);
            return this;
        }

        public MyConfigSection AddEntry<T>(ref ConfigEntry<T> entry, T defaultValue, (string key, string description) config, bool isAdvanced = false, bool browsable = true) {
            return AddEntry(ref entry, defaultValue, config.key, config.description, isAdvanced, browsable);
        }

        public MyConfigSection AddSliderEntry<T>(ref ConfigEntry<T> entry, T defaultValue, (string key, string description) config, T minValue, T maxValue, bool isAdvanced = false, bool browsable = true) where T : System.IComparable {
            return AddSliderEntry(ref entry, defaultValue, config.key, config.description, minValue, maxValue, isAdvanced, browsable);
        }


        public MyConfigSection AddHiddenEntry<T>(ref ConfigEntry<T> entry, T defaultValue, string key, string description, bool isAdvanced = false) {
            return AddEntry(ref entry, defaultValue, key, description, isAdvanced, false);
        }

        public MyConfigSection AddHiddenEntry<T>(ref ConfigEntry<T> entry, T defaultValue, (string key, string description) config, bool isAdvanced = false) {
            return AddEntry(ref entry, defaultValue, config.key, config.description, isAdvanced, false);
        }

        public MyConfigSection AddAdvancedEntry<T>(ref ConfigEntry<T> entry, T defaultValue, string key, string description, bool browsable = true) {
            return AddEntry(ref entry, defaultValue, key, description, true, browsable);
        }

        public MyConfigSection AddAdvancedEntry<T>(ref ConfigEntry<T> entry, T defaultValue, (string key, string description) config, bool browsable = true) {
            return AddEntry(ref entry, defaultValue, config.key, config.description, true, browsable);
        }

        public MyConfigSection AddDebugOnlyEntry<T>(ref DebugConfigValue<T> entry, T defaultValue, string key, string description) {
#if DEBUG
            ConfigEntry<T> configEntry = null;
            AddEntry(ref configEntry, defaultValue, key, description);
            entry = new DebugConfigValue<T>(configEntry, defaultValue);
#else
            entry = new DebugConfigValue<T>(defaultValue);
#endif
            return this;
        }

        public MyConfigSection AddDebugOnlyEntry<T>(ref DebugConfigValue<T> entry, T defaultValue, (string key, string description) config) {
            return AddDebugOnlyEntry(ref entry, defaultValue, config.key, config.description);
        }

    }
}