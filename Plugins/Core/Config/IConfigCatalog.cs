using System.Collections.Generic;

namespace ObFramework.Plugins.Config
{
    public interface IConfigCatalog
    {
        IReadOnlyList<ConfigEntry> Entries { get; }
    }
}
