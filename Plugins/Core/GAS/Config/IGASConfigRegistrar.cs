namespace ObFramework.Plugins.Core.GAS.Config
{
    /// <summary>Registers shared engine-independent GAS definitions and validators.</summary>
    public interface IGASConfigRegistrar
    {
        void Register(GASConfigLibrary library);
    }
}
