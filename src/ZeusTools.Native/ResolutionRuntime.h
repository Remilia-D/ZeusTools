/* SPDX-License-Identifier: GPL-3.0-only */
#ifndef ZEUS_RESOLUTION_RUNTIME_H
#define ZEUS_RESOLUTION_RUNTIME_H
#define RW32 __attribute__((stdcall))
typedef unsigned char RU8;typedef unsigned short RU16;typedef unsigned int RU32;
extern RU32 QolResolutionEnabled,RRInitialMode,RRCurrentMode,RRLastMode,RRSaveFailed,RRModeRejected;
extern const char *const RRNames[];
void RRInitialize(void);void RRStartup(void);int RRApply(RU32 mode);int RRRevert(RU32 mode);void RRGood(RU32 mode);void RRSelect(RU32 n);RU32 RRCycle(void);
void *RRProc(const char *library,const char *name);
void *RRAllocate(RU32 n);void RRRelease(void*p);
int RRPath(const char*relative,RU16*out);
RU8 *RRRead(const char*relative,RU32 limit,RU32*size);
RU8 *RRImage(const char*path,RU32 width,RU32 height);
RU32 RRMap(const char*path,void**pixels,RU32*w,RU32*h);
const RU8 *RRMaterialBytes(const char *name,RU32 *size);
#endif
