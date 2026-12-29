using ObFramework.Core;

namespace ObFramework.Test.Boundaries;

[TestFixture]
public sealed class ControllerBoundaryTests
{
    [Test]
    public void ControllersCanListenButCannotPublishEvents()
    {
        Assert.That(typeof(ICanRegisterEvent).IsAssignableFrom(typeof(IController)), Is.True);
        var publishers = typeof(IController).Assembly.GetTypes()
            .Where(type => typeof(IController).IsAssignableFrom(type)
                        && typeof(ICanSendEvent).IsAssignableFrom(type));
        Assert.That(publishers, Is.Empty);
    }
}
