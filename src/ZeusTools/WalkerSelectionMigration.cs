using System;
using System.Linq;
using System.IO;

namespace ZeusTweaker
{
    // Pure read normalization: actual input/fingerprint remain untouched. Every
    // explicit writer uses dependency completion to preserve missing old choices.
    internal static class WalkerSelectionMigration
    {
        internal static bool NormalizeHistorical(ref byte[] bytes, ExecutablePatchCatalog catalog)
        {
            var component=catalog.Find(WalkerSpeedPatchCatalog.ComponentId);
            byte[] input=bytes;
            // Explicit physical-layout semantics: old full-on has no selection
            // table; T170/T171 already has independently owned choices. Do not
            // infer this difference from a translated variant display name.
            var selective=WalkerSelectiveLegacyLayout.CreateDefinitions(catalog.Family).Single().FindVariant("enabled");
            Func<ExecutablePatchVariant,bool> matches=v=>v.Ranges.All(r=>
                r.FileOffset<=input.Length-r.Length && Enumerable.Range(0,r.Length).All(i=>input[r.FileOffset+i]==r.PatchedBytes[i]));
            if(matches(component.FindVariant("enabled"))) return false;
            var assistant=WalkerAssistantLegacyLayout.CreateDefinitions(catalog.Family).Single(x=>x.Id==WalkerSpeedPatchCatalog.ComponentId).FindVariant("enabled");
            bool preserveSelection=matches(WalkerT203LegacyLayout.Variant(catalog.Family))||FrozenMarketRecovery.PreservesSelection(input,catalog.Family)||matches(assistant)||matches(selective);
            var historical=component.LegacyRecognitionVariants.FirstOrDefault(v=>v.Id=="enabled" && matches(v));
            if(historical==null) return false;
            // An exact historical core cannot be mixed with the new hook/code.
            foreach(var range in component.FindVariant("enabled").Ranges)
                if(range.FileOffset>input.Length-range.Length || Enumerable.Range(0,range.Length).Any(i=>
                    !historical.Ranges.Any(old=>range.FileOffset+i>=old.FileOffset && range.FileOffset+i<old.FileOffset+old.Length) &&
                    input[range.FileOffset+i]!=range.OriginalBytes[i]))
                    throw new InvalidDataException("旧行人布局含新版跟随钩子或代码，拒绝混合状态。");
            var section=PeSectionService.Parse(bytes).ContainerSection;
            int flags=checked((int)section.PointerToRawData+WalkerSpeedPatchCatalog.ParameterStart);
            if(Enumerable.Range(0,WalkerSpeedPatchCatalog.ParameterLength).Any(i=>
                preserveSelection && WalkerSpeedPatchCatalog.Types.Contains(i) ? input[flags+i]>1 : input[flags+i]!=0))
                throw new InvalidDataException("旧行人布局含非法选择参数，拒绝混合状态。");
            var result=(byte[])bytes.Clone();
            foreach(var range in component.FindVariant("enabled").Ranges)
                Buffer.BlockCopy(range.PatchedBytes,0,result,range.FileOffset,range.Length);
            if(!preserveSelection) foreach(var option in WalkerSpeedPatchCatalog.Options) result[flags+option.TypeId]=1;
            bytes=result;
            return true;
        }
    }
}
