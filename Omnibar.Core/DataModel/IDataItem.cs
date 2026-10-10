using System;
using System.Runtime.Serialization;

namespace Omnibar.Core.DataModel
{
    public interface IDataItem: ISerializable
    {
        public string Name { get; }
        
        public string HoverText { get; }
        
    }
}