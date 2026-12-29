using System;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using GTweak.Modules.Common;
using GTweak.Modules.Helpers;
using GTweak.Modules.Managers;
using Microsoft.Win32;

namespace GTweak.Modules.Maintenance
{
    internal sealed class SystemRestoreService : TaskSchedulerManager
    {
        [DllImport("srclient.dll")]
        private static extern int DisableSR([MarshalAs(UnmanagedType.LPWStr)] string Drive);
        [DllImport("srclient.dll")]
        private static extern int SRRemoveRestorePoint(int index);
        private static readonly object CreationLock = new object();
        private readonly ManagementClass _restorePoint = new ManagementClass(new ManagementScope(@"\\localhost\root\default"), new ManagementPath("SystemRestore"), new ObjectGetOptions());
        private ManagementBaseObject _inParams;

        internal bool IsPointCreationAllowed => RegistryHelper.CheckValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval", "0");

        internal void CreateRestorePoint()
        {
            lock (CreationLock)
            {
                CreateRestorePointCore();
            }
        }

        private void CreateRestorePointCore()
        {
            try
            {
                if (!IsPointCreationAllowed && !EnableRestorePoint("error_point_noty"))
                {
                    return;
                }

                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"\\localhost\root\default", "SELECT Description, SequenceNumber FROM SystemRestore", new EnumerationOptions { ReturnImmediately = true }))
                {
                    foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                    {
                        using (managementObj)
                        {
                            string description = managementObj["Description"] as string;
                            if (!string.IsNullOrEmpty(description) && description.IndexOf("GTweak", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                SRRemoveRestorePoint(Convert.ToInt32(managementObj["SequenceNumber"]));
                            }
                        }
                    }
                }

                _inParams = _restorePoint.GetMethodParameters("CreateRestorePoint");
                if (_inParams == null)
                {
                    NotificationManager.Warn("error_point_noty").Perform();
                    return;
                }

                _inParams["Description"] = (string)Application.Current.Resources["textpoint_more"];
                _inParams["EventType"] = 100;
                _inParams["RestorePointType"] = 12;
                using RegistryKey key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", true);
                bool created = WithTemporaryInterval(key, () =>
                {
                    using ManagementBaseObject output = _restorePoint.InvokeMethod("CreateRestorePoint", _inParams, null);
                    return output?["ReturnValue"] is uint code && code == 0;
                });

                if (created)
                {
                    NotificationManager.Info("success_point_noty").WithDelay(300).Perform();
                }
                else
                {
                    NotificationManager.Warn("error_point_noty").WithDelay(300).Perform();
                }
            }
            catch { NotificationManager.Warn("error_point_noty").Perform(); }
            finally
            {
                _inParams?.Dispose();
                _inParams = null;
            }
        }

        private static bool WithTemporaryInterval(RegistryKey key, Func<bool> create)
        {
            const string name = "SystemRestorePointCreationFrequency";
            bool exists = key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase);
            object previous = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            RegistryValueKind kind = exists ? key.GetValueKind(name) : RegistryValueKind.Unknown;
            if (exists ? previous == null || kind == RegistryValueKind.Unknown : previous != null)
            {
                throw new InvalidDataException("Cannot preserve the restore point interval.");
            }

            key.SetValue(name, 0, RegistryValueKind.DWord);
            try
            {
                return create();
            }
            finally
            {
                if (exists)
                {
                    key.SetValue(name, previous, kind);
                }
                else
                {
                    key.DeleteValue(name, false);
                }
            }
        }

        internal void StartRecovery()
        {
            try
            {
                if (!IsPointCreationAllowed && !EnableRestorePoint("error_recovery_noty"))
                {
                    return;
                }

                CommandExecutor.RunCommand("/c rstrui.exe");
            }
            catch { NotificationManager.Warn("error_recovery_noty").Perform(); }
        }

        internal void DisableRestorePoint()
        {
            SetTaskState(false, restoreTask);

            CommandExecutor.RunCommand("/c sc config wbengine start= disabled && sc config swprv start= disabled && sc config vds start= disabled && sc config VSS start= disabled");

            RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients", "{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}");

            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"\\localhost\root\default", "SELECT SequenceNumber FROM SystemRestore", new EnumerationOptions { ReturnImmediately = true }))
            {
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        SRRemoveRestorePoint(Convert.ToInt32(managementObj["SequenceNumber"]?.ToString()));
                    }
                }
            }

            DisableSR(PathTargets.Folders.SystemDrive + @"\\");
        }

        internal bool EnableRestorePoint(string errorKey = "error_recovery_noty")
        {
            try
            {
                RegistryHelper.DeleteFolderTree(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore");

                SetTaskState(true, restoreTask);

                CommandExecutor.RunCommand("/c sc config wbengine start= demand && sc config swprv start= demand && sc config vds start= demand && sc config VSS start= demand");

                ManagementBaseObject inParams = _restorePoint.GetMethodParameters("Enable");

                if (inParams == null)
                {
                    NotificationManager.Warn(errorKey).Perform();
                    return false;
                }

                inParams["WaitTillEnabled"] = true;
                inParams["Drive"] = Path.GetPathRoot(Environment.SystemDirectory);

                ManagementBaseObject outParams = _restorePoint.InvokeMethod("Enable", inParams, null);

                if (outParams == null || !(outParams["ReturnValue"] is uint retCode) || retCode != 0)
                {
                    NotificationManager.Warn(errorKey).Perform();
                    return false;
                }

                return true;
            }
            catch (Exception)
            {
                NotificationManager.Warn(errorKey).Perform();
                return false;
            }
        }
    }
}