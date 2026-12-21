/* SPDX-License-Identifier: GPL-3.0-only; game conventions from Zeus QOL d67cb53. */
.text
.globl QolInitHook,QolKeyDownHook,QolCharHook,QolPollHook,QolOpenHook,QolDrawHook,QolTextHook,QolWidthHook
QolInitHook:
 pushal
 call RRStartup
 popal
 # 0x5C3932 originally passes one cdecl HINSTANCE argument. Forward it:
 # this wrapper has added its own return address above the caller argument.
 pushl 4(%esp)
 call 0x50b980
 addl $4,%esp
 pushal
 call QolInitialize
 popal
 ret
QolKeyDownHook:
 pushal
 pushl 0x90(%esp)
 pushl %ebx
 call QolKeyDown
 addl $8,%esp
 movl %eax,16(%esp)
 popal
 testl %ebx,%ebx
 jz .Lkeydrop
 cmpl $256,%ebx
 jae .Lkeychar
 leal -8(%ebx),%ecx
 cmpl $0x6f,%ecx
 jmp 0x5c4e32
.Lkeychar:
 subl $256,%ebx
 movl %ebx,0x6c(%esp)
 movb 0xf2a6dd,%al
 jmp 0x5c5614
.Lkeydrop:
 jmp 0x5c591f
QolCharHook:
 pushal
 pushl 0x90(%esp)
 pushl %ebx
 call QolCharacter
 addl $8,%esp
 movl %eax,24(%esp)
 popal
 testl %ecx,%ecx
 jz .Lchardrop
 movb 0xf2a6dd,%al
 jmp 0x5c5614
.Lchardrop:
 jmp 0x5c591f
QolPollHook:
 pushl 4(%esp)
 call QolPoll
 addl $4,%esp
 ret $4
QolOpenHook:
 pushal
 call QolSetPage
 popal
 movl 0x781894,%eax
 jmp 0x401db5
QolDrawHook:
 call QolDrawPage
 testl %eax,%eax
 jnz .Ldrawdone
 movl 0x12bc820,%eax
 jmp 0x59af65
.Ldrawdone:
 ret
QolTextHook:
 pushl 8(%esp)
 pushl 8(%esp)
 call QolText
 addl $8,%esp
 testl %eax,%eax
 jnz .Ltextdone
 movl 4(%esp),%eax
 movl 0xf29f64,%edx
 jmp 0x507bfa
.Ltextdone:
 ret
QolWidthHook:
 jmp QolWidth

.globl RRSetModeHook,RRRevertHook,RRGoodHook,RRF7Hook,RRImageHook,RRMapHook,RRDisplayFailureHook
RRSetModeHook:
 pushal
 pushl 36(%esp)
 call RRApply
 addl $4,%esp
 cmpl $0,QolResolutionEnabled
 je .LRRsetready
 # The caller writes ESI into G_MODE after the cdecl size setter. Keep
 # both its saved ESI and the setter argument at the previous actual mode.
 movl RRAppliedGameMode,%eax
 movl %eax,4(%esp)
 movl %eax,36(%esp)
.LRRsetready:
 popal
 jmp 0x50bcc0
RRRevertHook:
 pushal
 pushl 36(%esp)
 call RRRevert
 addl $4,%esp
 cmpl $0,QolResolutionEnabled
 je .LRRrevertready
 # The revert caller has already overwritten G_MODE; use our saved actual mode.
 movl RRAppliedGameMode,%eax
 movl %eax,0xf2a770
 movl %eax,36(%esp)
.LRRrevertready:
 popal
 jmp 0x50bcc0
RRGoodHook:
 movl %ecx,0xf9c140
 pushal
 pushl %ecx
 call RRGood
 addl $4,%esp
 popal
 jmp 0x50c0d9
RRF7Hook:
 pushal
 call RRCycle
 movl %eax,28(%esp)
 popal
 pushl %eax
 call 0x5c4a30
 jmp 0x5c5434
RRDisplayFailureHook:
 testl %eax,%eax
 jz .LRRdisplayok
 cmpl $0,QolResolutionEnabled
 je .LRRoriginalfallback
 cmpl $3,0xf2a770
 jne .LRRoriginalfallback
 cmpl $0,RRCurrentMode
 je .LRRoriginalfallback
 movl $0,RRCurrentMode
 pushal
 pushl $3
 call RRApply
 addl $4,%esp
 popal
 pushl $3
 jmp 0x434046
.LRRoriginalfallback:
 movl 0xf2a770,%eax
 cmpl $1,%eax
 je .LRR800
 cmpl $3,%eax
 je .LRR800
 # Native 800 failed: explicitly request original 1024, not logical ID 10.
 movl $0,RRCurrentMode
 pushal
 pushl $3
 call RRApply
 addl $4,%esp
 popal
 pushl $3
 jmp 0x434046
.LRR800:
 pushal
 pushl $2
 call RRApply
 addl $4,%esp
 popal
 pushl $2
 jmp 0x434046
.LRRdisplayok:
 jmp 0x4340c8
RRImageHook:
 pushl 0xf2a6b0
 pushl 0xf2a6b4
 pushl 0xac(%esp)
 call RRImage
 addl $12,%esp
 testl %eax,%eax
 jz .LRRimageoriginal
 pushl %eax
 pushl %ebp
 call 0x5cc872
 addl $4,%esp
 popl %ebp
 movl %ebp,0x10(%esp)
 movl 0xf2a6b4,%esi
 movl 0xf2a6b0,%ebx
.LRRimageoriginal:
 movl 0xf2ab24,%ecx
 jmp 0x50512d
RRMapHook:
 pushl 16(%esp)
 pushl 16(%esp)
 pushl 16(%esp)
 pushl 16(%esp)
 call RRMap
 addl $16,%esp
 testl %eax,%eax
 jz .LRRmaporiginal
 ret
.LRRmaporiginal:
 jmp 0x504de0
