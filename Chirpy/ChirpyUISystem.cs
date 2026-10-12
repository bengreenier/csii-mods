using System.Linq;
using Colossal.UI.Binding;
using Game;
using Game.Input;
using Game.SceneFlow;
using Game.UI;
using Game.UI.InGame;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Chirpy
{
    /// <summary>
    /// The chat window's state and the bridge to the UI module. The
    /// conversation is in ChirpyUISystem.Chat.cs, the tools in ChirpyUISystem.Tools.cs.
    /// </summary>
    public partial class ChirpyUISystem : UISystemBase
    {
        // Must match mod.json "id" in the UI project.
        public const string kGroup = nameof(Chirpy);

        private ValueBinding<bool> _isOpen;
        private GameScreenUISystem _gameScreenUISystem;

        // Declares which modes this system is active in (not the current mode).
        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            _gameScreenUISystem = World.GetOrCreateSystemManaged<GameScreenUISystem>();
            AddBinding(_isOpen = new ValueBinding<bool>(kGroup, "isOpen", false));
            AddBinding(_isolateInput = new ValueBinding<bool>(kGroup, "isolateInput", false));
            AddBinding(new TriggerBinding(kGroup, "close", () => SetOpen(false)));
            CreateTools();
            CreateChatBindings();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            SetOpen(false);
            // A new city: the old one's numbers would mislead the model.
            ResetConversation();
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            // Bulk sources enumerate the loaded content's prefabs.
            if (mode == GameMode.Game) RebuildCatalog();
            Chirpy.Data.Things.Finder.ClearNames();
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            UpdateInputIsolation();
            UpdateChat();

            // Only on the city's main screen: with the UI hidden (photo mode,
            // free camera) the chat's focused text field would still swallow
            // the keyboard, and over the pause menu it has no business.
            if (GameManager.instance.gameMode != GameMode.Game
                || _gameScreenUISystem.activeScreen != GameScreenUISystem.GameScreen.Main)
            {
                SetOpen(false);
                return;
            }

            if (ToggleKeyPressed())
                SetOpen(!_isOpen.value);
        }

        // While the chat's text field has focus the game blocks keyboard
        // actions, ours included, so the binding is read directly then. A key
        // that types a character is left to the text field (else typing it
        // would close the chat); the default Ctrl+H isn't one.
        private static bool ToggleKeyPressed()
        {
            var action = Mod.ToggleAction;
            if (action == null) return false;
            if (!InputManager.instance.hasInputFieldFocus)
                return action.WasPerformedThisFrame();

            foreach (var binding in action.bindings)
            {
                if (!binding.isSet || !(InputSystem.FindControl(binding.path) is ButtonControl key) || !key.wasPressedThisFrame)
                    continue;
                var modifiers = binding.modifiers.ToList();
                if (modifiers.Count == 0 && TypesCharacter(binding.path))
                    continue;
                if (modifiers.All(m => InputSystem.FindControl(m.m_Path) is ButtonControl modifier && modifier.isPressed))
                    return true;
            }
            return false;
        }

        private static readonly string[] kTypingKeys =
        {
            "space", "backquote", "quote", "semicolon", "comma", "period", "slash", "backslash",
            "leftBracket", "rightBracket", "minus", "equals", "numpadDivide", "numpadMultiply",
            "numpadMinus", "numpadPlus", "numpadPeriod", "numpadEquals", "backspace", "enter",
        };

        private static bool TypesCharacter(string path)
        {
            var slash = path.LastIndexOf('/');
            var key = slash >= 0 ? path.Substring(slash + 1) : path;
            return key.Length == 1 || kTypingKeys.Contains(key) || (key.StartsWith("numpad") && key.Length == 7);
        }

        private void SetOpen(bool open)
        {
            if (_isOpen.value == open) return;

            _isOpen.Update(open);
            if (open)
            {
                SetIsolateInput(true);
                Assistant.EnsureStarted();
            }
            _focusClearFrames = 0;
        }

        // UI input isolation, as in Better Asset Menu (docs/game-internals.md,
        // "Escape, Back and the pause menu"). While true, the UI strips the
        // game's UI action stack down to the chat's own "Back". It outlives the
        // window briefly: the game re-resolves UI actions only when their
        // priorities change, against the input mask at that moment, which
        // excludes the keyboard while the text field has focus. Releasing it
        // once focus has been clear for a few frames lets that re-resolve see
        // the keyboard again, so "Pause Menu" isn't left disabled.
        private const int kFocusClearFramesBeforeRelease = 2;
        private ValueBinding<bool> _isolateInput;
        private int _focusClearFrames;

        private void UpdateInputIsolation()
        {
            if (_isOpen.value || !_isolateInput.value) return;

            _focusClearFrames = InputManager.instance.hasInputFieldFocus ? 0 : _focusClearFrames + 1;
            if (_focusClearFrames >= kFocusClearFramesBeforeRelease)
                SetIsolateInput(false);
        }

        private void SetIsolateInput(bool isolate)
        {
            if (_isolateInput.value != isolate)
                _isolateInput.Update(isolate);
        }
    }
}
