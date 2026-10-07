using System.Collections.Generic;
using System.IO;
using Colossal.PSI.Environment;

namespace Chirpy.Runtime
{
    // Where Chirpy keeps what it downloads. Deliberately outside Mods/Chirpy:
    // a dev build (DeployWIP) or a Paradox Mods update replaces that folder.
    public static class Paths
    {
        public static string Root => Path.Combine(EnvPath.kUserDataPath, "ModsData", nameof(Chirpy));
        public static string Runtimes => Path.Combine(Root, "runtime");
        public static string Models => Path.Combine(Root, "models");
        public static string Logs => Path.Combine(Root, "logs");
        public static string ServerLog => Path.Combine(Logs, "llama-server.log");
    }

    public sealed class RemoteFile
    {
        public string Url;
        public string Sha256;
        public long Size;

        public RemoteFile(string url, string sha256, long size)
        {
            Url = url;
            Sha256 = sha256;
            Size = size;
        }
    }

    public sealed class RuntimeBuild
    {
        public Setting.AcceleratorMode Accelerator;
        public string Label;
        // Zips extracted into the same folder (CUDA needs its runtime DLLs too).
        public RemoteFile[] Archives;

        public string Directory => Path.Combine(Paths.Runtimes, $"{Catalog.LlamaCppBuild}-{Accelerator.ToString().ToLowerInvariant()}");
        public string ServerExe => Path.Combine(Directory, "llama-server.exe");
        public bool IsInstalled => File.Exists(ServerExe);
        public long DownloadSize
        {
            get
            {
                long total = 0;
                foreach (var a in Archives) total += a.Size;
                return total;
            }
        }
    }

    public sealed class ModelInfo
    {
        public Setting.ModelChoice Choice;
        public string Label;
        public string FileName;
        public RemoteFile File;

        public string LocalPath => Path.Combine(Paths.Models, FileName);
        public bool IsDownloaded => System.IO.File.Exists(LocalPath);
    }

    // Everything Chirpy can download, pinned by hash. Bumping llama.cpp means
    // updating LlamaCppBuild and every archive's URL, hash and size (see
    // docs/chirpy.md, "Updating the pinned downloads").
    public static class Catalog
    {
        public const string LlamaCppBuild = "b11457";

        private const string Release = "https://github.com/ggml-org/llama.cpp/releases/download/" + LlamaCppBuild + "/";

        public static readonly RuntimeBuild[] Runtimes =
        {
            new RuntimeBuild
            {
                Accelerator = Setting.AcceleratorMode.Cpu,
                Label = "llama.cpp (CPU)",
                Archives = new[]
                {
                    new RemoteFile(Release + "llama-" + LlamaCppBuild + "-bin-win-cpu-x64.zip",
                        "ed20ed40e10c04d0853d8acf8700f0e6c1bb8212f0cc70c3a0da13dcbbc1b802", 19_436_652),
                },
            },
            new RuntimeBuild
            {
                Accelerator = Setting.AcceleratorMode.Vulkan,
                Label = "llama.cpp (Vulkan)",
                Archives = new[]
                {
                    new RemoteFile(Release + "llama-" + LlamaCppBuild + "-bin-win-vulkan-x64.zip",
                        "d01301582c711a69b9747b5984710d6ca99e57d95f680d3d33753cec570b4cb6", 33_377_746),
                },
            },
            new RuntimeBuild
            {
                Accelerator = Setting.AcceleratorMode.Cuda,
                Label = "llama.cpp (CUDA 12)",
                Archives = new[]
                {
                    new RemoteFile(Release + "llama-" + LlamaCppBuild + "-bin-win-cuda-12.4-x64.zip",
                        "c901dbb473c9472288e38ef06bf85e4e13d7de6bb24732b03dbe8aa05fcc483c", 264_528_387),
                    new RemoteFile(Release + "cudart-llama-bin-win-cuda-12.4-x64.zip",
                        "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6", 391_443_627),
                },
            },
        };

        // All single-file GGUFs (no split models). Tool calls through
        // llama-server b11457 were verified for the 1.7B and 4B (2026-10-06);
        // the 8B is the same family but untested. LFM2.5-1.2B was tried and
        // never called a tool.
        public static readonly ModelInfo[] Models =
        {
            new ModelInfo
            {
                Choice = Setting.ModelChoice.Small,
                Label = "Qwen3 1.7B",
                FileName = "Qwen3-1.7B-Q4_K_M.gguf",
                File = new RemoteFile("https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf",
                    "b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897", 1_107_409_472),
            },
            new ModelInfo
            {
                Choice = Setting.ModelChoice.Balanced,
                Label = "Qwen3 4B Instruct 2507",
                FileName = "Qwen3-4B-Instruct-2507-Q4_K_M.gguf",
                File = new RemoteFile("https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/main/Qwen3-4B-Instruct-2507-Q4_K_M.gguf",
                    "3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597", 2_497_281_120),
            },
            new ModelInfo
            {
                Choice = Setting.ModelChoice.Large,
                Label = "Qwen3 8B",
                FileName = "Qwen3-8B-Q4_K_M.gguf",
                File = new RemoteFile("https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/main/Qwen3-8B-Q4_K_M.gguf",
                    "d98cdcbd03e17ce47681435b5150e34c1417f50b5c0019dd560e4882c5745785", 5_027_783_488),
            },
        };

        public static RuntimeBuild GetRuntime(Setting.AcceleratorMode accelerator)
        {
            foreach (var r in Runtimes)
                if (r.Accelerator == accelerator) return r;
            return Runtimes[0];
        }

        // Null for ModelChoice.Custom.
        public static ModelInfo GetModel(Setting.ModelChoice choice)
        {
            foreach (var m in Models)
                if (m.Choice == choice) return m;
            return null;
        }

        public static IEnumerable<string> ManagedFileNames()
        {
            foreach (var m in Models) yield return m.FileName;
        }
    }
}
