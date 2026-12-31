using System;

namespace ObFramework.Adapter.Unity.ViewBinding
{
    /// <summary>
    /// Forwards an event declared on a child component's business View to a nested command on the
    /// parent controller's business View while the child is attached and displayed.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true, Inherited = false)]
    public sealed class UIBindComponentEventAttribute : Attribute
    {
        public UIBindComponentEventAttribute(string eventName, string commandTypeName)
        {
            EventName = eventName ?? throw new ArgumentNullException(nameof(eventName));
            CommandTypeName = commandTypeName ?? throw new ArgumentNullException(nameof(commandTypeName));
        }

        /// <summary>Event name declared on the child component's business View.</summary>
        public string EventName { get; }

        /// <summary>Nested command type name on the parent controller's business View.</summary>
        public string CommandTypeName { get; }
    }
}
