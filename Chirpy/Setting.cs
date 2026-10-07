using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Chirpy.Runtime;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace Chirpy
{
    [FileLocation(nameof(Chirpy))]
    [SettingsUITabOrder(KSection, KCreditsSection)]
    [SettingsUIGroupOrder(KAboutGroup, KModelGroup, KLocalGroup, KExternalGroup, KChatGroup, KKeybindingGroup, KUtilitiesGroup,
        KCreditsLlamaGroup, KCreditsModelsGroup, KCreditsOtherGroup)]
    [SettingsUIShowGroupName(KModelGroup, KLocalGroup, KExternalGroup, KChatGroup, KKeybindingGroup, KUtilitiesGroup,
        KCreditsLlamaGroup, KCreditsModelsGroup, KCreditsOtherGroup)]
    [SettingsUIKeyboardAction(Mod.KToggleActionName, ActionType.Button, usages: new[] { Usages.kDefaultUsage, Usages.kToolUsage, Usages.kCancelableToolUsage, Usages.kDiscardableToolUsage })]
    public class Setting : ModSetting
    {
        public const string KSection = "Main";
        // Settings are saved by property name, so moving one between groups
        // doesn't reset it.
        public const string KAboutGroup = "About";
        public const string KModelGroup = "Model";
        public const string KLocalGroup = "Local";
        public const string KExternalGroup = "External";
        public const string KChatGroup = "Chat";
        public const string KKeybindingGroup = "KeyBinding";
        public const string KUtilitiesGroup = "Utilities";

        // Credits tab: the software and models Chirpy downloads and runs.
        public const string KCreditsSection = "Credits";
        public const string KCreditsLlamaGroup = "CreditsLlama";
        public const string KCreditsModelsGroup = "CreditsModels";
        public const string KCreditsOtherGroup = "CreditsOther";

        public Setting(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        [SettingsUIMultilineText]
        [SettingsUISection(KSection, KAboutGroup)]
        public string AboutText => string.Empty;

        // --- Model ---

        public enum BackendMode
        {
            // Chirpy downloads llama.cpp and runs it (Runtime/LlamaServer.cs).
            Local = 0,
            // An OpenAI-compatible server the player runs (Ollama, LM Studio...).
            External = 1,
        }

        [SettingsUISection(KSection, KModelGroup)]
        public BackendMode Backend { get; set; }

        private bool IsExternal() => Backend == BackendMode.External;
        private bool IsLocal() => Backend != BackendMode.External;

        // --- Local model (llama.cpp) ---

        // Keep in step with Catalog.Models.
        public enum ModelChoice
        {
            Small = 0,
            Balanced = 1,
            Large = 2,
            // A .gguf file the player already has.
            Custom = 3,
        }

        public enum AcceleratorMode
        {
            Cpu = 0,
            Vulkan = 1,
            Cuda = 2,
        }

        public enum GpuOffloadMode
        {
            // llama.cpp fits as many layers as free VRAM allows.
            Auto = 0,
            All = 1,
            None = 2,
        }

        [SettingsUIHideByCondition(typeof(Setting), nameof(IsExternal))]
        [SettingsUISection(KSection, KLocalGroup)]
        public ModelChoice Model { get; set; }

        [SettingsUITextInput]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsNotCustomModel))]
        [SettingsUISection(KSection, KLocalGroup)]
        public string CustomModelPath { get; set; }

        private bool IsNotCustomModel() => IsExternal() || Model != ModelChoice.Custom;

        [SettingsUIHideByCondition(typeof(Setting), nameof(IsExternal))]
        [SettingsUISection(KSection, KLocalGroup)]
        public AcceleratorMode Accelerator { get; set; }

        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCpuOrExternal))]
        [SettingsUISection(KSection, KLocalGroup)]
        public GpuOffloadMode GpuOffload { get; set; }

        private bool IsCpuOrExternal() => IsExternal() || Accelerator == AcceleratorMode.Cpu;

        [SettingsUISlider(min = 2048, max = 32768, step = 2048)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsExternal))]
        [SettingsUISection(KSection, KLocalGroup)]
        public int ContextSize { get; set; }

        // 0 = llama.cpp's default (all cores).
        [SettingsUISlider(min = 0, max = 32, step = 1)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsExternal))]
        [SettingsUISection(KSection, KLocalGroup)]
        public int Threads { get; set; }

        // Minutes without use before the model server is stopped to free
        // memory (Assistant.CheckIdle); 0 = never.
        [SettingsUISlider(min = 0, max = 60, step = 5)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsExternal))]
        [SettingsUISection(KSection, KLocalGroup)]
        public int IdleMinutes { get; set; }

        // --- External server ---

        [SettingsUITextInput]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsLocal))]
        [SettingsUISection(KSection, KExternalGroup)]
        public string ExternalUrl { get; set; }

        [SettingsUITextInput]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsLocal))]
        [SettingsUISection(KSection, KExternalGroup)]
        public string ExternalModel { get; set; }

        [SettingsUITextInput]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsLocal))]
        [SettingsUISection(KSection, KExternalGroup)]
        public string ExternalApiKey { get; set; }

        // --- Chat ---

        [SettingsUISlider(min = 0f, max = 150f, step = 10f, scalarMultiplier = 100f)]
        [SettingsUISection(KSection, KChatGroup)]
        public float Temperature { get; set; }

        // --- Key bindings ---

        // Default Ctrl+H: vanilla's Ctrl combinations only use R, D, E, L, F
        // and A (Cities2_Data/resources.assets). A modifier matters: the key
        // must also close the chat while its text field has focus, and a bare
        // letter would type into it instead (ChirpyUISystem.ToggleKeyPressed).
        [SettingsUIKeyboardBinding(BindingKeyboard.H, Mod.KToggleActionName, ctrl: true)]
        [SettingsUISection(KSection, KKeybindingGroup)]
        public ProxyBinding ToggleBinding { get; set; }

        [SettingsUISection(KSection, KKeybindingGroup)]
        public bool ResetBindings
        {
            set
            {
                Mod.LOG.Info("Reset key bindings");
                ResetKeyBindings();
            }
        }

        // --- Utilities ---

        [SettingsUIButton]
        [SettingsUIDisableByCondition(typeof(Setting), nameof(IsModelStopped))]
        [SettingsUISection(KSection, KUtilitiesGroup)]
        public bool StopModel
        {
            set
            {
                Mod.LOG.Info("Model stopped from the settings");
                Assistant.Shutdown("The model was stopped from Chirpy's settings. Send a message or press Start to start it again.");
            }
        }

        private static bool IsModelStopped() => !Assistant.IsRunning;

        [SettingsUIButton]
        [SettingsUISection(KSection, KUtilitiesGroup)]
        public bool OpenDataFolder
        {
            set
            {
                try
                {
                    Directory.CreateDirectory(Paths.Root);
                    Process.Start(new ProcessStartInfo(Paths.Root) { UseShellExecute = true });
                }
                catch (Exception e)
                {
                    Mod.LOG.Error(e, "Couldn't open the data folder");
                }
            }
        }

        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUISection(KSection, KUtilitiesGroup)]
        public bool DeleteDownloads
        {
            set => Assistant.DeleteDownloads();
        }

        // --- Credits (text only; each is the property's label in LocaleEn) ---

        [SettingsUIMultilineText]
        [SettingsUISection(KCreditsSection, KCreditsLlamaGroup)]
        public string CreditsLlamaText => string.Empty;

        [SettingsUIMultilineText]
        [SettingsUISection(KCreditsSection, KCreditsModelsGroup)]
        public string CreditsModelsText => string.Empty;

        [SettingsUIMultilineText]
        [SettingsUISection(KCreditsSection, KCreditsOtherGroup)]
        public string CreditsOtherText => string.Empty;

        public override void SetDefaults()
        {
            Backend = BackendMode.Local;
            Model = ModelChoice.Balanced;
            CustomModelPath = "";
            Accelerator = AcceleratorMode.Vulkan;
            GpuOffload = GpuOffloadMode.Auto;
            ContextSize = 8192;
            Threads = 4;
            IdleMinutes = 10;
            ExternalUrl = "http://127.0.0.1:11434/v1";
            ExternalModel = "";
            ExternalApiKey = "";
            Temperature = 0.4f;
        }

        // Everything that needs a server restart when it changes.
        // (Not IdleMinutes: it's read live.)
        public string ConfigKey() => string.Join("|", Backend, Model, CustomModelPath, Accelerator, GpuOffload, ContextSize, Threads,
            ExternalUrl, ExternalModel, ExternalApiKey);
    }

    public class LocaleEn : IDictionarySource
    {
        private readonly Setting _setting;

        public LocaleEn(Setting setting)
        {
            _setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { _setting.GetSettingsLocaleID(), "Chirpy" },
                { _setting.GetOptionTabLocaleID(Setting.KSection), "Main" },
                { _setting.GetOptionTabLocaleID(Setting.KCreditsSection), "Credits" },

                // Markup: no angle brackets, backslashes or blank lines (see the
                // cs2-ui-modding skill); each line is a paragraph.
                { _setting.GetOptionGroupLocaleID(Setting.KCreditsLlamaGroup), "llama.cpp" },
                {
                    _setting.GetOptionLabelLocaleID(nameof(Setting.CreditsLlamaText)),
                    "Chirpy runs its models with **llama.cpp** by Georgi Gerganov and the ggml-org contributors, including the ggml tensor library. " +
                    "It's open source under the MIT License: github.com/ggml-org/llama.cpp\n" +
                    "Chirpy downloads an official llama.cpp release (build " + Runtime.Catalog.LlamaCppBuild + ") from GitHub and runs its llama-server program unchanged."
                },

                { _setting.GetOptionGroupLocaleID(Setting.KCreditsModelsGroup), "Models" },
                {
                    _setting.GetOptionLabelLocaleID(nameof(Setting.CreditsModelsText)),
                    "**Qwen3** models (1.7B, 4B Instruct 2507 and 8B) by the Qwen team at Alibaba Cloud, under the Apache License 2.0: huggingface.co/Qwen\n" +
                    "The 1.7B and 4B downloads are GGUF quantizations by **Unsloth** (huggingface.co/unsloth), also under the Apache License 2.0; the 8B is the Qwen team's own GGUF.\n" +
                    "All models are downloaded from **Hugging Face**. Chirpy doesn't include or change them."
                },

                { _setting.GetOptionGroupLocaleID(Setting.KCreditsOtherGroup), "Also" },
                {
                    _setting.GetOptionLabelLocaleID(nameof(Setting.CreditsOtherText)),
                    "The CPU build of llama.cpp includes the **LLVM OpenMP** runtime (Apache License 2.0 with LLVM Exceptions).\n" +
                    "The CUDA build includes NVIDIA's **CUDA runtime** libraries, under NVIDIA's CUDA licence.\n" +
                    "**Vulkan** GPU support uses the Vulkan driver already installed with your graphics card.\n" +
                    "Thanks to Colossal Order and Paradox Interactive for Cities: Skylines II and its modding tools."
                },

                { _setting.GetOptionGroupLocaleID(Setting.KModelGroup), "Model" },
                { _setting.GetOptionGroupLocaleID(Setting.KLocalGroup), "Local model (llama.cpp)" },
                { _setting.GetOptionGroupLocaleID(Setting.KExternalGroup), "External server" },
                { _setting.GetOptionGroupLocaleID(Setting.KChatGroup), "Chat" },
                { _setting.GetOptionGroupLocaleID(Setting.KKeybindingGroup), "Key bindings" },
                { _setting.GetOptionGroupLocaleID(Setting.KUtilitiesGroup), "Utilities" },

                {
                    _setting.GetOptionLabelLocaleID(nameof(Setting.AboutText)),
                    "Chirpy is an AI assistant for your city that runs on your own PC. Press Ctrl+H in a city to open the chat, then ask things like 'How is my budget?' or 'Why is residential demand low?'. " +
                    "Chirpy looks up your city's numbers itself; it can't change anything in your city.\n" +
                    "The first time you open it, Chirpy offers to download llama.cpp and a language model (about 2.5 GB for the default). Nothing is downloaded until you confirm. " +
                    "The model runs alongside the game and uses memory, CPU and GPU, so the game may run slower while Chirpy is answering."
                },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.Backend)), "Run the model" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.Backend)), "'On this PC' downloads and runs llama.cpp for you. 'External server' uses a server you run yourself that speaks the OpenAI chat API, such as Ollama, LM Studio or llama-server." },
                { _setting.GetEnumValueLocaleID(Setting.BackendMode.Local), "On this PC (llama.cpp)" },
                { _setting.GetEnumValueLocaleID(Setting.BackendMode.External), "External server" },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.Model)), "Model" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.Model)), "Bigger models give better answers but need more memory and answer more slowly. Small: Qwen3 1.7B, 1.1 GB download, about 2 GB of memory. Balanced: Qwen3 4B Instruct, 2.5 GB, about 4 GB. Large: Qwen3 8B, 5 GB, about 7 GB. Custom: any .gguf model file you already have; it must support tool calling." },
                { _setting.GetEnumValueLocaleID(Setting.ModelChoice.Small), "Small (Qwen3 1.7B, 1.1 GB)" },
                { _setting.GetEnumValueLocaleID(Setting.ModelChoice.Balanced), "Balanced (Qwen3 4B, 2.5 GB)" },
                { _setting.GetEnumValueLocaleID(Setting.ModelChoice.Large), "Large (Qwen3 8B, 5 GB)" },
                { _setting.GetEnumValueLocaleID(Setting.ModelChoice.Custom), "Custom model file" },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.CustomModelPath)), "Custom model file" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.CustomModelPath)), "Full path to a .gguf model file, e.g. C:/Models/my-model.gguf. Split models (several .gguf parts) aren't supported." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.Accelerator)), "Run on" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.Accelerator)), "Vulkan uses your graphics card and works with most NVIDIA, AMD and Intel GPUs (33 MB download). CUDA is for NVIDIA cards only and may be faster (650 MB download). CPU works everywhere but is the slowest, and competes with the game's simulation." },
                { _setting.GetEnumValueLocaleID(Setting.AcceleratorMode.Cpu), "CPU" },
                { _setting.GetEnumValueLocaleID(Setting.AcceleratorMode.Vulkan), "GPU (Vulkan)" },
                { _setting.GetEnumValueLocaleID(Setting.AcceleratorMode.Cuda), "GPU (NVIDIA CUDA)" },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.GpuOffload)), "Model on the GPU" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.GpuOffload)), "How much of the model goes into video memory. Auto puts as much as fits in the video memory that's free when the model starts, and runs the rest on the CPU. All is fastest but may run out of video memory alongside the game. None runs it all on the CPU." },
                { _setting.GetEnumValueLocaleID(Setting.GpuOffloadMode.Auto), "Auto (what fits)" },
                { _setting.GetEnumValueLocaleID(Setting.GpuOffloadMode.All), "All" },
                { _setting.GetEnumValueLocaleID(Setting.GpuOffloadMode.None), "None (CPU only)" },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.ContextSize)), "Context size (tokens)" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.ContextSize)), "How much conversation the model can keep in mind at once. Larger uses more memory. When a conversation outgrows it, start a new one with the button in the chat." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.Threads)), "CPU threads" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.Threads)), "CPU threads the model may use. Fewer leaves more for the game's simulation; 0 lets llama.cpp use all of them." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.ExternalUrl)), "Server address" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.ExternalUrl)), "The server's OpenAI-compatible API address, ending in /v1. Ollama: http://127.0.0.1:11434/v1. LM Studio: http://127.0.0.1:1234/v1." },
                { _setting.GetOptionLabelLocaleID(nameof(Setting.ExternalModel)), "Model name" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.ExternalModel)), "The model to ask for, as the server names it (e.g. qwen3:4b for Ollama). It must support tool calling." },
                { _setting.GetOptionLabelLocaleID(nameof(Setting.ExternalApiKey)), "API key" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.ExternalApiKey)), "Only if your server needs one. It's saved in plain text in Chirpy's settings file." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.Temperature)), "Creativity" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.Temperature)), "The model's temperature. Lower gives steadier, more factual answers; higher gives more varied ones." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.ToggleBinding)), "Open or close Chirpy" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.ToggleBinding)), "Opens or closes the chat in a city. While you're typing in the chat, a key that types a character (such as H without Ctrl) only types; Escape always closes it." },
                { _setting.GetOptionLabelLocaleID(nameof(Setting.ResetBindings)), "Reset key bindings" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.ResetBindings)), "Set Chirpy's key bindings back to their defaults." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.IdleMinutes)), "Sleep after (minutes)" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.IdleMinutes)), "Stop the model after this many minutes without use, to give its memory back to the game. It starts again (in a few seconds) the next time you send a message. 0 keeps it running until you leave the game." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.StopModel)), "Stop the model now" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.StopModel)), "Stop the model (or a download or start in progress) right away and free its memory. It starts again the next time you send a message in the chat." },

                { _setting.GetOptionLabelLocaleID(nameof(Setting.OpenDataFolder)), "Open download folder" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.OpenDataFolder)), "Open the folder where Chirpy keeps llama.cpp, the models and the model server's log (ModsData/Chirpy in the game's data folder)." },
                { _setting.GetOptionLabelLocaleID(nameof(Setting.DeleteDownloads)), "Delete downloads" },
                { _setting.GetOptionDescLocaleID(nameof(Setting.DeleteDownloads)), "Stop the model and delete everything Chirpy downloaded, to free disk space. The chat offers to download again next time. Custom model files are never deleted." },
                { _setting.GetOptionWarningLocaleID(nameof(Setting.DeleteDownloads)), "Delete llama.cpp and all downloaded models?" },

                { _setting.GetBindingKeyLocaleID(Mod.KToggleActionName), "Open or close Chirpy" },
                { _setting.GetBindingMapLocaleID(), "Chirpy" },
            };
        }

        public void Unload()
        {
        }
    }
}
