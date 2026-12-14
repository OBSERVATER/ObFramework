using System;

namespace ObFramework.Plugins.Core.GAS.Config
{
    public enum GASConfigTable
    {
        Effect,
        Component,
        Ability
    }

    public sealed class GASConfigException : Exception
    {
        public GASConfigTable Table { get; }
        public int Id { get; }
        public string Field { get; }
        public string Reason { get; }
        /// <summary>Zero-based position within the parent effect's component list.</summary>
        public int? ComponentIndex { get; }

        public GASConfigException(GASConfigTable table, int id, string field, string reason,
            int? componentIndex = null, Exception? innerException = null)
            : base($"GAS {table} id={id}{(componentIndex.HasValue ? $" component={componentIndex.Value + 1}" : "")} field={field}: {reason}",
                innerException)
        {
            Table = table;
            Id = id;
            Field = field;
            Reason = reason;
            ComponentIndex = componentIndex;
        }
    }
}
