using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Text;
using GTweak.Modules.Helpers;
using GTweak.Modules.Managers;
using Microsoft.Win32;

namespace GTweak.Modules.Maintenance
{
    internal sealed class RegistryExporter
    {
        internal readonly string[] RegistryPaths =
        {
            @"HKEY_CLASSES_ROOT\*\shellex",
            @"HKEY_CLASSES_ROOT\CLSID",
            @"HKEY_CLASSES_ROOT\Wow6432Node\CLSID",
            @"HKEY_CLASSES_ROOT\AppID",
            @"HKEY_CURRENT_USER\Software",
            @"HKEY_CURRENT_USER\System",
            @"HKEY_CURRENT_USER\Control Panel",
            @"HKEY_USERS\.DEFAULT\Control Panel",
            @"HKEY_USERS\S-1-5-19\Control Panel",
            @"HKEY_USERS\S-1-5-20\Control Panel",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies",
            @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Clients"
        };

        private static bool RegistryKeyExists(string fullPath)
        {
            int index = fullPath.IndexOf('\\');
            if (index < 0)
            {
                return false;
            }

            string hive = fullPath.Substring(0, index);
            string subKey = fullPath.Substring(index + 1);

            RegistryKey baseKey = hive switch
            {
                "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
                "HKEY_CURRENT_USER" => Registry.CurrentUser,
                "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
                "HKEY_USERS" => Registry.Users,
                "HKEY_CURRENT_CONFIG" => Registry.CurrentConfig,
                _ => null
            };

            if (baseKey == null)
            {
                return false;
            }

            using RegistryKey key = baseKey.OpenSubKey(subKey);
            return key != null;
        }

        internal void Export(string fileName)
        {
            try
            {
                WriteBackup(fileName, RegistryPaths.Where(RegistryKeyExists), ExportSection);
            }
            catch
            {
                NotificationManager.Warn("error_reg_exporter_noty").Perform();
                return;
            }
            NotificationManager.Info("success_reg_exporter_noty").WithDelay(500).Perform();
        }

        private static int ExportSection(string path, string file)
        {
            using Process proc = Process.Start(new ProcessStartInfo("reg.exe", $"EXPORT \"{path}\" \"{file}\" /y")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
            proc.WaitForExit();
            return proc.ExitCode;
        }

        private static void WriteBackup(string fileName, IEnumerable<string> paths, Func<string, string, int> export)
        {
            const string header = "Windows Registry Editor Version 5.00";
            string destination = Path.GetFullPath(fileName);
            string staged = Path.Combine(Path.GetDirectoryName(destination), Path.GetRandomFileName());
            bool hasSections = false;
            var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream)
                using (var writer = new StreamWriter(stream, Encoding.Unicode))
                {
                    writer.WriteLine(header);
                    foreach (string path in paths)
                    {
                        string part = Path.GetTempFileName();
                        try
                        {
                            if (export(path, part) != 0)
                            {
                                throw new IOException($"Registry export failed for {path}.");
                            }

                            using var reader = new StreamReader(part, Encoding.Unicode);
                            if (reader.ReadLine() != header)
                            {
                                throw new InvalidDataException($"Invalid registry export for {path}.");
                            }
                            string first;
                            do { first = reader.ReadLine(); } while (first != null && first.Length == 0);
                            if (!string.Equals(first, $"[{path}]", StringComparison.OrdinalIgnoreCase))
                            {
                                throw new InvalidDataException($"Missing registry key {path}.");
                            }

                            writer.WriteLine();
                            writer.WriteLine(first);
                            string line;
                            while ((line = reader.ReadLine()) != null) { writer.WriteLine(line); }
                            hasSections = true;
                        }
                        finally { FileDirectoryHelper.DeleteFile(part); }
                    }
                    if (!hasSections) { throw new InvalidDataException("No registry keys to export."); }
                }

                if (File.Exists(destination)) { File.Replace(staged, destination, null); }
                else { File.Move(staged, destination); }
            }
            finally
            {
                FileDirectoryHelper.DeleteFile(staged);
            }
        }
    }
}
