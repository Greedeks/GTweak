using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GTweak.Modules.Common;
using GTweak.Modules.Helpers;
using GTweak.Modules.Storage;
using GTweak.Modules.Tweaks;
using Newtonsoft.Json.Linq;

namespace GTweak.Modules.Managers
{
    internal static class JsonConfigManager
    {
        private static readonly (string Key, string Value)[] Signature =
        {
            ("Software", "GTweak"),
            ("Author", "Greedeks")
        };

        internal enum ConfigStatus { Invalid, Empty, Valid }

        internal enum Section { Confidentiality, Interface, Packages, Services, System }

        private static readonly object _fileLock = new object();

        internal static JObject Load(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return null;
            }

            try { return JObject.Parse(File.ReadAllText(filePath)); }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                return null;
            }
        }

        internal static void Save(JObject root, string targetPath)
        {
            if (root != null && !string.IsNullOrWhiteSpace(targetPath))
            {
                try { File.WriteAllText(targetPath, root.ToString()); }
                catch (Exception ex) { ErrorLogger.LogDebug(ex); }
            }
        }

        internal static void Write<T>(Section section, string tweakName, T value)
        {
            if (string.IsNullOrWhiteSpace(tweakName))
            {
                return;
            }

            lock (_fileLock)
            {
                try
                {
                    FileDirectoryHelper.CreateDirectory(PathTargets.Folders.Workspace);

                    JObject root = Load(PathTargets.Files.BackupConfig) ?? new JObject();

                    EnsureHeader(root);

                    string sectionName = section.ToString();

                    if (!(root[sectionName] is JObject sectionObject))
                    {
                        sectionObject = new JObject();
                        root[sectionName] = sectionObject;
                    }

                    sectionObject[tweakName] = value != null ? JToken.FromObject(value) : JValue.CreateNull();

                    File.WriteAllText(PathTargets.Files.BackupConfig, root.ToString());
                }
                catch (Exception ex) { ErrorLogger.LogDebug(ex); }
            }
        }

        internal static void Remove(Section section, string tweakName, JObject root)
        {
            if (root?[section.ToString()] is JObject sec)
            {
                sec.Remove(tweakName);
            }
        }

        internal static IEnumerable<(string Name, string Value)> GetEntries(Section section, JObject root)
        {
            if (root?[section.ToString()] is JObject sec)
            {
                foreach (JProperty prop in sec.Properties())
                {
                    yield return (prop.Name, prop.Value.ToString());
                }
            }
        }

        internal static ConfigStatus Validate(JObject root, out string invalidSetting)
        {
            invalidSetting = null;
            if (root == null) return ConfigStatus.Invalid;

            foreach (var (key, expected) in Signature)
            {
                if (root[key]?.Type != JTokenType.String ||
                    !string.Equals((string)root[key], expected, StringComparison.OrdinalIgnoreCase))
                {
                    return ConfigStatus.Invalid;
                }
            }

            bool hasSettings = false;
            foreach (JProperty property in root.Properties())
            {
                string name = property.Name;
                if (Signature.Any(field => field.Key == name)) continue;
                if (!Enum.IsDefined(typeof(Section), name) || !(property.Value is JObject settings))
                {
                    invalidSetting = name;
                    return ConfigStatus.Invalid;
                }

                Section section = (Section)Enum.Parse(typeof(Section), name);
                foreach (JProperty entry in settings.Properties())
                {
                    if (!IsValidSetting(section, entry.Name, entry.Value))
                    {
                        invalidSetting = entry.Path;
                        return ConfigStatus.Invalid;
                    }

                    // EdgeWebView is an option for Edge, not a standalone action.
                    if (section != Section.Packages || entry.Name != "EdgeWebView") hasSettings = true;
                }
            }

            return hasSettings ? ConfigStatus.Valid : ConfigStatus.Empty;
        }

        private static bool IsValidSetting(Section section, string name, JToken value)
        {
            bool boolean = value.Type == JTokenType.Boolean;
            switch (section)
            {
                case Section.Confidentiality:
                    return boolean && Enum.IsDefined(typeof(ConfidentialityTweaks.Toggle), name);
                case Section.Services:
                    return boolean && Enum.IsDefined(typeof(ServicesTweaks.Toggle), name);
                case Section.Packages:
                    return boolean && (name == "EdgeWebView" || PackageStorage.PackagesDetails.Keys.Contains(name, StringComparer.Ordinal));
                case Section.Interface:
                    if (boolean)
                    {
                        return Enum.IsDefined(typeof(InterfaceTweaks.Toggle), name) ||
                               Enum.IsDefined(typeof(InterfaceTweaks.Checkbox), name);
                    }
                    if (value.Type != JTokenType.String) return false;
                    switch (name)
                    {
                        case nameof(InterfaceTweaks.Picker.TaskbarPosition):
                            string position = (string)value;
                            return position.Length == 1 && position[0] >= '0' && position[0] <= '3';
                        case nameof(InterfaceTweaks.Picker.CursorSelection):
                        case nameof(InterfaceTweaks.Picker.Tooltip):
                            string[] rgb = ((string)value).Split(' ');
                            return rgb.Length == 3 && rgb.All(part => byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _));
                        default:
                            return false;
                    }
                case Section.System:
                    if (boolean) return Enum.IsDefined(typeof(SystemTweaks.Toggle), name);
                    if (value.Type != JTokenType.Integer || !uint.TryParse(value.ToString(), out uint number)) return false;
                    return name switch
                    {
                        nameof(SystemTweaks.Slider.MouseSensitivity) => number <= 20,
                        nameof(SystemTweaks.Slider.KeyboardDelay) => number <= 3,
                        nameof(SystemTweaks.Slider.KeyboardSpeed) => number <= 31,
                        _ => false
                    };
                default:
                    return false;
            }
        }

        private static void EnsureHeader(JObject root)
        {
            for (int i = Signature.Length - 1; i >= 0; i--)
            {
                if (root[Signature[i].Key] == null)
                {
                    root.AddFirst(new JProperty(Signature[i].Key, Signature[i].Value));
                }
            }
        }
    }
}