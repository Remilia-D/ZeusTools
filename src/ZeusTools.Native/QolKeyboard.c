/* SPDX-License-Identifier: GPL-3.0-only; see QolKeyboard.h. */
#include "QolKeyboard.h"
const QKByte QKActions[17]={0,0x52,0x21,0x22,0x50,0x20,0xbd,0x31,0x32,0x33,0x34,0x35,0x36,0x37,0x38,0x39,0x30};
int QKAllowed(unsigned k){return k==0x20||k==0xbd||(k>=0x21&&k<=0x28)||k==0x2d||k==0x2e||(k>=0x30&&k<=0x39)||(k>=0x41&&k<=0x5a);}
void QKReset(QKByte *m){unsigned i;for(i=0;i<256;i++)m[i]=(QKByte)i;}
int QKValidate(const QKByte *m){QKByte seen[256];unsigned i,v;for(i=0;i<256;i++)seen[i]=0;for(i=0;i<256;i++){v=m[i];if(v){if(seen[v])return 0;seen[v]=1;}if(v!=i&&(!QKAllowed(i)||(v&&!QKAllowed(v))))return 0;}return m[0]==0;}
int QKDecode(QKByte*m,const QKByte*b,unsigned n){unsigned i;if(n!=260||b[0]!='K'||b[1]!='Z'||b[2]!='S'||(b[3]!='1'&&b[3]!='2')||!QKValidate(b+4))return 0;for(i=0;i<256;i++)m[i]=b[i+4];return 1;}
int QKEncode(const QKByte*m,QKByte*b,unsigned n){unsigned i;if(n<260||!QKValidate(m))return 0;b[0]='K';b[1]='Z';b[2]='S';b[3]='2';for(i=0;i<256;i++)b[i+4]=m[i];return 260;}
unsigned QKInverse(const QKByte*m,unsigned a){unsigned i;if(!a)return 0;for(i=1;i<256;i++)if(m[i]==a)return i;return 0;}
static int action(unsigned k){unsigned i;if(k>=0x25&&k<=0x28)return 1;for(i=1;i<17;i++)if(QKActions[i]==k)return 1;return 0;}
int QKBind(QKByte*m,unsigned a,unsigned p){unsigned old,displaced;if(!QKAllowed(a)|| (p&&!QKAllowed(p))||!QKValidate(m))return 0;old=QKInverse(m,a);if(old==p)return 1;if(!p){if(old)m[old]=0;return QKValidate(m);}displaced=m[p];m[p]=(QKByte)a;if(old)m[old]=(QKByte)(displaced&&!action(displaced)?displaced:0);return QKValidate(m);}
/* A scrolling mode moves existing assignments by swapping physical slots;
 * unlike upstream's eight blind overwrites, every target remains unique. */
int QKScroll(QKByte*m,int wasd){static const QKByte letter[4]={0x57,0x53,0x41,0x44},arrow[4]={0x26,0x28,0x25,0x27};unsigned i,p,old,v;if(!QKValidate(m))return 0;for(i=0;i<4;i++){p=wasd?letter[i]:arrow[i];old=QKInverse(m,arrow[i]);if(old==p)continue;v=m[p];m[p]=arrow[i];if(old)m[old]=(QKByte)v;}return QKValidate(m);}
unsigned QKRoute(const QKByte*m,unsigned p,int repeated){unsigned v;(void)repeated;if(p>255||!QKAllowed(p))return p;v=m[p];if(!v)return 0;if(v==0xbd)return 0x100+'-';if(v==0x20||v==0x50||v==0x4d||(v>=0x30&&v<=0x39))return 0x100+v;return v;}
