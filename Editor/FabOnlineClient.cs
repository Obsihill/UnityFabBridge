using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace UnityFab.Bridge
{
    internal sealed class FabOnlineListing
    {
        public Guid Id { get; }
        public string Title { get; }
        public string Category { get; }
        public (string Slug, string Name)[] Tags { get; }
        public bool IsFree { get; }
        public string Thumbnail { get; }
        public string Page => "https://www.fab.com/listings/" + Id;

        public FabOnlineListing(Guid id, JObject listing)
        {
            Id = id;
            Title = (string)listing["title"] ?? "Untitled model";
            Category = (string)listing["category"]?["name"] ?? FabCatalog.DefaultCategory;
            Tags = (listing["tags"] as JArray)?.Select(tag => (Slug: (string)tag["slug"], Name: (string)tag["name"]))
                .Where(tag => !string.IsNullOrEmpty(tag.Slug) && !string.IsNullOrEmpty(tag.Name)).ToArray()
                ?? Array.Empty<(string Slug, string Name)>();
            IsFree = (bool?)listing["isFree"] == true;
            Thumbnail = FabOnlineClient.SelectImage(listing["thumbnails"], 256);
        }
    }

    internal static class FabOnlineClient
    {
        public const string SellerPage = "https://www.fab.com/sellers/Quixel%20Megascans";
        public const string EulaPage = "https://www.fab.com/eula";
        private const string Api = "https://www.fab.com/p/agents/";
        private const long MaxArchiveSize = 2L * 1024 * 1024 * 1024;
        private const long MaxExpandedSize = 4L * 1024 * 1024 * 1024;
        private const int MaxImageSize = 3 * 1024 * 1024;
        private static readonly Regex QualitySuffix =
            new Regex(@"[_ .-](low|mid|medium|high|raw|1k|2k|4k|8k)$", RegexOptions.IgnoreCase);
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

        public static async Task<string> GetSeller(CancellationToken token)
        {
            JObject data = await GetJson("sellers/search?q=Quixel%20Megascans&count=5", token);
            var seller = (data["results"] as JArray)?.FirstOrDefault(hit =>
                string.Equals((string)hit["sellerName"], "Quixel Megascans", StringComparison.OrdinalIgnoreCase));
            return (string)seller?["sellerId"] ?? throw new IOException("Fab did not return the Quixel Megascans seller.");
        }

        public static async Task<(List<FabOnlineListing> Items, string Next, string Previous)> Search(string seller, string query,
            string tag, string cursor, CancellationToken token)
        {
            // Fab can return an empty page when the listing type is combined with the FBX or tag filter.
            string url = "listings/search?count=12&asset_formats=fbx&sellers=" + Escape(seller);
            if (!string.IsNullOrWhiteSpace(query))
                url += "&q=" + Escape(query.Trim());
            if (!string.IsNullOrEmpty(tag))
                url += "&tags=" + Escape(tag);
            if (!string.IsNullOrEmpty(cursor))
                url += "&cursor=" + Escape(cursor);
            JObject data = await GetJson(url, token);
            var listings = new List<FabOnlineListing>();
            foreach (JObject listing in ((JArray)data["results"]).OfType<JObject>())
            {
                string type = (string)listing["productType"] ?? (string)listing["listingType"];
                bool offersFbx = (listing["assetFormats"] as JArray)?.Any(format =>
                    (string)format["assetFormatType"]?["code"] == "fbx") == true;
                if (type == "3d-model" && offersFbx && (bool?)listing["isMature"] != true &&
                    Guid.TryParse((string)listing["uid"], out Guid id))
                    listings.Add(new FabOnlineListing(id, listing));
            }
            return (listings, (string)data["cursors"]?["next"], (string)data["cursors"]?["previous"]);
        }

        public static Task<JObject> Details(FabOnlineListing listing, CancellationToken token) =>
            GetJson($"listings/{listing.Id}", token);

        public static string SelectImage(JToken media, int width) =>
            (media as JArray)?.SelectMany(item => (item["images"] as JArray)?.AsEnumerable() ?? Enumerable.Empty<JToken>())
                .Where(image => IsHttps((string)image["url"]))
                .OrderBy(image => Math.Abs(((int?)image["width"] ?? 0) - width))
                .Select(image => (string)image["url"]).FirstOrDefault();

        public static async Task<byte[]> FetchImage(string url, CancellationToken token)
        {
            using var bytes = new MemoryStream();
            await CopyRemote(url, bytes, MaxImageSize, token).ConfigureAwait(false);
            return bytes.ToArray();
        }

        public static FabSource QualityForTextureSize(int textureSize) => textureSize switch
        {
            8192 => FabSource.Raw,
            4096 => FabSource.High,
            2048 => FabSource.Medium,
            _ => FabSource.Low
        };

        internal static string SourceQuality(string filename) =>
            QualitySuffix.Match(Path.GetFileNameWithoutExtension(filename) ?? "").Groups[1].Value;

        internal static FabSource ParseSource(string filename) => SourceQuality(filename).ToLowerInvariant() switch
        {
            "low" or "1k" => FabSource.Low,
            "mid" or "medium" or "2k" => FabSource.Medium,
            "high" or "4k" => FabSource.High,
            "raw" or "8k" => FabSource.Raw,
            _ => FabSource.Auto
        };

        private static string CacheFolder(string root, FabOnlineListing item, FabSource quality)
        {
            string suffix = quality switch
            {
                FabSource.Raw => "-raw",
                FabSource.High => "-high",
                FabSource.Medium => "-mid",
                FabSource.Low => "",
                _ => "-other"
            };
            return Path.Combine(root, item.Id + suffix);
        }

        internal static string FindCachedModel(string root, FabOnlineListing item, FabSource quality)
        {
            string folder = CacheFolder(root, item, quality);
            // 0.2.0 stored nearest-quality fallbacks under the requested name. Never present these as exact.
            foreach (string path in new[] { folder, folder + "-exact" })
            {
                if (!Directory.Exists(path))
                    continue;
                string model = FindModel(path);
                if (model == null)
                    continue;
                var actual = ParseSource(model);
                if (actual == FabSource.Auto || actual == quality)
                    return model;
            }
            return null;
        }

        internal static async Task<JArray> DownloadFiles(FabOnlineListing item, CancellationToken token)
        {
            JObject data = await GetJson($"listings/{item.Id}/download-info?asset_format=fbx&user_accepted_eula=true", token)
                .ConfigureAwait(false);
            return data["downloadInfo"] as JArray ?? new JArray();
        }

        internal static JToken ChooseFile(JArray files, FabSource quality, bool allowFallback)
        {
            int Distance(JToken file)
            {
                var current = ParseSource((string)file["name"]);
                if (current == quality)
                    return 0;
                if (!allowFallback)
                    return int.MaxValue;
                if (current == FabSource.Auto)
                    return 100;
                return 2 * Math.Abs((int)quality - (int)current) + (current > quality ? 1 : 0);
            }
            return files.Where(file => IsHttps((string)file["downloadUrl"]) && IsModelFile(FileExtension(file)) &&
                    Distance(file) < int.MaxValue)
                .OrderBy(Distance).ThenBy(file => (long?)file["fileSize"] ?? long.MaxValue).FirstOrDefault();
        }



        internal static async Task<string> DownloadFile(FabOnlineListing listing, string cacheRoot, JToken file,
            CancellationToken token, IProgress<(string Phase, float Fraction)> progress)
        {
            var quality = ParseSource((string)file["name"]);
            string existing = FindCachedModel(cacheRoot, listing, quality);
            if (existing != null)
                return existing;
            Directory.CreateDirectory(cacheRoot);
            string destination = CacheFolder(cacheRoot, listing, quality);
            if (Directory.Exists(destination))
                destination += "-exact";
            string stage = Path.Combine(cacheRoot, ".download-" + Guid.NewGuid());
            Directory.CreateDirectory(stage);
            try
            {
                string extension = FileExtension(file);
                string temp = Path.Combine(stage, "model" + extension);
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                    await CopyRemote((string)file["downloadUrl"], output, MaxArchiveSize, token, progress).ConfigureAwait(false);

                string extracted = Path.Combine(stage, "source");
                Directory.CreateDirectory(extracted);
                if (extension == ".zip")
                {
                    progress?.Report(("Extracting", -1));
                    await Task.Run(() => Extract(temp, extracted, token), token).ConfigureAwait(false);
                }
                else
                    File.Move(temp, Path.Combine(extracted, "model.fbx"));
                string source = FindModel(extracted) ?? throw new IOException("The Fab download did not contain an FBX.");
                string model = Path.GetRelativePath(extracted, source);
                token.ThrowIfCancellationRequested();
                try { Directory.Move(extracted, destination); }
                catch (IOException) when (FindCachedModel(cacheRoot, listing, quality) != null)
                {
                    return FindCachedModel(cacheRoot, listing, quality);
                }
                return Path.Combine(destination, model);
            }
            catch (System.Net.WebException exception) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException("The Fab download was canceled.", exception, token);
            }
            finally
            {
                try { Directory.Delete(stage, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static string FindModel(string directory) =>
            Directory.EnumerateFiles(directory, "*.fbx", SearchOption.AllDirectories)
                .OrderBy(path => Regex.IsMatch(Path.GetFileNameWithoutExtension(path), @"[_ .-]lod[1-9]\d*$", RegexOptions.IgnoreCase))
                .ThenBy(path => path.Length).ThenBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

        private static void Extract(string archive, string directory, CancellationToken token)
        {
            using var zip = ZipFile.OpenRead(archive);
            if (zip.Entries.Count > 8192 || zip.Entries.Sum(entry => entry.Length) > MaxExpandedSize)
                throw new IOException("The Fab archive is too large to unpack.");

            string root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
            var buffer = new byte[81920];
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                string relative = entry.FullName.Replace('\\', '/');
                string path = Path.GetFullPath(Path.Combine(root, relative));
                if (!path.StartsWith(root, StringComparison.Ordinal) || relative.Contains(':'))
                    throw new IOException("The Fab archive contains an invalid file path.");
                if (relative.EndsWith("/", StringComparison.Ordinal))
                    continue;
                string extension = Path.GetExtension(relative).ToLowerInvariant();
                if (!IsModelFile(extension) && extension is not (".json" or ".png" or ".jpg" or ".jpeg" or ".tga"
                    or ".tif" or ".tiff" or ".exr" or ".psd" or ".bmp"))
                    continue;
                if (extension == ".zip")
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using var input = entry.Open();
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, count);
                }
            }
        }

        private static async Task<JObject> GetJson(string path, CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
            string payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return JObject.Parse(payload);

            string reason = response.ReasonPhrase;
            try { reason = JObject.Parse(payload)["detail"]?.ToString() ?? reason; }
            catch (Newtonsoft.Json.JsonException) { }
            if (response.Headers.RetryAfter?.Delta is TimeSpan wait)
                reason += $" Retry in {Math.Ceiling(wait.TotalSeconds)} seconds.";
            throw new IOException($"Fab returned HTTP {(int)response.StatusCode}: {reason}");
        }

        private static async Task CopyRemote(string url, Stream destination, long limit, CancellationToken token,
            IProgress<(string Phase, float Fraction)> progress = null)
        {
            if (!IsHttps(url))
                throw new IOException("Fab supplied an invalid HTTPS download URL.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                throw new IOException($"Fab content could not be downloaded (HTTP {(int)response.StatusCode}).");

            if (response.Content.Headers.ContentLength > limit)
                throw new IOException("The Fab file exceeds the supported size.");
            using Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buffer = new byte[81920];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long length = response.Content.Headers.ContentLength ?? 0;
            long size = 0;
            int count;
            while ((count = await source.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
            {
                size += count;
                if (size > limit)
                    throw new IOException("The Fab file exceeds the supported size.");
                await destination.WriteAsync(buffer, 0, count, timeout.Token).ConfigureAwait(false);
                if (progress != null && length > 0 && (clock.ElapsedMilliseconds >= 75 || size == length))
                {
                    progress.Report(("Downloading", Math.Min(1f, (float)size / length)));
                    clock.Restart();
                }
            }
            token.ThrowIfCancellationRequested();
            if (length > 0 && size != length)
                throw new IOException("The download ended before the complete file arrived.");
        }

        private static bool IsHttps(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps;

        private static bool IsModelFile(string extension) => extension is ".fbx" or ".zip";

        private static string FileExtension(JToken file)
        {
            string extension = Path.GetExtension((string)file["name"]);
            if (string.IsNullOrEmpty(extension) && file["extension"]?.ToString() is string fallback && fallback.Length > 0)
                extension = "." + fallback.TrimStart('.');
            return extension?.ToLowerInvariant();
        }

        private static string Escape(string text) => Uri.EscapeDataString(text);
    }
}
