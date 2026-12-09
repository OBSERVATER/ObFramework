using ObFramework.Core;
using UnityEngine;

namespace ObFramework.Adapter.Unity.Core
{
    public abstract class AViewController : MonoBehaviour,IController
    {
        public abstract IArchitecture GetArchitecture();
    }
}