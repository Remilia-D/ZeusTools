using System;
using System.Collections.Generic;

namespace ZeusTweaker
{
    internal sealed class ExecutableReadSnapshot
    {
        private readonly ExecutablePatchService owner;
        private readonly byte[] bytes;
        private readonly ExecutablePatchInspection inspection;

        internal ExecutableReadSnapshot(ExecutablePatchService owner, byte[] bytes, ExecutablePatchInspection inspection)
        {
            this.owner = owner;
            this.bytes = (byte[])bytes.Clone();
            this.inspection = Copy(inspection);
        }

        internal ExecutablePatchInspection Inspection { get { return Copy(inspection); } }
        internal byte[] CopyBytes(ExecutablePatchService requester)
        {
            if (!Object.ReferenceEquals(owner, requester))
                throw new InvalidOperationException("读取快照不属于当前游戏目录服务。");
            return (byte[])bytes.Clone();
        }

        private static ExecutablePatchInspection Copy(ExecutablePatchInspection value)
        {
            return new ExecutablePatchInspection(value.ExecutablePath, value.Fingerprint, value.SupportedVersion,
                value.Message, new Dictionary<string, ExecutablePatchState>(value.PatchStates, StringComparer.Ordinal),
                value.CurrentVariantIds, value.LocalByteStates, value.LocalByteVariantIds, value.LegacyByteLayoutFeatureIds);
        }
    }
}
