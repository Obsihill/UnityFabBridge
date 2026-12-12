using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace UnityFab.Bridge
{
    internal sealed class FabFolderLibrary : IDisposable
    {
        private const double ScanInterval = 4;
        private readonly Dictionary<string, FabCatalogEntry> entries =
            new Dictionary<string, FabCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource scanCancellation;
        private Task<ScanResult> scan;
        private double nextScan;

        private sealed class ScanResult
        {
            public List<FabCatalogEntry> Entries = new List<FabCatalogEntry>();
            public string Warning;
        }

        public string Folder { get; private set; }
        public string Warning { get; private set; }
        public IEnumerable<FabAsset> Assets => entries.Values.Select(entry => entry.Asset);

        public void SetFolder(string path)
        {
            Dispose();
            Folder = path;
            Warning = null;
            entries.Clear();
            nextScan = 0;
        }

        public void RequestScan() => nextScan = 0;

        public bool Poll(double time)
        {
            if (string.IsNullOrEmpty(Folder))
                return false;

            if (scan != null)
            {
                if (!scan.IsCompleted)
                    return false;
                ScanResult result = scan.GetAwaiter().GetResult();
                scan = null;
                scanCancellation.Dispose();
                scanCancellation = null;
                bool warningChanged = Warning != result.Warning;
                Warning = result.Warning;
                bool changed = Merge(result.Entries);
                return warningChanged || changed;
            }

            if (time >= nextScan)
            {
                nextScan = time + ScanInterval;
                scanCancellation = new CancellationTokenSource();
                CancellationToken cancellation = scanCancellation.Token;
                string folder = Folder;
                scan = Task.Run(() => Scan(folder, cancellation));
            }
            return false;
        }

        public void Dispose()
        {
            scanCancellation?.Cancel();
            scanCancellation?.Dispose();
            scanCancellation = null;
            scan = null;
        }

        private bool Merge(List<FabCatalogEntry> discovered)
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool changed = false;
            foreach (FabCatalogEntry item in discovered)
            {
                string path = item.Asset.ModelPath;
                if (!found.Add(path))
                    continue;
                if (entries.TryGetValue(path, out FabCatalogEntry previous) && previous.SameFile(item))
                {
                    if (previous.SameMetadata(item))
                        continue;
                    previous.Asset.Title = item.Asset.Title;
                    previous.Asset.Category = item.Asset.Category;
                    previous.Asset.Tags = item.Asset.Tags;
                }
                else
                    entries[path] = item;
                changed = true;
            }

            foreach (string path in entries.Keys.Where(path => !found.Contains(path)).ToArray())
            {
                entries.Remove(path);
                changed = true;
            }
            return changed;
        }

        private static ScanResult Scan(string root, CancellationToken cancellation)
        {
            var result = new ScanResult();
            try
            {
                var queue = new Stack<string>();
                queue.Push(root);
                while (queue.Count > 0 && !cancellation.IsCancellationRequested)
                {
                    string folder = queue.Pop();
                    try
                    {
                        string[] models = Directory.GetFiles(folder, "*.fbx", FabCatalog.LocalFiles);
                        if (models.Length > 0)
                            result.Entries.AddRange(FabCatalog.ReadFolder(folder, models, Path.GetRelativePath(root, folder)));
                        foreach (string child in Directory.EnumerateDirectories(folder, "*", FabCatalog.LocalFiles))
                        {
                            string name = Path.GetFileName(child);
                            if (!name.StartsWith("__UnityFabPreview", StringComparison.OrdinalIgnoreCase) &&
                                !name.StartsWith("__UnityFabThumbnail", StringComparison.OrdinalIgnoreCase))
                                queue.Push(child);
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        result.Warning = "Some folders are unavailable. Check the registered folder or choose a different one.";
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                result.Warning = "The registered folder could not be read. Choose a different folder.";
            }
            return result;
        }
    }
}
