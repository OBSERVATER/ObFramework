namespace ObFramework.Test.Generator;

[TestFixture]
public class ViewBindingGeneratorTest
{
    [Test]
    public void GeneratedFactoryCreatesOneViewPerControllerWithExistingArchitectureDependencies()
    {
        const string source = """
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Core;
            using UnityEngine;
            public interface IMonsterView { }
            public interface IMonsterSystem : ISystem { }
            public sealed class MonsterSystem : ASystem, IMonsterSystem
            {
                protected override void OnInit() { }
            }
            public sealed class Game : AArchitecture<Game>
            {
                protected override void Init() => RegisterSystem<IMonsterSystem, MonsterSystem>();
            }
            public sealed class Monster : IController
            {
                public IArchitecture GetArchitecture() => throw new System.NotSupportedException();
                public readonly IMonsterView View;
                public readonly IMonsterSystem System;
                public Monster(IMonsterView view, IMonsterSystem system)
                {
                    View = view;
                    System = system;
                }
            }
            [BindView(typeof(Monster), typeof(IMonsterView))]
            public partial class MonsterController : MonoBehaviour, IMonsterView { }
            public static class Exercise
            {
                public static bool Run()
                {
                    var game = Game.Interface;
                    try
                    {
                        var first = new MonsterController();
                        var second = new MonsterController();
                        var left = (Monster)((IGeneratedViewBinding<ObFramework.Core.IController>)first).CreateView(game);
                        var right = (Monster)((IGeneratedViewBinding<ObFramework.Core.IController>)second).CreateView(game);
                        return !ReferenceEquals(left, right) &&
                               ReferenceEquals(left.View, first) &&
                               ReferenceEquals(right.View, second) &&
                               ReferenceEquals(left.System, game.GetSystem<IMonsterSystem>()) &&
                               ReferenceEquals(right.System, left.System);
                    }
                    finally { game.Deinit(); }
                }
            }
            """;
        BindingTestHarness.Run("Unity", source, "Exercise");
    }

    [TestCase("class", ", IMonsterView", "", "", "OBFV001")]
    [TestCase("partial class", "", "", "", "OBFV002")]
    [TestCase("partial class", ", IMonsterView", "", "public Monster() { }", "OBFV003")]
    [TestCase("partial class", ", IMonsterView", ", string unsupported", "", "OBFV004")]
    [TestCase("partial class", ", IMonsterView", ", IAmbiguous ambiguous", "", "OBFV004")]
    [TestCase("partial class", ", IMonsterView", "", "", "OBFV005", "private void OnDisable() { }")]
    public void InvalidDeclarationsReportAnError(string declaration, string contract, string parameter,
        string extraConstructor, string expected, string callback = "")
    {
        var source = $$"""
            using ObFramework.Core.ViewBinding;
            using ObFramework.Adapter.Unity.ViewBinding;
            using ObFramework.Core;
            using UnityEngine;
            public interface IMonsterView { }
            public interface IAmbiguous : ISystem, IModel { }
            public sealed class Monster
            {
                public Monster(IMonsterView view{{parameter}}) { }
                {{extraConstructor}}
            }
            [BindView(typeof(Monster), typeof(IMonsterView))]
            public {{declaration}} MonsterController : MonoBehaviour{{contract}}
            {
                {{callback}}
            }
            """;

        BindingTestHarness.AssertError("Unity", source, expected, callback == "" ? "BindView(" : "OnDisable");
    }
}
