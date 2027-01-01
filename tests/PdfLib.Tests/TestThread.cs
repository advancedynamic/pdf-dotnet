using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace PdfLib.Tests
{
    /// <summary>Runs tests with a fixed stack. The threads of the test runner have 512 KB on macOS with .NET 8, and more elsewhere.</summary>
    internal static class TestThread
    {
        /// <summary>Deep HTML up to the limits of the library fits in 1 MB, the size of the main thread on Windows.</summary>
        public static T Run<T>(Func<T> function, int stackSize = 1024 * 1024)
        {
            var result = default(T)!;
            ExceptionDispatchInfo? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    result = function();
                }
                catch (System.Exception e)
                {
                    error = ExceptionDispatchInfo.Capture(e);
                }
            }, stackSize);
            thread.Start();
            thread.Join();
            error?.Throw();
            return result;
        }
    }
}
