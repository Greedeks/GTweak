using System;
using System.Collections.Generic;
using GTweak.Modules.Common;
using Microsoft.Win32;

namespace GTweak.Modules.Helpers
{
    internal sealed class RegistryHelper : TakingOwnership
    {
        private static string GeneralRegistry(RegistryKey registrykey) => registrykey.Name switch
        {
            "HKEY_LOCAL_MACHINE" => @"MACHINE\",
            "HKEY_CLASSES_ROOT" => @"CLASSES_ROOT\",
            "HKEY_CURRENT_USER" => @"CURRENT_USER\",
            "HKEY_USERS" => @"USERS\",
            _ => @"CURRENT_CONFIG\",
        };

        internal static void DeleteValue(RegistryKey registrykey, string subkey, string value, bool isTakingOwner = false)
        {
            try
            {
                using (RegistryKey readKey = registrykey.OpenSubKey(subkey, false))
                {
                    if (readKey?.GetValue(value, null) == null)
                    {
                        return;
                    }
                }

                if (isTakingOwner)
                {
                    GrantAdministratorsAccess($"{GeneralRegistry(registrykey)}{subkey}", SE_OBJECT_TYPE.SE_REGISTRY_KEY);
                }

                using RegistryKey writeKey = registrykey.OpenSubKey(subkey, true);
                writeKey?.DeleteValue(value, false);
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static void Write<T>(RegistryKey registrykey, string subkey, string name, T data, RegistryValueKind kind, bool isTakingOwner = false)
        {
            try
            {
                if (isTakingOwner)
                {
                    GrantAdministratorsAccess($"{GeneralRegistry(registrykey)}{subkey}", SE_OBJECT_TYPE.SE_REGISTRY_KEY);
                }

                using RegistryKey key = registrykey.CreateSubKey(subkey, true);
                key?.SetValue(name, data, kind);
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static void CreateFolder(RegistryKey registrykey, string subkey)
        {
            try { using RegistryKey _ = registrykey.CreateSubKey(subkey); }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static void DeleteFolderTree(RegistryKey registrykey, string subkey, bool isTakingOwner = false)
        {
            try
            {
                if (isTakingOwner)
                {
                    GrantAdministratorsAccess($"{GeneralRegistry(registrykey)}{subkey}", SE_OBJECT_TYPE.SE_REGISTRY_KEY);
                }

                using RegistryKey registryFolder = registrykey.OpenSubKey(subkey, true);
                if (registryFolder != null)
                {
                    foreach (string value in registryFolder.GetValueNames())
                    {
                        try { registryFolder.DeleteValue(value); }
                        catch (Exception ex) { ErrorLogger.LogDebug(ex); }
                    }
                }

                registrykey.DeleteSubKeyTree(subkey, false);
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static bool KeyExists(RegistryKey registryKey, string subKey, bool invert = false)
        {
            using RegistryKey opened = registryKey.OpenSubKey(subKey);
            bool result = opened != null;
            return invert ? !result : result;
        }

        internal static bool CheckValue(string subKey, string valueName, string expectedValue, bool invert = false)
        {
            try
            {
                string value = Registry.GetValue(subKey, valueName, null)?.ToString();
                bool result = !string.Equals(value, expectedValue, StringComparison.OrdinalIgnoreCase);
                return invert ? !result : result;
            }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                return false;
            }
        }

        internal static bool ValueExists(string subKey, string valueName, bool invert = false)
        {
            try
            {
                bool result = Registry.GetValue(subKey, valueName, null) != null;
                return invert ? !result : result;
            }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                return false;
            }
        }

        internal static bool CheckValueBytes(string subkey, string valueName, string expectedValue)
        {
            try
            {
                if (!(Registry.GetValue(subkey, valueName, null) is byte[] bytes))
                {
                    return true;
                }

                return string.Concat(bytes) != expectedValue;
            }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                return true;
            }
        }

        internal static T GetValue<T>(string subKey, string valueName, T defaultValue)
        {
            try
            {
                object value = Registry.GetValue(subKey, valueName, null);

                if (value == null)
                {
                    return defaultValue;
                }

                if (value is T t)
                {
                    return t;
                }

                Type targetType = typeof(T);
                return targetType.IsEnum ? (T)Enum.Parse(targetType, value.ToString()) : (T)Convert.ChangeType(value, targetType);
            }
            catch { return defaultValue; }
        }

        internal static T GetSubKeyNames<T>(RegistryKey baseKey, string subKeyPath) where T : ICollection<string>, new()
        {
            try
            {
                using RegistryKey key = baseKey.OpenSubKey(subKeyPath);
                if (key == null)
                {
                    return new T();
                }

                T result = new T();
                foreach (string name in key.GetSubKeyNames())
                {
                    result.Add(name);
                }

                return result;
            }
            catch { return new T(); }
        }
    }
}