using System;
using System.Collections.Generic;
using System.IO;

namespace ZeusTweaker
{
    /// <summary>
    /// Cross-tool, cross-process lock for a whole game-directory transaction.
    /// The lock file is intentionally permanent and remains zero bytes.
    /// </summary>
    internal sealed class GameTransactionLock : IDisposable
    {
        internal const string LockFileName = ".zeus-tools.transaction.lock";

        [ThreadStatic]
        private static Dictionary<string, LockState> threadLocks;

        private sealed class LockState
        {
            internal FileStream Stream;
            internal int Depth;
        }

        private readonly string gameRoot;
        private bool disposed;

        private GameTransactionLock(string gameRoot)
        {
            this.gameRoot = gameRoot;
        }

        internal static GameTransactionLock Acquire(string gameRoot)
        {
            if (String.IsNullOrWhiteSpace(gameRoot)) throw new ArgumentException("必须指定游戏目录锁根目录。", "gameRoot");
            string root = NormalizeRootPath(gameRoot);
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("游戏目录不存在，无法获取共享事务锁：" + root);
            if (ExecutablePatchService.HasReparsePointInPath(root))
                throw new InvalidDataException("游戏目录包含 junction 或符号链接；拒绝获取共享事务锁。");

            string key = root;
            if (threadLocks == null) threadLocks = new Dictionary<string, LockState>(StringComparer.OrdinalIgnoreCase);
            LockState current;
            if (threadLocks.TryGetValue(key, out current))
            {
                checked { current.Depth++; }
                return new GameTransactionLock(key);
            }

            string lockPath = Path.Combine(root, LockFileName);
            if (ExecutablePatchService.HasReparsePointInPath(lockPath))
                throw new InvalidDataException("共享事务锁路径包含 junction 或符号链接；拒绝继续。");

            FileStream stream;
            try
            {
                stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error)
            {
                throw new IOException("目标游戏目录正在由另一工具或线程执行事务；没有开始本次操作。", error);
            }
            try
            {
                if (ExecutablePatchService.HasReparsePointInPath(root) ||
                    ExecutablePatchService.HasReparsePointInPath(lockPath))
                    throw new InvalidDataException("游戏目录或共享事务锁在获取期间变成了 junction 或符号链接。");
                if (stream.Length != 0)
                    throw new InvalidDataException("共享事务锁必须保持永久零字节；锁文件内容异常，拒绝截断或继续。");
                threadLocks.Add(key, new LockState { Stream = stream, Depth = 1 });
                return new GameTransactionLock(key);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        internal static string NormalizeRootPath(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string volumeRoot = Path.GetPathRoot(fullPath);
            if (!String.IsNullOrEmpty(volumeRoot) &&
                String.Equals(fullPath, volumeRoot, StringComparison.OrdinalIgnoreCase))
                return volumeRoot;
            return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (threadLocks == null) throw new InvalidOperationException("共享事务锁不能跨线程释放。");
            LockState state;
            if (!threadLocks.TryGetValue(gameRoot, out state))
                throw new InvalidOperationException("共享事务锁的当前线程所有权已经丢失。");
            state.Depth--;
            if (state.Depth > 0) return;
            threadLocks.Remove(gameRoot);
            state.Stream.Dispose();
        }
    }
}
