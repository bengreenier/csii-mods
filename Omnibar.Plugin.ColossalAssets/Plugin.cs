using Colossal;

namespace Omnibar.Plugin.ColossalAssets
{
    public class Plugin : IDataPlugin
    {
        [OmnibarPlugin]
        static IDataPlugin CreateColossalAssetsPlugin()
        {
            return new Plugin();
        }

        public string Name => nameof(ColossalAssets);
        public Version? MinVersion => null;
        public Version? MaxVersion => null;
    }
}