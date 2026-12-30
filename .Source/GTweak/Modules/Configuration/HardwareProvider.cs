using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GTweak.Modules.Common;
using GTweak.Modules.Helpers;
using Microsoft.Win32;

namespace GTweak.Modules.Configuration
{
    internal sealed class HardwareProvider : NetworkProvider
    {
        private static readonly EnumerationOptions WmiOptions = new EnumerationOptions
        {
            ReturnImmediately = true,
            Rewindable = false,
            Timeout = TimeSpan.FromSeconds(5)
        };

        internal static bool isMsftAvailable = false;

        internal static (string Code, string Tag) GetCurrentSystemLang()
        {
            CultureInfo culture = CultureInfo.CurrentUICulture;
            string code = culture.TwoLetterISOLanguageName.ToLowerInvariant();

            return (code, code switch
            {
                "be" => "ru",
                _ => GlobalOptions.AvailableLangs.FirstOrDefault(locale => string.Equals(locale, culture.Name, StringComparison.OrdinalIgnoreCase)) ?? (GlobalOptions.AvailableLangs.Contains(code, StringComparer.OrdinalIgnoreCase) ? code : "en")
            });
        }

        internal ImageSource GetProfileImage()
        {
            try
            {
                string avatarPath = RegistryHelper.GetValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{WindowsIdentity.GetCurrent().User?.Value}", "Image1080", string.Empty);

                if (!string.IsNullOrWhiteSpace(avatarPath) && File.Exists(avatarPath) && new FileInfo(avatarPath).Length != 0)
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(avatarPath, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            return (ImageSource)Application.Current.Resources["Icon_ProfileAvatar"];
        }

        internal string GetProfileName()
        {
            string nameProfile = string.Empty;

            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", $"select FullName from Win32_UserAccount where domain='{Environment.UserDomainName}' and name='{Environment.UserName.ToLowerInvariant()}'", WmiOptions))
            {
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        nameProfile = managementObj["FullName"] as string;
                    }
                }
            }

            return !string.IsNullOrWhiteSpace(nameProfile) ? nameProfile : Environment.UserName.ToLowerInvariant();
        }

        internal void GetHardwareData()
        {
            Task.Run(() =>
            {
                try
                {
                    using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\microsoft\windows\storage", "select FriendlyName from MSFT_PhysicalDisk", WmiOptions);
                    using ManagementObjectCollection results = searcher.Get();
                    isMsftAvailable = results?.Count > 0;

                }
                catch { isMsftAvailable = false; }

                Parallel.Invoke(
                    () => GetWallpaperImage(),
                    () => GetBiosInfo(),
                    () => GetMotherboardInfo(),
                    () => GetProcessorInfo(),
                    () => GetGraphicsInfo(),
                    () => GetPrimaryRefreshRate(),
                    () => GetMemoryInfo(),
                    () => RefreshDevicesData()
                );
            });
        }

        internal void RefreshDevicesData(DeviceType deviceType = DeviceType.All)
        {
            if (deviceType == DeviceType.Storage || deviceType == DeviceType.All)
            {
                Storage = GetStorageDevices();
                RefreshStorageSpace();
            }

            if (deviceType == DeviceType.StorageSpace)
            {
                RefreshStorageSpace();
            }

            if (deviceType == DeviceType.Audio || deviceType == DeviceType.All)
            {
                AudioDevices = GetAudioDevices();
            }

            if (deviceType == DeviceType.Network || deviceType == DeviceType.All)
            {
                NetworkAdapters = GetNetworkAdapters();
            }
        }

        private void GetWallpaperImage()
        {
            try
            {
                string wallpaperPath = RegistryHelper.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", string.Empty);

                string filePath = !string.IsNullOrWhiteSpace(wallpaperPath) && File.Exists(wallpaperPath) ? wallpaperPath :
                    Directory.GetFiles(PathTargets.Folders.WallpaperCache, "TranscodedWallpaper*").Select(f => new FileInfo(f)).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(filePath, UriKind.Absolute);
                    bmp.DecodePixelWidth = 200;
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bmp.EndInit();
                    bmp.Freeze();
                    Wallpaper = bmp;
                }
                else
                {
                    Wallpaper = null;
                }
            }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                Wallpaper = null;
            }
        }

        internal void GetOperatingSystemInfo()
        {
            string regPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            int revisionNumber = RegistryHelper.GetValue(regPath, "UBR", 0);
            string release = RegistryHelper.GetValue(regPath, "DisplayVersion", string.Empty);

            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Caption, Description, OSArchitecture, BuildNumber, Version from Win32_OperatingSystem", WmiOptions))
            {
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        string data = new string[] { "Caption", "Description" }.Select(p => managementObj[p] as string).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? string.Empty;
                        OS.Name = $"{(data.Contains('W') ? data.Substring(data.IndexOf('W')) : data)} {Regex.Replace(managementObj["OSArchitecture"]?.ToString() ?? string.Empty, @"\-.+", "-bit")} {(!string.IsNullOrWhiteSpace(release) ? $"({release})" : string.Empty)}\n";
                        OS.Version = $"{managementObj["Version"]?.ToString() ?? "0"}.{revisionNumber}\n";
                        OS.Build = decimal.TryParse($"{Convert.ToString(managementObj["BuildNumber"])}.{revisionNumber}", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal result) ? result : decimal.TryParse(Registry.GetValue(regPath, "CurrentBuild", "0")?.ToString(), out result) ? result : 0;
                    }
                }
            }


            OS.Name = !string.IsNullOrWhiteSpace(OS.Name) ? OS.Name.TrimEnd('\n', '\r') : Registry.GetValue(regPath, "ProductName", "Windows")?.ToString();
            OS.Version = !string.IsNullOrWhiteSpace(OS.Version) ? OS.Version.TrimEnd('\n', '\r') : Registry.GetValue(regPath, "LCUVer", 0)?.ToString();
        }

        /// <summary>
        /// If the manufacturer did not provide a serial number and the obtained value is "Default string", 
        /// then the serial number will not be displayed, similar to the situation with the motherboard.
        /// </summary>
        private void GetBiosInfo()
        {
            try
            {
                string output = CommandExecutor.GetCommandOutput(PathTargets.Executable.BcdEdit).GetAwaiter().GetResult();
                Bios.Mode = output.IndexOf("efi", StringComparison.OrdinalIgnoreCase) >= 0 ? "UEFI" : "Legacy Boot";
            }
            catch { Bios.Mode = string.Empty; }

            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Name, Caption, Description, SMBIOSBIOSVersion, SerialNumber from Win32_BIOS", WmiOptions))
            {
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        string data = new string[] { "Name", "Caption", "Description", "SMBIOSBIOSVersion" }.Select(prop => managementObj[prop] as string).FirstOrDefault(info => !string.IsNullOrEmpty(info)) ?? string.Empty;
                        string dataSN = managementObj["SerialNumber"]?.ToString() ?? string.Empty;

                        Bios.Data = data;
                        Bios.SerialNumber = !string.IsNullOrWhiteSpace(dataSN) && !dataSN.Any(char.IsWhiteSpace) ? dataSN : string.Empty;
                    }
                }
            }

            Bios.Data = Bios.Data.TrimEnd('\n', '\r');
        }

        private void GetMotherboardInfo()
        {
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Manufacturer, Product, Version, SerialNumber from Win32_BaseBoard", WmiOptions))
            {
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        string data = $"{managementObj["Manufacturer"]?.ToString() ?? string.Empty} {managementObj["Product"]?.ToString() ?? string.Empty}";
                        string dataVersion = managementObj["Version"]?.ToString() ?? string.Empty;
                        string dataSN = managementObj["SerialNumber"]?.ToString() ?? string.Empty;
                        Motherboard.Data = $"{data}".Trim();

                        if (!string.IsNullOrWhiteSpace(dataVersion) && !dataVersion.Any(char.IsWhiteSpace))
                        {
                            Motherboard.Version += dataVersion;
                        }
                        else if (!string.IsNullOrWhiteSpace(dataSN) && !dataSN.Any(char.IsWhiteSpace))
                        {
                            Motherboard.SerialNumber += dataSN;
                        }
                    }
                }
            }
            Motherboard.Data = Motherboard.Data.TrimEnd('\n', '\r');


            foreach (string rootPath in new string[] { @"SYSTEM\CurrentControlSet\Enum\PCI", @"SYSTEM\CurrentControlSet\Enum\ACPI" })
            {
                bool isPci = rootPath.IndexOf("PCI", StringComparison.OrdinalIgnoreCase) >= 0;

                List<string> devices = RegistryHelper.GetSubKeyNames<List<string>>(Registry.LocalMachine, rootPath);
                if (devices == null)
                {
                    continue;
                }

                foreach (string deviceId in devices)
                {
                    string devicePath = rootPath + @"\" + deviceId;
                    List<string> instances = RegistryHelper.GetSubKeyNames<List<string>>(Registry.LocalMachine, devicePath);
                    if (instances == null)
                    {
                        continue;
                    }

                    foreach (string instanceId in instances)
                    {
                        string driverRef = RegistryHelper.GetValue($@"HKEY_LOCAL_MACHINE\{devicePath}\{instanceId}", "Driver", string.Empty);

                        if (string.IsNullOrEmpty(driverRef))
                        {
                            continue;
                        }

                        string driverDesc = RegistryHelper.GetValue($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Class\{driverRef}", "DriverDesc", string.Empty);

                        if (string.IsNullOrEmpty(driverDesc) || driverDesc.TrimStart().StartsWith("@", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (isPci ? driverDesc.IndexOf("LPC", StringComparison.OrdinalIgnoreCase) < 0 && driverDesc.IndexOf("eSPI", StringComparison.OrdinalIgnoreCase) < 0 : driverDesc.IndexOf("Qualcomm", StringComparison.OrdinalIgnoreCase) < 0 && driverDesc.IndexOf("Snapdragon", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        string chipset = ParseChipset(driverDesc) ?? string.Empty;

                        if (!string.IsNullOrWhiteSpace(chipset))
                        {
                            Motherboard.Chipset = chipset;
                            return;
                        }
                    }
                }
            }
        }

        private void GetProcessorInfo()
        {
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Name, CurrentClockSpeed, MaxClockSpeed, NumberOfCores, NumberOfLogicalProcessors from Win32_Processor", WmiOptions))
            {
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        Processor.Data = managementObj["Name"]?.ToString()?.Split('@')[0].Replace("CPU", string.Empty).Trim() ?? string.Empty;
                        Processor.Cores = managementObj["NumberOfCores"]?.ToString() ?? string.Empty;
                        Processor.Threads = managementObj["NumberOfLogicalProcessors"]?.ToString() ?? string.Empty;
                        Processor.Frequency = (managementObj["CurrentClockSpeed"] ?? managementObj["MaxClockSpeed"]) != null ? $"{(Convert.ToDouble(managementObj["CurrentClockSpeed"] ?? managementObj["MaxClockSpeed"]) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)} GHz" : string.Empty;
                    }
                }
            }
            Processor.Data = Processor.Data.TrimEnd('\n', '\r');
        }

        /// <summary>
        /// The maximum video card memory that can be obtained via WMI is 4 GB. Therefore, the memory size is obtained from the registry. 
        /// For discrete video cards or older models, the parameters will have the REG_BINARY type, and for integrated ones, REG_SZ.
        /// </summary>
        private void GetGraphicsInfo()
        {
            static (bool, string, string) GetMemorySize(string name)
            {
                using RegistryKey baseKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                if (baseKey != null)
                {
                    foreach (string subKeyName in baseKey.GetSubKeyNames())
                    {
                        if (subKeyName == "Properties")
                        {
                            continue;
                        }

                        using RegistryKey regKey = baseKey.OpenSubKey(subKeyName);
                        if (regKey != null)
                        {
                            string adapterString = regKey.GetValue("HardwareInformation.AdapterString") as string ?? string.Empty;
                            string driverDesc = regKey.GetValue("DriverDesc") as string ?? string.Empty;
                            object chipTypeValue = regKey.GetValue("HardwareInformation.ChipType");
                            string chipType = chipTypeValue as string ?? (chipTypeValue is byte[] chipTypeBytes ? Encoding.UTF8.GetString(chipTypeBytes) : string.Empty);


                            if ((!string.IsNullOrEmpty(adapterString) && adapterString.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                (!string.IsNullOrEmpty(driverDesc) && driverDesc.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                (!string.IsNullOrEmpty(chipType) && chipType.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                object memorySizeValue = regKey.GetValue("HardwareInformation.qwMemorySize") ?? regKey.GetValue("HardwareInformation.MemorySize");

                                if (memorySizeValue != null)
                                {
                                    ulong memorySize = 0;

                                    if (memorySizeValue is byte[] byteArray)
                                    {
                                        byte[] filledArray = new byte[8];
                                        Array.Copy(byteArray, filledArray, Math.Min(byteArray.Length, filledArray.Length));
                                        memorySize = BitConverter.ToUInt64(filledArray, 0);
                                    }
                                    else
                                    {
                                        memorySize = memorySizeValue switch
                                        {
                                            int intValue => unchecked((uint)intValue),
                                            uint uintValue => uintValue,
                                            long longValue => unchecked((ulong)longValue),
                                            ulong ulongValue => ulongValue,
                                            _ => 0
                                        };
                                    }

                                    return (true, SizeCalculationHelper(memorySize), !string.IsNullOrEmpty(driverDesc) ? driverDesc : chipType);
                                }
                                else
                                {
                                    return (false, string.Empty, string.Empty);
                                }
                            }
                        }
                    }
                }
                return (false, string.Empty, string.Empty);
            }

            using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Name, AdapterRAM, PNPDeviceID from Win32_VideoController", WmiOptions);
            foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
            {
                using (managementObj)
                {
                    string data = managementObj["Name"] as string ?? string.Empty;
                    (bool isFound, string dataMemoryReg, string driverDesc) = GetMemorySize(data);
                    Graphics.Add(new GraphicsInfo
                    {
                        Data = string.IsNullOrEmpty(data) && !string.IsNullOrEmpty(driverDesc) ? driverDesc : data,
                        Memory = isFound && !string.IsNullOrEmpty(dataMemoryReg) ? dataMemoryReg : managementObj["AdapterRAM"] is uint valueRAM ? SizeCalculationHelper(valueRAM) : "N/A"
                    });
                    VendorDetection.Nvidia |= managementObj["PNPDeviceID"]?.ToString().IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
        }

        /// <summary>
        /// The Win32_PhysicalMemory class has a limitation in retrieving the memory name and speed. In these cases, the values will be "Unknown" and "0". 
        /// Under these circumstances, the memory type will be displayed instead of the name, and the speed will not be shown.
        /// </summary>
        private void GetMemoryInfo()
        {
            using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Manufacturer, Name, Caption, Description, Tag, Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType from Win32_PhysicalMemory", WmiOptions);
            foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
            {
                using (managementObj)
                {
                    string speedData = new string[] { "ConfiguredClockSpeed", "Speed" }.Select(prop => managementObj[prop]?.ToString()).FirstOrDefault(s => !string.IsNullOrEmpty(s) && s != "0");
                    string data = new string[] { "Manufacturer", "Name", "Caption", "Description", "Tag" }.Select(prop => managementObj[prop] as string).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && !string.Equals(value, "Unspecified", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                    Memory.Type = HardwareMappings.GetMemoryType(Convert.ToUInt32(managementObj["SMBIOSMemoryType"] ?? 0u));
                    Memory.Modules.Add(new MemoryModuleInfo
                    {
                        Data = data,
                        Frequency = string.IsNullOrEmpty(speedData) ? string.Empty : $"{speedData} MHz",
                        Capacity = SizeCalculationHelper(Convert.ToUInt64(managementObj["Capacity"] ?? 0UL))
                    });
                }
            }
        }

        /// <summary>
        /// The MSFT_PhysicalDisk class may be missing or malfunctioning; in such cases, it will be replaced by the universal Win32_DiskDrive class. 
        /// </summary>
        private List<StorageInfo> GetStorageDevices()
        {
            List<StorageInfo> result = new List<StorageInfo>();

            try
            {
                static string GetStorageType(object mediaType, string deviceId, ushort busType, string interfaceType)
                {
                    string storageType = HardwareMappings.MediaTypeMap.FirstOrDefault(x => x.Keys != null && x.Keys.Any(k => k is string ks && mediaType is string ms ? string.Equals(ks, ms, StringComparison.OrdinalIgnoreCase) : Equals(k, mediaType))).Type ?? StorageTypeLabels.Unspecified;

                    if (isMsftAvailable)
                    {
                        storageType = HardwareMappings.BusTypeMap.FirstOrDefault(map => map.BusType == busType).StorageType ?? StorageTypeLabels.Unspecified;
                    }
                    else
                    {
                        if ((storageType == StorageTypeLabels.Unspecified || storageType == StorageTypeLabels.HDD) && (string.IsNullOrEmpty(interfaceType) || interfaceType.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            return StorageTypeLabels.USB;
                        }
                    }

                    if (storageType != StorageTypeLabels.Unspecified)
                    {
                        string lowLevelType = StorageTypeIdentifier.GetStorageKind(deviceId ?? string.Empty) ?? string.Empty;
                        if (!string.IsNullOrEmpty(lowLevelType) && lowLevelType != StorageTypeLabels.Unspecified)
                        {
                            return lowLevelType;
                        }
                    }

                    if (storageType == StorageTypeLabels.Unspecified && !string.IsNullOrEmpty(deviceId))
                    {
                        return StorageTypeIdentifier.GetStorageKind(deviceId ?? string.Empty) ?? StorageTypeLabels.Unspecified;
                    }

                    return storageType;
                }

                if (isMsftAvailable)
                {
                    using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\microsoft\windows\storage", "select DeviceId, FriendlyName, Model, Description, MediaType, Size, BusType from MSFT_PhysicalDisk", WmiOptions);
                    foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                    {
                        using (managementObj)
                        {
                            string data = new[] { "FriendlyName", "Model", "Description" }.Select(p => managementObj[p] as string).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? string.Empty;
                            ushort mediaType = managementObj["MediaType"] is IConvertible m ? Convert.ToUInt16(m) : (ushort)0;
                            ushort busType = managementObj["BusType"] is IConvertible b ? Convert.ToUInt16(b) : (ushort)0;
                            uint diskIndex = Convert.ToUInt32(managementObj["DeviceId"] ?? 0);
                            string storageType = GetStorageType(mediaType, $@"\\.\PhysicalDrive{diskIndex}", busType, default);

                            result.Add(new StorageInfo
                            {
                                Data = data,
                                Capacity = SizeCalculationHelper(Convert.ToUInt64(managementObj["Size"] ?? 0UL)),
                                StorageType = storageType,
                                DriveLetters = GetDriveLetters(diskIndex)
                            });
                        }
                    }
                }
                else
                {
                    using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select DeviceID, Model, Caption, Size, MediaType, InterfaceType from Win32_DiskDrive", WmiOptions);
                    foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                    {
                        using (managementObj)
                        {
                            string data = new[] { "Model", "Caption" }.Select(p => managementObj[p] as string).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? string.Empty;
                            string mediaType = managementObj["MediaType"]?.ToString() ?? string.Empty;
                            string interfaceType = managementObj["InterfaceType"]?.ToString() ?? string.Empty;
                            string deviceId = managementObj["DeviceID"] as string ?? string.Empty;
                            string storageType = GetStorageType(mediaType, deviceId, default, interfaceType);
                            uint.TryParse(deviceId.Replace(@"\\.\PHYSICALDRIVE", "").Replace(@"\\.\PhysicalDrive", ""), out uint diskIndex);

                            result.Add(new StorageInfo
                            {
                                Data = data,
                                Capacity = SizeCalculationHelper(Convert.ToUInt64(managementObj["Size"] ?? 0UL)),
                                StorageType = storageType,
                                DriveLetters = GetDriveLetters(diskIndex)
                            });
                        }
                    }
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            return result;

        }

        private static List<string> GetDriveLetters(uint diskIndex)
        {
            List<string> letters = new List<string>();

            try
            {
                using ManagementObjectSearcher partSearcher = new ManagementObjectSearcher(@"root\cimv2", $"select DeviceID from Win32_DiskPartition where DiskIndex = {diskIndex}", WmiOptions);
                foreach (ManagementObject partition in partSearcher.Get().Cast<ManagementObject>())
                {
                    using (partition)
                    {
                        string partitionId = partition["DeviceID"]?.ToString() ?? string.Empty;
                        if (string.IsNullOrEmpty(partitionId))
                        {
                            continue;
                        }

                        using ManagementObjectSearcher logicalSearcher = new ManagementObjectSearcher(@"root\cimv2", $"associators of {{Win32_DiskPartition.DeviceID='{partitionId}'}} where AssocClass=Win32_LogicalDiskToPartition", WmiOptions);
                        foreach (ManagementObject logical in logicalSearcher.Get().Cast<ManagementObject>())
                        {
                            using (logical)
                            {
                                string letter = logical["DeviceID"]?.ToString();
                                if (!string.IsNullOrEmpty(letter))
                                {
                                    letters.Add(letter);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            return letters;
        }

        private void RefreshStorageSpace()
        {
            foreach (StorageInfo storageInfo in Storage)
            {
                long totalSize = 0;
                long totalFreeSpace = 0;

                foreach (string letter in storageInfo.DriveLetters)
                {
                    try
                    {
                        DriveInfo drive = new DriveInfo(letter);
                        if (drive.IsReady)
                        {
                            totalSize += drive.TotalSize;
                            totalFreeSpace += drive.TotalFreeSpace;
                        }
                    }
                    catch (Exception ex) { ErrorLogger.LogDebug(ex); }
                }

                if (totalSize > 0)
                {
                    storageInfo.UsedPercent = Math.Round(100 - (double)totalFreeSpace / totalSize * 100, 1);
                    storageInfo.FreeSpace = SizeCalculationHelper((ulong)totalFreeSpace);
                    storageInfo.UsedSpace = SizeCalculationHelper((ulong)(totalSize - totalFreeSpace));
                }
                else
                {
                    storageInfo.UsedPercent = 0;
                    storageInfo.FreeSpace = string.Empty;
                    storageInfo.UsedSpace = string.Empty;
                }
            }
        }

        /// <summary>
        /// Handling the retrieval of device names for USB devices: In WMI, most connected devices are often named "USB Audio Device." 
        /// Therefore, for such devices, the name lookup is performed through the registry. 
        /// The search for an identifier in Win32_PnPEntity is slow, although it is more convenient. However, it is inferior in speed.
        /// </summary>
        private List<AudioDeviceInfo> GetAudioDevices()
        {
            List<AudioDeviceInfo> result = new List<AudioDeviceInfo>();

            try
            {
                static (bool isUsb, string name, bool isCapture) IsUsbAudioDevice(string deviceID)
                {
                    foreach ((string basePath, bool isCapture) in new[] { (@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render", false), (@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture", true) })
                    {
                        using RegistryKey regKey = Registry.LocalMachine.OpenSubKey(basePath);
                        if (regKey != null)
                        {
                            foreach (string subKeyName in regKey.GetSubKeyNames())
                            {
                                string propsPath = $@"HKEY_LOCAL_MACHINE\{basePath}\{subKeyName}\Properties";
                                using RegistryKey subKey = regKey.OpenSubKey(subKeyName + @"\Properties");
                                if (subKey != null)
                                {
                                    string value24 = RegistryHelper.GetValue(propsPath, "{a45c254e-df1c-4efd-8020-67d146a850e0},24", string.Empty);
                                    string value8 = RegistryHelper.GetValue(propsPath, "{a8b865dd-2e3d-4094-ad97-e593a70c75d6},8", string.Empty);
                                    string value5 = RegistryHelper.GetValue(propsPath, "{a8b865dd-2e3d-4094-ad97-e593a70c75d6},5", string.Empty);
                                    string value6 = RegistryHelper.GetValue(propsPath, "{a8b865dd-2e3d-4094-ad97-e593a70c75d6},6", string.Empty);
                                    string valueID = RegistryHelper.GetValue(propsPath, "{b3f8fa53-0004-438e-9003-51a46e139bfc},2", string.Empty);

                                    if (!string.IsNullOrEmpty(valueID) && valueID.IndexOf(deviceID, StringComparison.OrdinalIgnoreCase) >= 0 &&
                                       ((!string.IsNullOrEmpty(value5) && value5.IndexOf("wdma_usb.inf", StringComparison.OrdinalIgnoreCase) >= 0) ||
                                       (!string.IsNullOrEmpty(value8) && value8.IndexOf(@"USB\Class_01", StringComparison.OrdinalIgnoreCase) >= 0) ||
                                       (!string.IsNullOrEmpty(value6) && value6.IndexOf("USBAudio.inf", StringComparison.OrdinalIgnoreCase) >= 0) ||
                                       (!string.IsNullOrEmpty(value24) && value24.IndexOf("usb", StringComparison.OrdinalIgnoreCase) >= 0)))
                                    {
                                        string nameValue6 = RegistryHelper.GetValue(propsPath, "{b3f8fa53-0004-438e-9003-51a46e139bfc},6", string.Empty).Trim();
                                        string typeNameValue2 = RegistryHelper.GetValue(propsPath, "{a45c254e-df1c-4efd-8020-67d146a850e0},2", string.Empty).Trim();
                                        string name = nameValue6.Length > 10 && !string.Equals(nameValue6, typeNameValue2, StringComparison.OrdinalIgnoreCase) ? nameValue6 : $"{typeNameValue2} {nameValue6}";

                                        return (true, name, isCapture);
                                    }
                                }
                            }
                        }
                    }

                    return (false, string.Empty, false);
                }

                using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select DeviceID, Name, Caption, Description, PNPDeviceID from Win32_SoundDevice where Status = 'OK'", WmiOptions);
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        (bool isUsbDevice, string usbName, bool isCapture) = IsUsbAudioDevice(managementObj["DeviceID"]?.ToString() ?? string.Empty);

                        if (isUsbDevice && !string.IsNullOrEmpty(usbName))
                        {
                            result.Add(new AudioDeviceInfo { Data = usbName, IsCapture = isCapture });
                        }
                        else if (new[] { "Name", "Caption", "Description" }.Select(prop => managementObj[prop] as string).FirstOrDefault(info => !string.IsNullOrEmpty(info)) is string wmiName)
                        {
                            result.Add(new AudioDeviceInfo { Data = wmiName, IsCapture = false });
                        }

                        VendorDetection.Realtek |= (managementObj["PNPDeviceID"]?.ToString().IndexOf("VEN_10EC", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;
                    }
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            return result;
        }

        private List<NetworkAdapterInfo> GetNetworkAdapters()
        {
            List<NetworkAdapterInfo> result = new List<NetworkAdapterInfo>();

            try
            {
                using ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\cimv2", "select Name, Description, ProductName, Manufacturer, NetConnectionStatus from Win32_NetworkAdapter where NetConnectionStatus=2 or NetConnectionStatus=7", WmiOptions);
                foreach (ManagementObject managementObj in searcher.Get().Cast<ManagementObject>())
                {
                    using (managementObj)
                    {
                        string name = new string[] { "Name", "Description", "ProductName", "Manufacturer" }.Select(prop => managementObj[prop]?.ToString()).FirstOrDefault(info => !string.IsNullOrEmpty(info)) ?? string.Empty;
                        ushort status = managementObj["NetConnectionStatus"] is IConvertible s ? Convert.ToUInt16(s) : (ushort)7;

                        if (!string.IsNullOrEmpty(name))
                        {
                            result.Add(new NetworkAdapterInfo { Data = name, IsConnected = status == 2 });
                        }
                    }
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            return result;
        }

        private static string SizeCalculationHelper<T>(T sizeInBytes) where T : struct, IConvertible
        {
            decimal bytes = ((IConvertible)sizeInBytes).ToDecimal(null);

            foreach (string unit in new[] { "B", "KB", "MB", "GB", "TB" })
            {
                if (bytes < 1024 || unit == "TB")
                {
                    return unit == "TB" ? $"{Math.Round(bytes, 2):G} {unit}" : $"{Math.Round(bytes):N0} {unit}";
                }
                bytes /= 1024;
            }

            return $"{Math.Round(bytes, 2):G} TB";
        }

        private string ParseChipset(string rawCaption)
        {
            if (!string.IsNullOrWhiteSpace(rawCaption))
            {
                Match match = Regex.Match(rawCaption, @"\((?<res>(?=[^)]*\d)[^)]{3,})\)|\b(?<res>[A-Z]{1,2}\d{2,4}[A-Z]?)\b");
                if (match.Success)
                {
                    return match.Groups["res"].Value;
                }

                string clean = Regex.Replace(rawCaption, @"\([RTMtm]+\)|(?i:\b(Intel|AMD|NVIDIA|VIA|Series|Chipset|Family|LPC|eSPI|Controller|Interface|Bridge|Host|Standard)\b)", "");
                clean = Regex.Replace(clean, @"[()\[\]\-\s/]+", " ").Trim();

                return clean.Length > 2 ? clean : rawCaption;
            }

            return string.Empty;
        }
    }
}
