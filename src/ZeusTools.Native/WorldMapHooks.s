/* SPDX-License-Identifier: GPL-3.0-only */
.text
.globl WMDrawHook,WMClickHook,WMHit1Hook,WMHit2Hook,WMHit3Hook,WMHit4Hook,WMHit5Hook,WMSaveHook,WMEpilogue
# The original arguments and callee cleanup stay at their original addresses.
# A bounded C stack holds return addresses; all registers and flags survive.
.macro WM_ENTER saving, frame=0, outputs=0
 pushfl
 pushal
 pushl $\saving
 pushl (40+\frame)(%esp)
 call WMEnter
 addl $8,%esp
 cmpl $2,%eax
 je 8f
 testl %eax,%eax
 jz 7f
 movl $WMEpilogue,(36+\frame)(%esp)
7:
 popal
 popfl
 jmp 9f
8:
 popal
 popfl
 addl $\frame,%esp
 .if \outputs
 movl 4(%esp),%eax
 movl $0,(%eax)
 movl 8(%esp),%eax
 movl $-1,(%eax)
 .endif
 xorl %eax,%eax
 ret
9:
.endm
WMEpilogue:
 pushl $0
 pushfl
 pushal
 call WMLeave
 movl %eax,36(%esp)
 popal
 popfl
 ret
WMDrawHook:
 # Load the actual image before choosing its registered transform, including
 # the first frame after switching maps or resolutions.
 subl $0x54,%esp
 call 0x509a00
 call 0x460580
 WM_ENTER 0,0x54
 jmp 0x599dad
WMClickHook:
 WM_ENTER 0
 .byte 0x83,0xec,0x2c,0x53,0x55
 jmp 0x5c1d95
WMHit1Hook:
 WM_ENTER 0,0,1
 .byte 0x83,0xec,0x10,0xa1,0x38,0xa7,0xf2,0x00
 jmp 0x407368
WMHit2Hook:
 WM_ENTER 0
 .byte 0xa0,0x08,0xa7,0xf2,0x00
 jmp 0x407145
WMHit3Hook:
 WM_ENTER 0
 .byte 0xa0,0x08,0xa7,0xf2,0x00
 jmp 0x406ca5
WMHit4Hook:
 WM_ENTER 0
 .byte 0xa0,0x08,0xa7,0xf2,0x00
 jmp 0x421af5
WMHit5Hook:
 WM_ENTER 0
 .byte 0x0f,0xbe,0x05,0xb0,0xa7,0xf2,0x00
 jmp 0x421c77
WMSaveHook:
 WM_ENTER 1
 movl $0x7a160,%eax
 jmp 0x50e2c5
