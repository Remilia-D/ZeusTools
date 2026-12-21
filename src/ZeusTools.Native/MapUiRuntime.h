/* SPDX-License-Identifier: GPL-3.0-only */
#ifndef ZEUS_MAP_UI_RUNTIME_H
#define ZEUS_MAP_UI_RUNTIME_H
#include "ResolutionRuntime.h"
void MUReset(void);
void MUOrigin(int *x,int *y);
void MUHeader(int x,int width);
int __attribute__((thiscall)) MUPanelDraw(void *self,RU32 id,int x,int y,int tint,void *mask,int mirror);
#endif
