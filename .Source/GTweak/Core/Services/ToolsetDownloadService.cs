using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GTweak.Core.Model;
using GTweak.Core.Services.Components;
using GTweak.Modules.Common;
using Newtonsoft.Json.Linq;

namespace GTweak.Core.Services
{
    internal static class ToolsetDownloadService
    {
        private static readonly HttpClient _httpClient;
        private static readonly HashSet<string> _excludedAssetExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".sig", ".sha256", ".asc", ".txt" };
        private static readonly ConcurrentDictionary<string, DownloadSession> _sessions = new ConcurrentDictionary<string, DownloadSession>();

        static ToolsetDownloadService()
        {
            _httpClient = new HttpClient();
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "GTweak");
        }

        internal static DownloadSession GetOrCreateSession(ToolsetModel model) => _sessions.GetOrAdd(!string.IsNullOrWhiteSpace(model.SourceUrl) ? model.SourceUrl : model.AppName, _ => new DownloadSession(model));

        private static readonly Dictionary<string, Func<ToolsetModel, CancellationToken, Task<string>>> _resolvers = new Dictionary<string, Func<ToolsetModel, CancellationToken, Task<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["web"] = ResolveDirectUrl,
            ["github"] = ResolveGitHubUrl,
            ["sourceforge"] = ResolveSourceForgeUrl,
            ["techpowerup"] = ResolveTechPowerUpUrl,
            ["maxon"] = ResolveMaxonUrl,
        };

        internal static async Task<string> GetResolvedDownloadUrl(ToolsetModel model, CancellationToken token = default)
        {
            if (_resolvers.TryGetValue(model.Group, out var resolver))
            {
                return await resolver(model, token);
            }

            throw new HttpRequestException();
        }

        internal static async Task DownloadFile(string url, string destinationPath, string referrer, IProgress<double> progress, CancellationToken ct)
        {
            string tempPath = $"{destinationPath}.download";
            string metadataPath = $"{tempPath}.etag";
            long offset = File.Exists(tempPath) ? new FileInfo(tempPath).Length : 0;
            EntityTagHeaderValue tag = offset > 0 ? ReadValidator(metadataPath, url) : null;
            if (tag == null) offset = 0;

            try
            {
                using HttpResponseMessage response = await RequestFile(url, referrer, offset, tag, ct);
                if (response.StatusCode == HttpStatusCode.OK) offset = 0;

                long? total = offset == 0 ? response.Content.Headers.ContentLength : response.Content.Headers.ContentRange.Length;
                long received = offset;
                int lastProgress = -1;
                void ReportProgress()
                {
                    int percent = total > 0 ? Math.Min(99, (int)(100.0 * received / total.Value)) : 0;
                    if (percent == lastProgress) return;
                    lastProgress = percent;
                    progress?.Report(percent);
                }

                ct.ThrowIfCancellationRequested();
                using (Stream input = await response.Content.ReadAsStreamAsync())
                using (var output = new FileStream(tempPath, offset == 0 ? FileMode.Create : FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    if (offset == 0)
                    {
                        File.Delete(metadataPath);
                        EntityTagHeaderValue current = response.Headers.ETag;
                        if (current != null && !current.IsWeak && current.Tag != "*")
                        {
                            File.WriteAllLines(metadataPath, new[] { ResourceKey(url), current.Tag });
                        }
                    }
                    else
                    {
                        if (output.Length != offset || !tag.Equals(ReadValidator(metadataPath, url)))
                        {
                            throw new HttpRequestException("The partial download changed while waiting for the server.");
                        }
                        output.Position = offset;
                    }

                    ReportProgress();
                    byte[] buffer = new byte[8192];
                    int count;
                    while ((count = await input.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                    {
                        await output.WriteAsync(buffer, 0, count, ct);
                        received += count;
                        ReportProgress();
                    }
                }

                ct.ThrowIfCancellationRequested();
                if (received == offset || (total.HasValue && received != total.Value))
                {
                    throw new HttpRequestException("The download is empty or incomplete.");
                }

                if (File.Exists(destinationPath))
                {
                    File.Replace(tempPath, destinationPath, null);
                }
                else
                {
                    File.Move(tempPath, destinationPath);
                }

                try { File.Delete(metadataPath); }
                catch (Exception ex) { ErrorLogger.LogDebug(ex); }
                progress?.Report(100);
            }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                throw;
            }
        }

        // ETags are scoped to a resource. Do not persist URLs that may contain signed query parameters.
        private static string ResourceKey(string url)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(url)));
        }

        private static EntityTagHeaderValue ReadValidator(string path, string url)
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 8192) return null;
            string[] lines = File.ReadAllLines(path);
            if (lines.Length != 2 || lines[0] != ResourceKey(url) ||
                !EntityTagHeaderValue.TryParse(lines[1], out EntityTagHeaderValue tag) || tag.IsWeak || tag.Tag == "*")
            {
                return null;
            }
            return tag;
        }

        private static async Task<HttpResponseMessage> RequestFile(string url, string referrer, long offset, EntityTagHeaderValue tag, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(referrer)) request.Headers.Referrer = new Uri(referrer);
            if (tag != null)
            {
                request.Headers.Range = new RangeHeaderValue(offset, null);
                request.Headers.IfRange = new RangeConditionHeaderValue(tag);
            }

            HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.OK) return response;

            if (tag != null && (response.StatusCode == HttpStatusCode.PartialContent || response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable))
            {
                ContentRangeHeaderValue range = response.Content.Headers.ContentRange;
                long? length = response.Content.Headers.ContentLength;
                if (response.StatusCode == HttpStatusCode.PartialContent && tag.Equals(response.Headers.ETag) &&
                    range?.Unit == "bytes" && range.From == offset && range.Length > offset &&
                    range.To == range.Length - 1 && (!length.HasValue || length == range.Length - offset))
                {
                    return response;
                }

                // Retry once without a range. A second partial response must not be published as a full file.
                response.Dispose();
                return await RequestFile(url, referrer, 0, null, ct);
            }

            using (response)
            {
                response.EnsureSuccessStatusCode();
                throw new HttpRequestException($"Unexpected download status: {response.StatusCode}");
            }
        }

        private static async Task<string> ResolveDirectUrl(ToolsetModel model, CancellationToken token)
        {
            if (string.IsNullOrEmpty(model.UrlPattern))
            {
                return model.DownloadPath;
            }

            using HttpResponseMessage response = await _httpClient.GetAsync(model.DownloadPath, token);
            response.EnsureSuccessStatusCode();
            string htmlCode = await response.Content.ReadAsStringAsync();
            Match match = Regex.Match(htmlCode, model.UrlPattern, RegexOptions.IgnoreCase);

            if (match.Success)
            {
                string url = match.Value;
                if (Uri.TryCreate(url, UriKind.Relative, out _))
                {
                    if (Uri.TryCreate(new Uri(model.DownloadPath), url, out Uri absoluteUri))
                    {
                        return absoluteUri.ToString();
                    }
                }
                return url;
            }

            throw new HttpRequestException();
        }

        private static async Task<string> ResolveGitHubUrl(ToolsetModel model, CancellationToken token)
        {
            if (!string.IsNullOrEmpty(model.FilePattern) && model.FilePattern.StartsWith("raw:", StringComparison.OrdinalIgnoreCase))
            {
                return $"https://raw.githubusercontent.com/{model.DownloadPath}/master/{model.FilePattern.Substring(4)}";
            }

            string apiUrl = PathTargets.Links.DownloadSources.GitHubLatest(model.DownloadPath);
            using HttpResponseMessage response = await _httpClient.GetAsync(apiUrl, token);

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                {
                    throw new Exception("GitHubRateLimit");
                }

                throw new HttpRequestException();
            }

            string content = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(content);

            if (json["assets"] is JArray assets && assets.Count > 0)
            {
                List<string> urls = assets.Select(a => a["browser_download_url"]?.ToString()).Where(u => !string.IsNullOrEmpty(u)).ToList();

                if (!string.IsNullOrEmpty(model.FilePattern))
                {
                    string matchedUrl = urls.FirstOrDefault(u => Regex.IsMatch(u, model.FilePattern, RegexOptions.IgnoreCase));
                    if (matchedUrl != null)
                    {
                        return matchedUrl;
                    }
                }

                string fallbackUrl = urls.FirstOrDefault(u => !_excludedAssetExtensions.Contains(Path.GetExtension(u)));

                return fallbackUrl ?? urls.FirstOrDefault();
            }
            throw new HttpRequestException();
        }

        private static async Task<string> ResolveSourceForgeUrl(ToolsetModel model, CancellationToken token)
        {
            string projectName = model.DownloadPath;
            Match match = Regex.Match(projectName, @"projects/([^/]+)");
            projectName = match.Success ? match.Groups[1].Value : projectName.Trim('/');

            string bestReleaseUrl = PathTargets.Links.DownloadSources.SourceForgeBest(projectName);
            try
            {
                using HttpResponseMessage response = await _httpClient.GetAsync(bestReleaseUrl, token);
                if (response.IsSuccessStatusCode)
                {
                    string content = await response.Content.ReadAsStringAsync();
                    JObject json = JObject.Parse(content);
                    string filename = json["release"]?["filename"]?.ToString();

                    if (!string.IsNullOrEmpty(filename))
                    {
                        if (string.IsNullOrEmpty(model.FilePattern) || Regex.IsMatch(filename, model.FilePattern, RegexOptions.IgnoreCase))
                        {
                            return PathTargets.Links.DownloadSources.SourceForgeFile(projectName, filename.TrimStart('/'));
                        }
                    }
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            try
            {
                string rssUrl = PathTargets.Links.DownloadSources.SourceForgeRss(projectName);
                using HttpResponseMessage rssResponse = await _httpClient.GetAsync(rssUrl, token);
                rssResponse.EnsureSuccessStatusCode();
                string rssContent = await rssResponse.Content.ReadAsStringAsync();

                MatchCollection rssMatches = Regex.Matches(rssContent, PathTargets.Links.DownloadSources.SourceForgeRssRegex(projectName), RegexOptions.IgnoreCase);

                if (rssMatches.Count > 0)
                {
                    if (!string.IsNullOrEmpty(model.FilePattern))
                    {
                        foreach (Match rssMatch in rssMatches)
                        {
                            string filePath = rssMatch.Groups[1].Value;
                            if (Regex.IsMatch(filePath, model.FilePattern, RegexOptions.IgnoreCase))
                            {
                                return PathTargets.Links.DownloadSources.SourceForgeFile(projectName, filePath.TrimStart('/'));
                            }
                        }
                    }

                    string firstFilePath = rssMatches[0].Groups[1].Value;
                    return PathTargets.Links.DownloadSources.SourceForgeFile(projectName, firstFilePath.TrimStart('/'));
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }

            throw new HttpRequestException();
        }

        private static async Task<string> ResolveTechPowerUpUrl(ToolsetModel model, CancellationToken token)
        {
            using HttpResponseMessage initialResponse = await _httpClient.GetAsync(model.DownloadPath, token);
            initialResponse.EnsureSuccessStatusCode();
            string initialHtml = await initialResponse.Content.ReadAsStringAsync();

            string fileId = null;

            MatchCollection fileMatches = Regex.Matches(initialHtml, @"(?is)<div class=""filename""[^>]*>\s*(?<filename>[^<]+?)\s*</div>.*?name=""id""\s+value=""(?<id>\d+)""");

            if (fileMatches.Count == 0)
            {
                throw new HttpRequestException();
            }

            if (!string.IsNullOrEmpty(model.FilePattern))
            {
                foreach (Match m in fileMatches)
                {
                    string filename = m.Groups["filename"].Value.Trim();
                    if (Regex.IsMatch(filename, model.FilePattern, RegexOptions.IgnoreCase))
                    {
                        fileId = m.Groups["id"].Value;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(fileId))
            {
                fileId = fileMatches[0].Groups["id"].Value;
            }

            FormUrlEncodedContent firstStepPayload = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("id", fileId) });

            using HttpResponseMessage firstResponse = await _httpClient.PostAsync(model.DownloadPath, firstStepPayload, token);
            string serverSelectionHtml = await firstResponse.Content.ReadAsStringAsync();

            MatchCollection serverMatches = Regex.Matches(serverSelectionHtml, @"(?is)<button[^>]+?name=""server_id""[^>]+?value=""(?<sid>\d+)""[^>]*>(?<content>.*?)</button>");

            string closestId = null, lowLoadId = null, firstId = null;

            foreach (Match m in serverMatches)
            {
                string sid = m.Groups["sid"].Value;
                string content = m.Groups["content"].Value;

                firstId ??= sid;

                if (content.IndexOf("closest", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    closestId = sid;
                    break;
                }

                if (lowLoadId == null && content.IndexOf("server-load low", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    lowLoadId = sid;
                }
            }

            FormUrlEncodedContent finalPayload = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("id", fileId), new KeyValuePair<string, string>("server_id", closestId ?? lowLoadId ?? firstId ?? throw new HttpRequestException()) });

            using HttpRequestMessage finalRequest = new HttpRequestMessage(HttpMethod.Post, model.DownloadPath)
            {
                Content = finalPayload
            };

            finalRequest.Headers.Referrer = new Uri(model.DownloadPath);

            using HttpResponseMessage finalResponse = await _httpClient.SendAsync(finalRequest, HttpCompletionOption.ResponseHeadersRead, token);

            return finalResponse.RequestMessage.RequestUri.ToString();
        }

        private static async Task<string> ResolveMaxonUrl(ToolsetModel model, CancellationToken token)
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(model.DownloadPath, token);
            response.EnsureSuccessStatusCode();
            string html = await response.Content.ReadAsStringAsync();

            MatchCollection matches = Regex.Matches(html, @"href=""(?<url>https://[^""]+)""", RegexOptions.IgnoreCase);

            if (matches.Count == 0)
            {
                throw new HttpRequestException();
            }

            string matchedUrl = null;

            if (!string.IsNullOrEmpty(model.FilePattern))
            {
                foreach (Match m in matches)
                {
                    string url = m.Groups["url"].Value;
                    if (Regex.IsMatch(url, model.FilePattern, RegexOptions.IgnoreCase))
                    {
                        matchedUrl = url;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(matchedUrl))
            {
                matchedUrl = matches.Cast<Match>().FirstOrDefault(m => m.Groups["url"].Value.IndexOf("win_x86_64", StringComparison.OrdinalIgnoreCase) >= 0)?.Groups["url"].Value ?? matches[0].Groups["url"].Value;
            }

            return matchedUrl;
        }
    }
}