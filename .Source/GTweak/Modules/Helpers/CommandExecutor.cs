using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GTweak.Modules.Common;

namespace GTweak.Modules.Helpers
{
    internal static class CommandExecutor
    {
        internal static volatile int PID = 0;

        internal static async Task<string> GetCommandOutput(string command, bool isPowerShell = true)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = isPowerShell ? PathTargets.Executable.PowerShell : PathTargets.Executable.CommandShell,
                Arguments = isPowerShell ? PowerShellCommand(command) : command,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System)
            };

            return await ReadOutputAsync(startInfo, TimeSpan.FromMinutes(2)).ConfigureAwait(false);
        }

        private static async Task<string> ReadOutputAsync(ProcessStartInfo startInfo, TimeSpan timeout)
        {
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Command did not start.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            Task completed = Task.WhenAll(stdout, stderr, process.WaitForExitAsync());

            using var timer = new CancellationTokenSource();
            if (await Task.WhenAny(completed, Task.Delay(timeout, timer.Token)).ConfigureAwait(false) != completed)
            {
                try { if (!process.HasExited) { process.Kill(); } }
                catch (InvalidOperationException) { } // Exited between HasExited and Kill.
                _ = completed.ContinueWith(t => { var error = t.Exception; ErrorLogger.LogDebug(error); },
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                throw new TimeoutException("Timed out waiting for command output.");
            }

            timer.Cancel();
            await completed.ConfigureAwait(false);
            string output = await stdout.ConfigureAwait(false);
            if (process.ExitCode == 0)
            {
                return string.Join(Environment.NewLine, output.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
            }

            return string.Empty;
        }

        internal static void RunCommand(string command, bool isPowerShell = false)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo()
            {
                FileName = isPowerShell ? PathTargets.Executable.PowerShell : PathTargets.Executable.CommandShell,
                Arguments = isPowerShell ? PowerShellCommand(command) : command,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true
            };

            using Process process = new Process { StartInfo = startInfo };
            try { process.Start(); }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static void RunCommandAsTrustedInstaller(string command, bool isPowerShell = false) => TrustedInstaller.CreateProcessTrustedInstaller(PID, isPowerShell ? $"\"{PathTargets.Executable.PowerShell}\" {PowerShellCommand(command)}" : $"\"{PathTargets.Executable.CommandShell}\" {command}");

        internal static Task<uint> InvokeRunCommandAsTrustedInstaller(string command, bool isPowerShell = false) => TrustedInstaller.CreateWaitProcessTrustedInstaller(PID, isPowerShell ? $"\"{PathTargets.Executable.PowerShell}\" {PowerShellCommand(command)}" : $"\"{PathTargets.Executable.CommandShell}\" {command}");

        internal static async Task InvokeRunVisibleProcess(string fileName, string arguments = "", bool isElevationRequired = false)
        {
            if (isElevationRequired)
            {
                await TrustedInstaller.CreateWaitProcessTrustedInstaller(PID, string.IsNullOrWhiteSpace(arguments) ? $"\"{fileName}\"" : $"\"{fileName}\" {arguments}", true).ConfigureAwait(false);
                return;
            }

            ProcessStartInfo startInfo = new ProcessStartInfo()
            {
                FileName = fileName,
                Arguments = arguments,
                WindowStyle = ProcessWindowStyle.Normal,
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = false
            };

            using Process process = new Process { StartInfo = startInfo };
            try
            {
                process.Start();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static async Task InvokeRunCommand(string command, bool isPowerShell = false)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = isPowerShell ? PathTargets.Executable.PowerShell : PathTargets.Executable.CommandShell,
                Arguments = isPowerShell ? PowerShellCommand(command) : command,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using Process process = new Process { StartInfo = startInfo };
            try
            {
                process.Start();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static void RunEncodedPowerShell(string command)
        {
            try
            {
                Process comandoAEjecutar = new Process();
                comandoAEjecutar.StartInfo.FileName = PathTargets.Executable.PowerShell;
                comandoAEjecutar.StartInfo.Arguments = $"-NoLogo -NonInteractive -NoProfile -ExecutionPolicy Bypass -EncodedCommand \"{Convert.ToBase64String(Encoding.Unicode.GetBytes(command))}\"";
                comandoAEjecutar.StartInfo.UseShellExecute = false;
                comandoAEjecutar.StartInfo.RedirectStandardOutput = true;
                comandoAEjecutar.StartInfo.RedirectStandardError = true;
                comandoAEjecutar.StartInfo.CreateNoWindow = true;
                comandoAEjecutar.Start();
                comandoAEjecutar.StandardOutput.ReadToEnd();
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        internal static Task WaitForExitAsync(this Process process)
        {
            if (!process.HasExited)
            {
                var tcs = new TaskCompletionSource<object>();

                void Handler(object s, EventArgs e) => tcs.TrySetResult(null);

                process.EnableRaisingEvents = true;
                process.Exited += Handler;

                tcs.Task.ContinueWith(_ => process.Exited -= Handler, TaskScheduler.Default);

                if (process.HasExited)
                {
                    tcs.TrySetResult(null);
                }

                return tcs.Task;
            }

            return Task.CompletedTask;
        }

        internal static string CleanCommand(string rawCommand)
        {
            if (string.IsNullOrWhiteSpace(rawCommand))
            {
                return string.Empty;
            }

            List<string> lines = string.IsNullOrEmpty(rawCommand) ? new List<string>() : rawCommand.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).Where(line => !string.IsNullOrEmpty(line)).Select(line => Regex.Replace(line, @"\s+", " ")).ToList();

            if (lines.Count == 0)
            {
                return "";
            }

            if (lines.Count == 1)
            {
                return lines[0];
            }

            string separator = rawCommand?.Contains("&&") == true ? " && " : rawCommand?.Contains("&") == true ? " & " : " && ";

            return string.Join(separator, lines);
        }

        private static string PowerShellCommand(string command) => $"-NoLogo -NonInteractive -NoProfile -ExecutionPolicy Bypass -Command \"{command.Replace("\"", "`\"")}\"";
    }
}