using System;

namespace Omnibar.Plugin
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public class OmnibarPluginAttribute : Attribute
    {
    }
}