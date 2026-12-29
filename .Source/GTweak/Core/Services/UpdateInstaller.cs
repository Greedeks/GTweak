using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using GTweak.Modules.Common;

namespace GTweak.Core.Services
{
    internal static class UpdateInstaller
    {
        internal static async Task InstallAsync(HttpResponseMessage response, string current, string version,
            Action<long, long> progress, Action restart, CancellationToken token)
        {
            long length = response.Content?.Headers.ContentLength ?? 0;
            if (response.StatusCode != HttpStatusCode.OK || length <= 0)
            {
                throw new InvalidDataException("Expected a complete update with a known size.");
            }

            string staged = Path.Combine(Path.GetDirectoryName(current), Path.GetRandomFileName());
            string backup = current + "." + Path.GetFileName(staged) + ".bak";
            bool ownsStagedFile = false;
            try
            {
                using (Stream source = await response.Content.ReadAsStreamAsync())
                using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    ownsStagedFile = true;
                    byte[] buffer = new byte[81920];
                    int count;
                    while ((count = await source.ReadAsync(buffer, 0, buffer.Length, token)) != 0)
                    {
                        if (count > length - file.Position)
                        {
                            throw new InvalidDataException("Update exceeds the advertised length.");
                        }
                        await file.WriteAsync(buffer, 0, count, token);
                        progress(file.Position, length);
                    }
                    if (file.Position != length)
                    {
                        throw new InvalidDataException("Incomplete update download.");
                    }
                }

                token.ThrowIfCancellationRequested();
                if (AssemblyName.GetAssemblyName(staged).Name != typeof(UpdateInstaller).Assembly.GetName().Name ||
                    FileVersionInfo.GetVersionInfo(staged).ProductVersion != $"Build: {version}")
                {
                    throw new InvalidDataException("Unexpected update assembly or version.");
                }

                token.ThrowIfCancellationRequested();
                try
                {
                    File.Replace(staged, current, backup);
                    ownsStagedFile = false;
                }
                catch (IOException)
                {
                    // ReplaceFile can fail after moving the original to the backup path.
                    if (!File.Exists(current) && File.Exists(backup))
                    {
                        File.Copy(backup, current);
                    }
                    throw;
                }

                try { restart(); }
                catch
                {
                    // The running image still holds the backup open. Replace from a copy.
                    File.Copy(backup, staged);
                    ownsStagedFile = true;
                    File.Replace(staged, current, null);
                    ownsStagedFile = false;
                    throw;
                }
            }
            finally
            {
                if (ownsStagedFile)
                {
                    try { File.Delete(staged); }
                    catch (Exception ex) { ErrorLogger.LogDebug(ex); }
                }
            }
        }
    }
}
