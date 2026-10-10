using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Input;
using Game.Modding;
using Game.SceneFlow;
using UnityEngine;

namespace Omnibar
{
    // ReSharper disable once ClassNeverInstantiated.Global
    public class Mod : IMod
    {
        public static readonly ILog LOG = LogManager.GetLogger($"{nameof(Omnibar)}.{nameof(Mod)}").SetShowsErrorsInUI(false);

        public const string KButtonActionName = "ButtonBinding";
        public const string KAxisActionName = "FloatBinding";
        public const string KVectorActionName = "Vector2Binding";
        private static ProxyAction _buttonAction;
        private static ProxyAction _axisAction;
        private static ProxyAction _vectorAction;
        private Setting _setting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            LOG.Info(nameof(OnLoad));

            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                LOG.Info($"Current mod asset at {asset.path}");

            _setting = new Setting(this);
            _setting.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(_setting));

            _setting.RegisterKeyBindings();

            _buttonAction = _setting.GetAction(KButtonActionName);
            _axisAction = _setting.GetAction(KAxisActionName);
            _vectorAction = _setting.GetAction(KVectorActionName);

            _buttonAction.shouldBeEnabled = true;
            _axisAction.shouldBeEnabled = true;
            _vectorAction.shouldBeEnabled = true;

            _buttonAction.onInteraction += (_, phase) =>
                LOG.Info($"[{_buttonAction.name}] On{phase} {_buttonAction.ReadValue<float>()}");
            _axisAction.onInteraction += (_, phase) =>
                LOG.Info($"[{_axisAction.name}] On{phase} {_axisAction.ReadValue<float>()}");
            _vectorAction.onInteraction += (_, phase) =>
                LOG.Info($"[{_vectorAction.name}] On{phase} {_vectorAction.ReadValue<Vector2>()}");

            AssetDatabase.global.LoadSettings(nameof(Omnibar), _setting, new Setting(this));
        }

        public void OnDispose()
        {
            LOG.Info(nameof(OnDispose));
            if (_setting != null)
            {
                _setting.UnregisterInOptionsUI();
                _setting = null;
            }
        }
    }
}