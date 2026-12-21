using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    // Fixed-slot x86 builder. Targets use image RVAs, never file offsets.
    internal sealed class PatchCode
    {
        private readonly uint rva;
        private readonly List<byte> bytes = new List<byte>();
        private readonly Dictionary<string,int> labels = new Dictionary<string,int>();
        private readonly List<Tuple<int,string,bool>> fixups = new List<Tuple<int,string,bool>>();
        internal PatchCode(uint rva) { this.rva=rva; }
        internal int Length { get { return bytes.Count; } }
        internal void Emit(string text) { bytes.AddRange(Hex(text)); }
        internal void Byte(int value) { bytes.Add(checked((byte)value)); }
        internal void Word(int value) { bytes.AddRange(BitConverter.GetBytes(checked((ushort)value))); }
        internal void Dword(int value) { bytes.AddRange(BitConverter.GetBytes(value)); }
        internal void Dword(uint value) { bytes.AddRange(BitConverter.GetBytes(value)); }
        internal void Label(string name) { labels.Add(name,bytes.Count); }
        internal void Branch(byte opcode,string name) {
            if(opcode != 0xEB && (opcode < 0x70 || opcode > 0x7F))
                throw new ArgumentOutOfRangeException("opcode","短分支操作码无效。");
            bytes.Add(opcode); fixups.Add(Tuple.Create(bytes.Count,name,false)); bytes.Add(0);
        }
        internal void NearBranch(byte opcode,string name) {
            if(opcode < 0x80 || opcode > 0x8F)
                throw new ArgumentOutOfRangeException("opcode","条件长分支操作码无效。");
            bytes.AddRange(new byte[]{0x0F,opcode}); fixups.Add(Tuple.Create(bytes.Count,name,true)); Dword(0);
        }
        internal void JumpLabel(string name) { bytes.Add(0xE9); fixups.Add(Tuple.Create(bytes.Count,name,true)); Dword(0); }
        internal void Jump(uint target) { bytes.AddRange(PeSectionService.NearJump(rva+(uint)bytes.Count,target)); }
        internal void Call(uint target) { bytes.AddRange(PeSectionService.NearCall(rva+(uint)bytes.Count,target)); }
        internal void ConditionalJump(byte opcode,uint target) {
            if(opcode < 0x80 || opcode > 0x8F)
                throw new ArgumentOutOfRangeException("opcode","条件长分支操作码无效。");
            bytes.AddRange(new byte[]{0x0F,opcode});
            Dword(unchecked((int)(target-(rva+(uint)bytes.Count+4))));
        }
        internal byte[] Finish(int size)
        {
            foreach(var f in fixups) {
                int displacement=labels[f.Item2]-f.Item1-(f.Item3?4:1);
                if(f.Item3) { byte[] v=BitConverter.GetBytes(displacement); for(int j=0;j<4;j++) bytes[f.Item1+j]=v[j]; }
                else {
                    if(displacement < SByte.MinValue || displacement > SByte.MaxValue)
                        throw new InvalidOperationException("新增功能短分支越界："+rva.ToString("X")+" / "+f.Item2);
                    bytes[f.Item1]=unchecked((byte)(sbyte)displacement);
                }
            }
            if(bytes.Count>size) throw new InvalidOperationException("新增功能代码超出登记槽位："+rva.ToString("X")+"，实际"+bytes.Count+"，上限"+size);
            return bytes.Concat(Enumerable.Repeat((byte)0x90,size-bytes.Count)).ToArray();
        }
        internal static byte[] Hex(string text) { return text.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Select(s=>Convert.ToByte(s,16)).ToArray(); }
    }
}
