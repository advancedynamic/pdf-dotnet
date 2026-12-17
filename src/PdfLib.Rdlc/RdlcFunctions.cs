using System;
using System.Collections.Generic;

namespace PdfLib.Rdlc
{
    /// <summary>
    /// C# replacements for the functions of a report's custom code block, called as <c>Code.Name(...)</c>.
    /// The code block itself is never compiled or run.
    /// </summary>
    public sealed class RdlcFunctions
    {
        private readonly Dictionary<string, Func<object?[], object?>> _functions =
            new Dictionary<string, Func<object?[], object?>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Registers a function. It must be thread safe if reports are rendered in parallel.
        /// Register everything before loading reports. When an expression passes <c>Fields</c> itself, the argument
        /// is an <c>IReadOnlyDictionary&lt;string, object?&gt;</c> of the current row.
        /// </summary>
        public RdlcFunctions Add(string name, Func<object?[], object?> function)
        {
            _functions[name ?? throw new ArgumentNullException(nameof(name))] =
                function ?? throw new ArgumentNullException(nameof(function));
            return this;
        }

        internal bool TryGet(string name, out Func<object?[], object?> function) =>
            _functions.TryGetValue(name, out function!);
    }
}
