using System.Threading;
using System.Threading.Tasks;
using ObFramework.Plugins.Resource.Handle;

namespace ObFramework.Plugins.Resource
{
    public interface IResourceService
    {
        IHandle LoadAsset<T>(string location) where T : class;
        Task<IHandle> LoadAssetAsync<T>(string location, CancellationToken ct = default) where T : class;
        Task<RawFileHandle> LoadRawFileAsync(string location, CancellationToken ct = default);
    }
}
