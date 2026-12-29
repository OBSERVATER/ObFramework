using System;

namespace ObFramework.Plugins.Save
{
    public interface ICanSave
    {
        string Key { get; }
        Type SaveDataType { get; }
        ASaveData Capture();
        void Restore(ASaveData value);
    }
}
