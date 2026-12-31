namespace ObFramework.Test.Generator;

/// <summary>
/// Compile-time diagnostics of the generated Unity engine bindings. Every invalid declaration must
/// fail at generation time with a stable OBFU1xx id instead of breaking or silently ignoring the
/// binding at runtime.
/// </summary>
[TestFixture]
public class UnityBindingDiagnosticsTest
{
    private const string BindingSurfaceSource = """
        using ObFramework.Core.ViewBinding;
        using ObFramework.Adapter.Unity.ViewBinding;
        using ObFramework.Plugins.UI;
        using UnityEngine;

        namespace UnityBindingDiagnostics
        {
            public interface ITestView { }

            public partial class TestView : AUIView
            {
                [ObservableProperty] private string _title = "";
                [ObservableProperty] private int _count;
                [ObservableProperty] private bool _enabled;

                [RelayCommand] private void Submit() { }
            }

            [BindView(typeof(TestView), typeof(ITestView))]
            public partial class TestController : MonoBehaviour, ITestView
            {
        __FIELDS__
            }
        }
        """;

    private const string OrphanControllerSource = """
        using ObFramework.Core.ViewBinding;
        using ObFramework.Adapter.Unity.ViewBinding;
        using UnityEngine;

        namespace UnityBindingDiagnostics
        {
            public partial class OrphanController : MonoBehaviour
            {
                [UIBindData("Title")]
                public UnityEngine.UI.Text Text;
            }
        }
        """;

    private const string PlainViewControllerSource = """
        using ObFramework.Core.ViewBinding;
        using ObFramework.Adapter.Unity.ViewBinding;
        using UnityEngine;

        namespace UnityBindingDiagnostics
        {
            public interface IPlainView { }

            public class PlainView { }

            [BindView(typeof(PlainView), typeof(IPlainView))]
            public partial class PlainController : MonoBehaviour, IPlainView
            {
                [UIBindData("Anything")]
                public UnityEngine.UI.Text Text;
            }
        }
        """;

    [TestCase("[UIBindData(nameof(TestView.Title))] public System.Action Broken;", "OBFU101")]
    [TestCase("[UIBindData(\"Missing\")] public UnityEngine.UI.Text Text;", "OBFU102")]
    [TestCase("[UIBindCommand(\"MissingCommand\")] public UnityEngine.UI.Button Button;", "OBFU102")]
    [TestCase("[UIBindData(nameof(TestView.Title), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.Text Text;", "OBFU103")]
    [TestCase("[UIBindData(nameof(TestView.Enabled), Mode = UIBindMode.TwoWay)] public UnityEngine.UI.InputField Input;", "OBFU104")]
    [TestCase("[UIBindData(nameof(TestView.Title))]\n[UIBindCommand(nameof(TestView.SubmitCommand))]\npublic UnityEngine.UI.Button Both;", "OBFU105")]
    [TestCase("[UIBindData(\"\")] public UnityEngine.UI.Text Text;", "OBFU107")]
    [TestCase("[UIBindCommand(\"Submit\")] public UnityEngine.UI.Button Button;", "OBFU107")]
    public void InvalidBindingsReportOneErrorDiagnostic(string fields, string expectedId)
    {
        var source = BindingSurfaceSource.Replace("__FIELDS__", fields);
        BindingTestHarness.AssertError("Unity", source, expectedId, fields[1..fields.IndexOf(']')]);
    }

    [Test]
    public void BindingFieldsWithoutBindViewReportObfu106()
    {
        BindingTestHarness.AssertError("Unity", OrphanControllerSource, "OBFU106", "UIBindData(");
    }

    [Test]
    public void BusinessViewThatDoesNotDeriveFromAuiViewReportsObfu108()
    {
        BindingTestHarness.AssertError("Unity", PlainViewControllerSource, "OBFU108", "Text;");
    }

    [Test]
    public void ValidBindingsReportNoDiagnostics()
    {
        var fields = """
                [UIBindData(nameof(TestView.Title))]
                public UnityEngine.UI.Text TitleText;
                [UIBindData(nameof(TestView.Count), Mode = UIBindMode.TwoWay)]
                public UnityEngine.UI.InputField CountInput;
                [UIBindData(nameof(TestView.Enabled), Mode = UIBindMode.TwoWay)]
                public UnityEngine.UI.Toggle EnabledToggle;
                [UIBindCommand(nameof(TestView.SubmitCommand))]
                public UnityEngine.UI.Button SubmitButton;
            """;
        UnityBindingTestHarness.Compile(BindingSurfaceSource.Replace("__FIELDS__", fields));
    }
}
