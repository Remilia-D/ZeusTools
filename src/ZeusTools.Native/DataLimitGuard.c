/* Managed data-limits v1: read-only ordinary SAV preflight. Never rewrites saves.
 * The game loads accepted original/legacy/doubled records into the larger pools.
 */
typedef unsigned char u8; typedef unsigned int u32;
extern u8 dl_header[6008];
#define U32(p) (*(const u32*)(p))
#define READ ((int(*)(int,void*,unsigned))0x5cfbed)
#define SEEK ((int(*)(int,int,int))0x5cff90)
#define OPEN ((int(*)(const char*,int))0x5d444f)
#define CLOSE ((int(*)(int))0x5ce0e1)
static int entry(int n,unsigned size,unsigned count){u8 *p=dl_header+8+n*20;return U32(p)==1&&U32(p+8)==size&&U32(p+12)==count;}
int dl_header_kind(void){
 if(U32(dl_header)!=321||U32(dl_header+4)!=139)return 0;
 unsigned w=U32(dl_header+580),paths=U32(dl_header+8+29*20+12),build=U32(dl_header+8+35*20+12),army=U32(dl_header+8+31*20+12);
 if(!entry(28,388,w)||!entry(29,2,paths)||!entry(30,1,paths*500)||!entry(31,156,army)||!entry(35,280,build)||!entry(73,2,build))return 0;
 if(paths==1000&&build==4000&&army==100)return w==2000?1:w==3000?2:0;
 if(w==4000&&paths==2000&&build==8000)return army==100?3:army==200?4:0;
 return 0;
}
int dl_open(const char *path,int flags){
 int fd=OPEN(path,flags),length,pos=0,parts=0;
 if(fd<0)return fd;
 length=SEEK(fd,0,2);if(length<6008||length>268435456)goto bad;
 while(pos<=length-6008){
  if(SEEK(fd,pos,0)!=pos||READ(fd,dl_header,6008)!=6008||!dl_header_kind())goto bad;
  pos+=6008;if(++parts>64)goto bad;
  int ended=0;
  for(unsigned i=3;i<300;i++){
   u8 *e=dl_header+8+i*20;u32 compressed=U32(e),size=U32(e+8),count=U32(e+12);
   if(!size){if(i<=73)goto bad;ended=1;break;}
   if(compressed>1||size>2400000||count>2400000|| (count && size>2400000/count))goto bad;
   u32 bytes=size*count;
   if(compressed){int stored;if(pos>length-4||SEEK(fd,pos,0)!=pos||READ(fd,&stored,4)!=4)goto bad;pos+=4;
    if(stored>=0){if((u32)stored>2400000)goto bad;bytes=(u32)stored;}}
   if(bytes>(u32)(length-pos))goto bad;pos+=(int)bytes;
  }
  if(!ended)goto bad;
  /* Adventure saves may place footer bytes between complete chapter parts.
   * Search only outside parsed block payloads; each matching header is checked. */
  while(pos<length){
   unsigned n=(unsigned)(length-pos);if(n>6008)n=6008;
   if(SEEK(fd,pos,0)!=pos||READ(fd,dl_header,n)!=(int)n)goto bad;
   unsigned i;for(i=0;i+8<=n;i++)if(U32(dl_header+i)==321&&U32(dl_header+i+4)==139)break;
   if(i+8<=n){pos+=(int)i;break;}
   if(n<=8){pos=length;break;}pos+=(int)n-7;
  }
  if(pos==length)break;
 }
 if(pos!=length||!parts||SEEK(fd,0,0)!=0)goto bad;
 return fd;
 bad:CLOSE(fd);return -1;
}
