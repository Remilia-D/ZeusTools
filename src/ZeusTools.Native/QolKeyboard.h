/* SPDX-License-Identifier: GPL-3.0-only
 * Adapted from Andre Hamon's Zeus QOL d67cb53 keyboard mapping semantics.
 * The bounded parser, conflict-safe scroll binding and input routing are new. */
#ifndef ZEUS_QOL_KEYBOARD_H
#define ZEUS_QOL_KEYBOARD_H
typedef unsigned char QKByte;
typedef unsigned int QKWord;
extern const QKByte QKActions[17];
int QKAllowed(unsigned key);
void QKReset(QKByte *map);
int QKValidate(const QKByte *map);
int QKDecode(QKByte *map, const QKByte *bytes, unsigned length);
int QKEncode(const QKByte *map, QKByte *bytes, unsigned capacity);
unsigned QKInverse(const QKByte *map, unsigned action);
int QKBind(QKByte *map, unsigned action, unsigned physical);
int QKScroll(QKByte *map, int wasd);
/* 0 = swallow; 1..255 = canonical WM_KEYDOWN; 0x100+character =
 * canonical WM_CHAR. Non-gameplay/text/modifier cases pass through in adapter. */
unsigned QKRoute(const QKByte *map, unsigned physical, int repeated);
#endif
