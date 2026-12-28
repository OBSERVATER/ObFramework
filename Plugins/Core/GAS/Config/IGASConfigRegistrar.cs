namespace ObFramework.Plugins.GAS.Config
{
    /// <summary>Registers shared engine-independent GAS definitions and validators.</summary>
    public interface IGASConfigRegistrar
    {
        void Register(GASConfigLibrary library);
    }
}
