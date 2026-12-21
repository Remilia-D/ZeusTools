using System;
using System.Linq;
using System.Collections.Generic;

namespace ZeusTweaker {
 // Generation 3 has independent writable IDs; frozen earlier recipes remain inputs only.
 internal static class MarketStockGeneration3 {
  internal static readonly string[] Tiers={"repair-v3","2-v3","4-v3"};
  internal static bool IsCurrent(string value){return Tiers.Contains(value);}
  internal static IEnumerable<ExecutablePatchDefinition> Definitions(GameVersionFamily family) {
   if(family!=GameVersionFamily.EngGog && family!=GameVersionFamily.ChineseCompact)return FrozenMarketRecovery.Definitions(family);
   uint rva=family==GameVersionFamily.EngGog?PeSectionService.EngGogContainerRva:PeSectionService.ChineseCompactContainerRva;
   uint raw=family==GameVersionFamily.EngGog?PeSectionService.EngGogContainerFileOffset:PeSectionService.ChineseCompactContainerFileOffset;
   var recipes=new[]{GetRecipe(rva,raw,1),GetRecipe(rva,raw,2),GetRecipe(rva,raw,4)};
   var result=new List<ExecutablePatchDefinition>();
   foreach(var old in FrozenMarketRecovery.Definitions(family)) {
    if(old.Id==RetiredMarketPatchCatalog.ChariotId){result.Add(old);continue;}
    var extras=recipes.Select(r=>old.Id==RetiredMarketPatchCatalog.StockId?r.Stock:r.Core).ToArray();
    var baseline=new SortedDictionary<int,byte>();
    foreach(var range in old.Ranges.Concat(extras[0]))for(int i=0;i<range.OriginalBytes.Length;i++) {
     int key=range.FileOffset+i;byte existing;
     if(baseline.TryGetValue(key,out existing) && existing!=range.OriginalBytes[i])throw new InvalidOperationException("市场原字节归属冲突");
     baseline[key]=range.OriginalBytes[i];
    }
    // Canonicalize baseline once; keep per-byte original-conflict checks above.
    var originals=new List<ExecutablePatchRange>();int[] keys=baseline.Keys.ToArray();
    for(int start=0;start<keys.Length;) {int end=start+1;while(end<keys.Length && keys[end]==keys[end-1]+1)end++;
     byte[] bytes=new byte[end-start];for(int i=start;i<end;i++)bytes[i-start]=baseline[keys[i]];
     originals.Add(ExecutablePatchRange.Create(keys[start],bytes,bytes));start=end;
    }
    Func<IEnumerable<ExecutablePatchRange>,ExecutablePatchRange[]> shape=ranges=> {
     var overlays=ranges.ToArray();var rows=new List<ExecutablePatchRange>();
     foreach(var original in originals) {
      byte[] patched=(byte[])original.OriginalBytes.Clone();
      foreach(var range in overlays) {
       int start=Math.Max(original.FileOffset,range.FileOffset);
       int end=Math.Min(original.FileOffset+patched.Length,range.FileOffset+range.PatchedBytes.Length);
       if(start<end)Buffer.BlockCopy(range.PatchedBytes,start-range.FileOffset,patched,start-original.FileOffset,end-start);
      }
      rows.Add(ExecutablePatchRange.Create(original.FileOffset,original.OriginalBytes,patched));
     }
     return rows.ToArray();
    };
    var variants=new List<ExecutablePatchVariant>{ExecutablePatchVariant.Create("original","原版",shape(new ExecutablePatchRange[0]))};
    for(int i=0;i<3;i++)variants.Add(ExecutablePatchVariant.Create(Tiers[i],new[]{"修复","2倍","4倍"}[i],shape(extras[i])));
    var history=old.LegacyRecognitionVariants.Select(v=>ExecutablePatchVariant.Create(v.Id,v.DisplayName,shape(v.Ranges)));
    if(old.Id==RetiredMarketPatchCatalog.CargoId)history=history.Concat(MarketStock09Layout.RecognitionVariants(family));
    result.Add(ExecutablePatchDefinition.CreateVariantComposite(old.Id,old.DisplayName,false,Tiers[0],variants.ToArray()).WithRetiredRecognition(history.ToArray()));
   }
   return result;
  }
  private static readonly Dictionary<string,Recipe> cache=new Dictionary<string,Recipe>();
  internal static Recipe GetRecipe(uint rva,uint raw,int factor) {
   string key=rva+":"+raw+":"+factor;lock(cache){Recipe r;if(!cache.TryGetValue(key,out r)){r=new Recipe(rva,raw,factor);cache.Add(key,r);}return r;}
  }
  internal sealed class Recipe {
   internal readonly List<ExecutablePatchRange> Stock=new List<ExecutablePatchRange>(), Core=new List<ExecutablePatchRange>();
   internal readonly List<KeyValuePair<int,uint>> Entities;
   internal readonly List<int[]> HookSpans=new List<int[]>();
   private readonly uint rva,raw;private readonly byte[] blob;private int next=0xA400;
   internal Recipe(uint rva,uint raw,int factor) {
    this.rva=rva;this.raw=raw;blob=MarketRuntimePayload.Build(rva,factor,out Entities);
    Entry(0xCF570,MarketRuntimePayload.food);Entry(0xCF020,MarketRuntimePayload.goods);
    Entry(0xCF300,MarketRuntimePayload.horse);Entry(0xCE630,MarketRuntimePayload.chariot);
    Entry(0xCA40,MarketRuntimePayload.dispatch);Entry(0xDAE0,MarketRuntimePayload.goods_plan);Entry(0xE090,MarketRuntimePayload.goods_select);
    Guard(0xBBD60,MarketRuntimePayload.prepare,"FF 35 EC 57 EF 00",0xBBD67,true);
    Guard(0xDA250,MarketRuntimePayload.keep_figure,"FF 74 24 28",0xDA257,true);
    var c=Begin();c.Emit("9C 60 FF 74 24 28");Call(c,MarketRuntimePayload.deleting_building);c.Emit("83 C4 04 61 9D");c.Emit(Hex(Original(0x94620)));c.Jump(0x94627);EndHook(c,0x94620);
    c=Begin();c.Emit("9C 60 FF 35 EC 57 EF 00");Call(c,MarketRuntimePayload.keep_physical);c.Emit("83 C4 04 85 C0");c.NearBranch(0x84,"native");c.Emit("61 9D");c.Jump(0xCC9F1);c.Label("native");c.Emit("61 9D 66 8B 88");Record(c,132);c.Jump(0xCC8F3);EndHook(c,0xCC8EC);
    c=Begin();c.Emit("9C 60 FF 35 EC 57 EF 00");Call(c,MarketRuntimePayload.routed);c.Emit("83 C4 04 85 C0");c.NearBranch(0x84,"native");c.Emit("61 9D 8B F8");c.Jump(0xBBEAD);c.Label("native");c.Emit("61 9D 85 F6");c.ConditionalJump(0x8E,0xBBE7A);c.Emit("8D 3C 76");c.Jump(0xBBE45);EndHook(c,0xBBE3E);
    c=Begin();c.Emit("9C 60 FF 35 EC 57 EF 00");Call(c,MarketRuntimePayload.routed);c.Emit("83 C4 04 85 C0");c.NearBranch(0x84,"native");c.Emit("FF 35 EC 57 EF 00");Call(c,MarketRuntimePayload.settle);c.Emit("83 C4 04 61 9D");c.Jump(0xBC078);c.Label("native");c.Emit("61 9D 6A 01 50");c.Call(0xD8990);c.Jump(0xBBEE9);EndHook(c,0xBBEE1);
    Guard(0xBBF64,MarketRuntimePayload.settle,"FF 35 EC 57 EF 00",0xBBF6B,false);
    AccumulateFood();AccumulateGoods(0xCFB8B,0xCFBB3);AccumulateGoods(0xCFCEB,0xCFD13);AccumulateChariot();
    // Existing target constant hooks retain their public ownership.
    Constant(0xCE35B,"57",0xB9,400,400,0);Constant(0xCE474,"53",0xB9,1100,1100,0);
    Constant(0xCEBF1,"FF 74 24 3C",0xB9,400,400,0);Constant(0xCEC97,"FF 74 24 3C",0xB9,400,400,0);
    Constant(0xCED8A,"FF 74 24 44",0xB9,1100,1100,0);Constant(0xCEECE,"FF 74 24 40",0xB9,1100,1100,0);
    Constant(0xCE777,"FF 74 24 3C",0xB9,400,400,0);
    Constant(0xC5B5E,"53",0xBA,1100,1100,0);Constant(0xC5B67,"53",0xBA,800,400,800);
    InventoryRead(0xDCB5,"56 57",true);InventoryRead(0xE26F,"51 56",false);InventoryRead(0xCE77C,"FF 74 24 3C FF 74 24 34",false);
    Compare(0xDCDA,"57",300,400,"0F BF 04 45 AE E6 92 00",0xDCF8,0xDCE6);
    Compare(0xE27C,"56",300,400,"0F BF C0",0xE282,0xE287);
    Compare(0xD9CF,"57",600,1100,"0F BF 04 4D AE E6 92 00",0xDA07,0xD9DB);
    c=Begin();c.Emit("9C 60 52 56 FF 77 10 53");Call(c,MarketRuntimePayload.hera);c.Emit("83 C4 10 85 C0");c.NearBranch(0x84,"native");c.Emit("61 9D");c.Jump(0xC5BAF);c.Label("native");c.Emit("61 9D");c.Emit(Hex(Original(0xC5B85)));c.Jump(0xC5B8D);EndHook(c,0xC5B85);
    Core.Add(ExecutablePatchRange.Create((int)raw+MarketRuntimePayload.Start,new byte[MarketRuntimePayload.Length],blob));
    Stock.Add(ExecutablePatchRange.Create((int)raw+0x2F00,new byte[4],new byte[]{0x4D,0x4B,(byte)factor,0xA3}));
   }
   private static string Hex(byte[] b){return String.Join(" ",b.Select(x=>x.ToString("X2")).ToArray());}
   private static byte[] Original(int off){return MarketRuntimeOriginals.Get(off);}
   private PatchCode Begin(){return new PatchCode(rva+(uint)next);}
   private void Call(PatchCode c,int offset){c.Call(rva+MarketRuntimePayload.Start+(uint)offset);}
   private void Record(PatchCode c,uint field){Entities.Add(new KeyValuePair<int,uint>(next+c.Length,field));c.Dword(0xDBD788U+field);}
   private void EndHook(PatchCode c,int off,bool stock=false) {
    var original=Original(off);var replacement=PeSectionService.JumpWithPadding((uint)off,rva+(uint)next,original.Length);
    (stock?Stock:Core).Add(ExecutablePatchRange.Create(off,original,replacement));HookSpans.Add(new[]{off,original.Length,next});
    var code=c.Finish(0xC0);if(next+code.Length>0xBD00)throw new InvalidOperationException("市场桥接代码超过登记边界");
    Buffer.BlockCopy(code,0,blob,next-MarketRuntimePayload.Start,code.Length);next+=code.Length;
   }
   private void Entry(int off,int export) {
    var original=Original(off);Core.Add(ExecutablePatchRange.Create(off,original,PeSectionService.JumpWithPadding((uint)off,rva+MarketRuntimePayload.Start+(uint)export,original.Length)));
    HookSpans.Add(new[]{off,original.Length,MarketRuntimePayload.Start+export});
   }
   private void Guard(int off,int export,string arg,uint continuation,bool returnOnTrue) {
    var c=Begin();c.Emit("9C 60 "+arg);Call(c,export);c.Emit("83 C4 04 85 C0");c.NearBranch(0x84,"native");c.Emit("61 9D");
    if(returnOnTrue)c.Emit("C3");else {c.Emit("A1 EC 57 EF 00");c.Jump(0xBC078);}
    c.Label("native");c.Emit("61 9D "+Hex(Original(off)));c.Jump(continuation);EndHook(c,off);
   }
   private void AccumulateFood() {
    var c=Begin();c.Emit("A9 00 00 00 40");c.NearBranch(0x84,"native");c.Emit("25 FF FF 00 00 8B D0 83 C4 1C 8B 03");c.Jump(0xCFA5C);
    c.Label("native");c.Emit(Hex(Original(0xCFA4E)));c.Jump(0xCFA5C);EndHook(c,0xCFA4E);
   }
   private void AccumulateGoods(int off,uint continuation) {
    var c=Begin();c.Emit("A9 00 00 00 40");c.NearBranch(0x84,"native");c.Emit("25 FF FF 00 00 50 8B 4C 24 48 69 F6 84 01 00 00 8D 34 8E 8D 86");Record(c,196);c.Emit("8B 10 59 83 C4 1C");c.Jump(continuation);
    c.Label("native");c.Emit("8B 4C 24 44 8D 04 76 C1 E0 05 03 C8 8D 14 7F 03 F1 83 C4 1C 8D 0C D7 8B 14 B5");Record(c,196);c.Emit("8D 04 B5");Record(c,196);c.Emit("C1 E1 02");c.Jump(continuation);EndHook(c,off);
   }
   private void AccumulateChariot() {
    var c=Begin();c.Emit("A9 00 00 00 40");c.NearBranch(0x84,"native");c.Emit("25 FF FF 00 00 8B C8 83 C4 1C 8B 83");Record(c,196);c.Jump(0xCE949);
    c.Label("native");c.Emit("8D 04 76 83 C4 1C 8D 0C C6 8B 83");Record(c,196);c.Emit("C1 E1 02");c.Jump(0xCE949);EndHook(c,0xCE937);
   }
   private void Constant(int off,string owner,byte dest,int vanilla,int basis,int floor) {
    // PUSHAD (32 bytes), then three arguments (12 bytes); owner stack expressions include 44 bytes.
    var c=Begin();c.Emit("9C 60 68");c.Dword(floor);c.Emit("68");c.Dword(basis);c.Emit("68");c.Dword(vanilla);c.Emit(owner);Call(c,MarketRuntimePayload.target);c.Emit("83 C4 10 89 44 24 ");c.Byte(dest==0xB9?24:20);c.Emit("61 9D");c.Jump((uint)off+5);EndHook(c,off,true);
   }
   private void InventoryRead(int off,string args,bool index) {
    var c=Begin();c.Emit("9C 60 "+args);Call(c,index?MarketRuntimePayload.inventory_index:MarketRuntimePayload.inventory);c.Emit("83 C4 08 89 44 24 1C 61 9D");
    if(index)c.Emit("8B 4C 24 18");
    c.Jump((uint)off+(uint)Original(off).Length);EndHook(c,off);
   }
   private void Compare(int off,string owner,int vanilla,int basis,string load,uint above,uint below) {
    var c=Begin();c.Emit("9C 60 "+load+" 68");c.Dword(basis);c.Emit("68");c.Dword(vanilla);c.Emit("50 "+owner);Call(c,MarketRuntimePayload.below);c.Emit("83 C4 10 85 C0");c.NearBranch(0x85,"below");c.Emit("61 9D");c.Jump(above);c.Label("below");c.Emit("61 9D");c.Jump(below);EndHook(c,off);
   }
  }
 }
}
