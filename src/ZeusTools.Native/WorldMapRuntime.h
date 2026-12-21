/* SPDX-License-Identifier: GPL-3.0-only */
#ifndef ZEUS_WORLD_MAP_RUNTIME_H
#define ZEUS_WORLD_MAP_RUNTIME_H
#include "ResolutionRuntime.h"
typedef struct { int scale, x, y, width, height, off; } WMFit;
int WMMapIndex(const char *name);
int WMComputeFit(int kind, int viewport, int screen_height, WMFit *fit);
void WMPlace(int kind, const WMFit *fit, int *x, int *y, int *width, int *height);
int WMAllowed(int index);
void WMForgetMap(int index);
void WMPublishMap(int index, void **slot, int width, int height, const WMFit *fit);
void WMInstallBackup(int index, RU8 *pixels, RU32 bytes);
void WMBlockMap(int index);
void WMReset(void);
RU32 WMEnter(RU32 caller, RU32 saving);
RU32 WMLeave(void);
#endif
