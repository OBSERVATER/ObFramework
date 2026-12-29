using ObFramework.Cli.Unity;

namespace ObFramework.Test.Cli;

[TestFixture]
public sealed class UnityBatchValidatorTests
{
    private const string Success = "Exiting batchmode successfully now!";

    [Test]
    public void AcceptsCompletedBatch()
    {
        UnityBatchValidator.VerifyLog(new StringReader("Asset Pipeline Refresh\n" + Success));
    }

    [TestCase("")]
    [TestCase("Asset Pipeline Refresh")]
    [TestCase("Scripts have compiler errors.\n" + Success)]
    [TestCase("Aborting batchmode due to failure:\n" + Success)]
    public void RejectsIncompleteOrFailedBatch(string log)
    {
        Assert.Throws<InvalidOperationException>(() => UnityBatchValidator.VerifyLog(new StringReader(log)));
    }
}
