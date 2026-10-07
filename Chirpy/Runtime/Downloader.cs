using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Chirpy.Runtime
{
    // Background-thread downloads: resumable (.part + Range), verified by
    // SHA-256 before the file gets its final name, so a file at the final path
    // is always complete and genuine.
    public static class Downloader
    {
        private const int kBufferSize = 1 << 20;

        // Headroom kept free on the drive beyond what a download needs.
        private const long kDiskMargin = 512L << 20;

        private static readonly HttpClient s_Client = CreateClient();

        private static HttpClient CreateClient()
        {
            // Mono may not enable TLS 1.2 by default; GitHub and Hugging Face need it.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"{nameof(Chirpy)}-CS2-mod");
            return client;
        }

        // progress(bytesSoFar) is called from the download thread.
        public static async Task DownloadAsync(RemoteFile file, string destination, Action<long> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            var part = destination + ".part";
            long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (existing > file.Size)
            {
                File.Delete(part);
                existing = 0;
            }

            EnsureDiskSpace(destination, file.Size - existing);

            if (existing < file.Size)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, file.Url))
                {
                    if (existing > 0)
                        request.Headers.Range = new RangeHeaderValue(existing, null);

                    using (var response = await s_Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (existing > 0 && response.StatusCode != HttpStatusCode.PartialContent)
                            existing = 0; // Server ignored the range: start over.
                        response.EnsureSuccessStatusCode();

                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = new FileStream(part, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, kBufferSize))
                        {
                            var buffer = new byte[kBufferSize];
                            long total = existing;
                            progress?.Invoke(total);
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                            {
                                await output.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                                total += read;
                                progress?.Invoke(total);
                            }
                        }
                    }
                }
            }

            var actual = HashFile(part, ct);
            if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                throw new InvalidDataException($"Download of {file.Url} is corrupt (SHA-256 {actual}, expected {file.Sha256}). It was deleted; try again.");
            }

            if (File.Exists(destination)) File.Delete(destination);
            File.Move(part, destination);
        }

        // Downloads each archive, then extracts them all into a temporary folder
        // that's renamed into place, so a half-extracted runtime never looks installed.
        public static async Task InstallRuntimeAsync(RuntimeBuild build, Action<long, long> progress, CancellationToken ct)
        {
            var staging = build.Directory + ".staging";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);

            long done = 0;
            long total = build.DownloadSize;
            foreach (var archive in build.Archives)
            {
                var zip = Path.Combine(Paths.Runtimes, Path.GetFileName(new Uri(archive.Url).AbsolutePath));
                var before = done;
                await DownloadAsync(archive, zip, bytes => progress?.Invoke(before + bytes, total), ct).ConfigureAwait(false);
                done += archive.Size;

                ct.ThrowIfCancellationRequested();
                Extract(zip, staging);
                File.Delete(zip);
            }

            if (!File.Exists(Path.Combine(staging, "llama-server.exe")))
                throw new FileNotFoundException("The llama.cpp download has no llama-server.exe; its layout may have changed.");

            if (Directory.Exists(build.Directory)) Directory.Delete(build.Directory, true);
            Directory.Move(staging, build.Directory);
        }

        // Overwrites files an earlier archive extracted, and refuses entries
        // that would land outside the target folder.
        private static void Extract(string zip, string target)
        {
            var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zip))
            {
                foreach (var entry in archive.Entries)
                {
                    var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"Unsafe path in {Path.GetFileName(zip)}: {entry.FullName}");

                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                    {
                        Directory.CreateDirectory(path);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    entry.ExtractToFile(path, true);
                }
            }
        }

        private static string HashFile(string path, CancellationToken ct)
        {
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, kBufferSize))
            {
                var buffer = new byte[kBufferSize];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, read, null, 0);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static void EnsureDiskSpace(string path, long needed)
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path)));
                if (drive.AvailableFreeSpace < needed + kDiskMargin)
                    throw new IOException($"Not enough disk space on {drive.Name}: {FormatBytes(needed)} needed, {FormatBytes(drive.AvailableFreeSpace)} free.");
            }
            catch (ArgumentException)
            {
                // Unusual path (e.g. network share): let the write fail instead.
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes >= 1L << 30) return $"{bytes / (double)(1L << 30):0.0} GB";
            if (bytes >= 1L << 20) return $"{bytes / (double)(1L << 20):0} MB";
            return $"{bytes / 1024.0:0} KB";
        }
    }
}
