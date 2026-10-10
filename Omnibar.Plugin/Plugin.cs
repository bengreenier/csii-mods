namespace Omnibar.Plugin
{
    public interface IPlugin
    {
        string Name { get; }
        Colossal.Version? MinVersion { get; }
        Colossal.Version? MaxVersion { get; }
    }
    
    public interface IDataPlugin : IPlugin
    {
        
    }
}