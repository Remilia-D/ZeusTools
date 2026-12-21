using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace ZeusTweaker
{
    // Opt-in, one-worker display observation only. Transactions and their
    // preflight never enter this scope; nothing is retained across operations.
    internal sealed class UiObservationReadScope : IDisposable
    {
        [ThreadStatic] private static UiObservationReadScope current;
        private readonly Dictionary<IModelFileOperations, Dictionary<string, byte[]>> files =
            new Dictionary<IModelFileOperations, Dictionary<string, byte[]>>(new SourceIdentity());
        private const int MaximumBytes = 32 * 1024 * 1024;
        private int retainedBytes;

        private UiObservationReadScope() { }
        private sealed class SourceIdentity : IEqualityComparer<IModelFileOperations>
        {
            public bool Equals(IModelFileOperations x, IModelFileOperations y) { return Object.ReferenceEquals(x, y); }
            public int GetHashCode(IModelFileOperations value) { return RuntimeHelpers.GetHashCode(value); }
        }
        internal static IDisposable Enter()
        {
            if (current != null) throw new InvalidOperationException("显示读取范围不能嵌套。");
            current = new UiObservationReadScope();
            return current;
        }

        internal static byte[] Read(IModelFileOperations source, string path)
        {
            UiObservationReadScope scope = current;
            if (scope == null) return source.ReadAllBytes(path);
            string fullPath = Path.GetFullPath(path);
            Dictionary<string, byte[]> observed;
            byte[] bytes;
            if (scope.files.TryGetValue(source, out observed) && observed.TryGetValue(fullPath, out bytes))
                return (byte[])bytes.Clone();
            bytes = source.ReadAllBytes(path);
            if (bytes.Length <= MaximumBytes - scope.retainedBytes)
            {
                if (observed == null)
                    scope.files.Add(source, observed = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase));
                observed.Add(fullPath, (byte[])bytes.Clone());
                scope.retainedBytes += bytes.Length;
            }
            return bytes;
        }

        internal static void DemandWrite()
        {
            if (current != null) throw new InvalidOperationException("显示状态读取期间禁止写入文件。");
        }

        public void Dispose()
        {
            if (!Object.ReferenceEquals(current, this))
                throw new InvalidOperationException("显示读取范围只能由当前线程结束。");
            files.Clear(); retainedBytes = 0; current = null;
        }
    }
}
