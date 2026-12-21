/* Market stock generation 3. Native movement and scheduling remain in Zeus.
 * Freestanding i686 C, compiled to a relocation-described RX payload. No heap,
 * OS imports or mutable globals. Persistent state is the Figure type union.
 */
typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;
typedef signed short i16;
extern u8 figures[];
extern const int market_factor;
#define U8(p,o) (*(u8*)((p)+(o)))
#define U16(p,o) (*(u16*)((p)+(o)))
#define I16(p,o) (*(i16*)((p)+(o)))
#define U32(p,o) (*(u32*)((p)+(o)))
#define FN(a,t) ((t)(a))
#define COUNT (*(int*)0xDBB838)
#define BCOUNT (*(int*)0x91EBF8)
#define MAGIC 0x3352534DU
#define HORSE_MAGIC 0x33525348U
#define VENDOR_MAGIC 0x3356534DU
#define OLD_MAGIC 0x3252534DU
#define LOADED_RESULT 0x40000000
#define SOURCE_LOST 1
#define DEST_LOST 2
#define CANCEL 4
#define ROUTED 8
#define SETTLED 16
#define UNKNOWN 32
#define PREDECESSOR_LOST 64
#define LEGACY 128
#define OLD_HORSE_MAGIC 0x32525348U
#define ORDINARY 0
#define HORSE 1
#define PHYSICAL_HORSE 43
#define PAIR 2
#define AUXILIARY 3
#pragma pack(push,1)
typedef struct {
 u32 magic;
 u16 amount; u8 kind,flags;
 u16 root,root_serial,source,source_serial;
 u16 partner,partner_serial,pred_serial,source_type;
 u16 horse,horse_serial,remain_a,remain_b;
 u32 horse_c8,horse_cc,loss;
 u16 route_target,route_serial;
 u32 reserved;
} Cargo;
#pragma pack(pop)
typedef char check_cargo_size[(sizeof(Cargo)==52)?1:-1];
static u8 *fig(int id) { return figures+388*id; }
static u8 *building(int id) { return (u8*)0x92E658+280*id; }
static int bounded(int id) { return id>0 && id<=32767 && id<=COUNT; }
static int valid_building(int id) { return id>0 && id<=32767 && id<=BCOUNT && U8(building(id),0)==1; }
static Cargo *cargo(int id) { return (Cargo*)(fig(id)+0xC8); }
static int managed(int id) { return bounded(id) && U8(fig(id),10)==47 && cargo(id)->magic==MAGIC; }
/* A marker identifies ownership, not a valid quantity. Damaged owned records
 * stay held so native fixed-100 settlement cannot reinterpret them. */
static int valid_cargo(int id) {
 Cargo *s=cargo(id);int limit=(s->flags&LEGACY)?300:100,slot=U8(fig(id),122);
 if(s->kind>AUXILIARY || s->amount>limit || !s->root || s->root>32767 || !s->source || s->source>32767)return 0;
 if((s->flags&SETTLED) && (s->amount || s->remain_a || s->remain_b))return 0;
 if(s->kind==ORDINARY)return slot<12 && !s->remain_a && !s->remain_b;
 /* Generation 2 persisted the registered role but not source type. When the
  * source is already gone its known role still permits delivery/loss closure. */
 int legacy_gone=(s->flags&(LEGACY|SOURCE_LOST))==(LEGACY|SOURCE_LOST) && !s->source_type;
 if(s->kind==HORSE)return slot==15 && (s->source_type==133 || legacy_gone) && (s->amount==0 || s->amount==100) && !s->remain_a && !s->remain_b;
 if(s->source_type!=212 && !legacy_gone)return 0;
 if(s->kind==AUXILIARY)return slot==19 && !s->amount && !s->remain_a && !s->remain_b;
 return slot==15 && s->remain_a<=s->amount && s->remain_b<=s->amount && ((s->flags&LEGACY) || s->amount==0 || s->amount==100);
}
static int min(int a,int b) { return a<b?a:b; }
static int max(int a,int b) { return a>b?a:b; }
int market_root(int id) {
 for(int n=0;n<64;n++) {
  if(!valid_building(id))return 0;
  int type=U16(building(id),16);
  if(type==63 || type==64)return id;
  if(type<68 || type>73)return 0;
  id=I16(building(id),56);
 }
 return 0;
}
static int market_vendor(int id,int owner) {
 return bounded(id) && U8(fig(id),14)==1 && U8(fig(id),10)==37 && market_root(U16(fig(id),90))==market_root(owner) && market_root(owner)!=0;
}
static int resource(int slot) {
 static const signed char codes[20]={7,6,5,4,3,1,2,8,21,20,14,18,-1,-1,-1,15,-1,-1,-1,22};
 return slot>=0 && slot<20 ? codes[slot] : -1;
}
static int slot_for(int res) { for(int i=0;i<20;i++)if(resource(i)==res)return i;return -1; }
static int allocate(int vendor,int direction) {
 return FN(0x4D9FD0,int(*)(int,int,int,int,int,int))(1,47,I16(fig(vendor),20),I16(fig(vendor),22),direction,1);
}
static void discard(int id) { if(bounded(id)) { U8(fig(id),14)=2; FN(0x4DA250,void(*)(int))(id); } }
static void stamp(int id,int vendor,int owner,int source,int parent,int slot,int kind) {
 u8 *f=fig(id);Cargo *s=cargo(id);u8 *p=(u8*)s;
 for(int i=0;i<52;i++)p[i]=0;
 s->magic=MAGIC;s->kind=kind;s->root=market_root(owner);s->root_serial=U16(building(s->root),22);
 s->source=source;s->source_serial=U16(building(source),22);s->source_type=U16(building(source),16);
 s->pred_serial=bounded(parent)?U16(fig(parent),134):0;
 s->reserved=U16(building(U16(fig(vendor),90)),22);
 U16(f,90)=U16(fig(vendor),90);U16(f,94)=source;U16(f,104)=parent;U8(f,122)=slot;
}
static int trip_slot(int vendor,int slot) {
 for(int i=0;i<5;i++)if((int)U32(fig(vendor),156+i*4)==slot)return i;
 return -1;
}
static int allowance(int vendor,int slot,int ceiling) {
 u8 *f=fig(vendor);
 /* Figure37 plan arrays end at D7. D8..E0 are its private trip counters. */
 if(U32(f,0xD8)!=VENDOR_MAGIC) {
  U32(f,0xD8)=VENDOR_MAGIC;for(int i=0;i<5;i++)U8(f,0xDC+i)=0;
 }
 int i=trip_slot(vendor,slot);return i<0?0:max(0,ceiling-U8(f,0xDC+i));
}
static void counted(int vendor,int slot) { int i=trip_slot(vendor,slot);if(i>=0)U8(fig(vendor),0xDC+i)++; }
static int debit(int source,int res,int requested,int food) {
 int remainder=food && U16(building(source),16)==57 ? FN(0x48B830,int(*)(int,int,int))(source,res,requested) : FN(0x489CC0,int(*)(int,int,int))(source,res,requested);
 return remainder>=0 && remainder<=requested ? requested-remainder : 0;
}
static int take_horse(int id,int source) {
 u8 *b=building(source);Cargo *s=cargo(id);
 if(U16(b,16)!=133)return 0;
 for(int n=0;n<6;n++) {
  int h=I16(b,86+n*2);if(!bounded(h) || U8(fig(h),14)!=1)continue;
  if(U8(fig(h),10)!=PHYSICAL_HORSE)return 0;
  if(!FN(0x4CF270,u8(*)(int))(source))return 0;
  s->horse=h;s->horse_serial=U16(fig(h),134);s->horse_c8=U32(fig(h),200);s->horse_cc=U32(fig(h),204);
  U32(fig(h),200)=HORSE_MAGIC;U16(fig(h),204)=id;U16(fig(h),206)=U16(fig(id),134);return 100;
 }
 return 0;
}
static int load(int res,int batches,int vendor,int owner,int source,int parent,int kind,int food) {
 int slot=slot_for(res),total=0;
 if(slot<0 || !valid_building(source))return LOADED_RESULT;
 batches=min(max(batches,0),allowance(vendor,slot,food?8:4));
 for(int n=0;n<batches;n++) {
  int id=allocate(vendor,kind==PAIR?8:0);if(!id)break;
  int other=0;
  if(kind==PAIR) { other=allocate(vendor,8);if(!other){discard(id);break;} }
  stamp(id,vendor,owner,source,parent,kind==PAIR?15:slot,kind);
  Cargo *s=cargo(id);int amount=0;
  if(kind==PAIR) {
   u8 *b=building(source);
   if(U16(b,16)==212 && I16(b,116)>=100 && I16(b,220)>=100) {
    I16(b,116)-=100;I16(b,220)-=100;amount=100;
    stamp(other,vendor,owner,source,id,19,AUXILIARY);
    s->partner=other;s->partner_serial=U16(fig(other),134);s->remain_a=100;s->remain_b=100;
    cargo(other)->partner=id;cargo(other)->partner_serial=U16(fig(id),134);
   }
  } else if(kind==HORSE)amount=take_horse(id,source);
  else amount=debit(source,res,100,food);
  s->amount=amount;
  if(kind==ORDINARY && slot==11 && amount%100)s->flags|=CANCEL;
  if(!amount) { s->flags=SETTLED;discard(id);if(other)discard(other);break; }
  parent=other?other:id;total+=amount;counted(vendor,slot);
 }
 return LOADED_RESULT|total;
}
extern int original_food(int,int,int,int,int,int);
extern int original_goods(int,int,int,int,int,int);
extern int original_horse(int,int,int,int,int,int);
extern int original_chariot(int,int,int,int,int,int);
int food(int r,int n,int v,int m,int s,int p) {return market_vendor(v,m)?load(r,n,v,m,s,p,ORDINARY,1):original_food(r,n,v,m,s,p);}
int goods(int r,int n,int v,int m,int s,int p) {return market_vendor(v,m)?load(r,n,v,m,s,p,ORDINARY,0):original_goods(r,n,v,m,s,p);}
int horse(int r,int n,int v,int m,int s,int p) {return market_vendor(v,m)?load(r,n,v,m,s,p,HORSE,0):original_horse(r,n,v,m,s,p);}
int chariot(int r,int n,int v,int m,int s,int p) {return market_vendor(v,m) && FN(0x4200F0,u8(*)(int))(0)?load(r,n,v,m,s,p,PAIR,0):original_chariot(r,n,v,m,s,p);}

static int source_ok(Cargo *s) {
 return !(s->flags&SOURCE_LOST) && valid_building(s->source) && U16(building(s->source),22)==s->source_serial && U16(building(s->source),16)==s->source_type;
}
static int destination_ok(Cargo *s) {
 return !(s->flags&DEST_LOST) && valid_building(s->root) && U16(building(s->root),22)==s->root_serial && market_root(s->root)==s->root;
}
static int same_partner(int id) {
 Cargo *s=cargo(id);int p=s->partner;
 if(!managed(p) || !valid_cargo(p))return 0;
 Cargo *other=cargo(p);
 return U16(fig(p),134)==s->partner_serial && other->partner==id && other->partner_serial==U16(fig(id),134) &&
  (s->kind==PAIR?other->kind==AUXILIARY:s->kind==AUXILIARY && other->kind==PAIR) &&
  s->root==other->root && s->root_serial==other->root_serial && s->source==other->source && s->source_serial==other->source_serial;
}
static int physical_ok(int id) {
 Cargo *s=cargo(id);int h=s->horse;
 return bounded(h) && U8(fig(h),10)==PHYSICAL_HORSE && U8(fig(h),14)==2 && U16(fig(h),134)==s->horse_serial && U32(fig(h),200)==HORSE_MAGIC && U16(fig(h),204)==id && U16(fig(h),206)==U16(fig(id),134);
}
/* Native take has no matching general stock API: return the reserved physical
 * record to the native six-slot ranch list, reversing 4CF270 exactly. */
static int release_horse(int id,int restore) {
 Cargo *s=cargo(id);if(!physical_ok(id))return 0;
 u8 *h=fig(s->horse);
 if(restore) {
  if(!source_ok(s) || s->source_type!=133)return 0;
  u8 *b=building(s->source);int n;
  if(U8(b,168)>=6)return 0;
  for(n=0;n<6;n++)if(I16(b,86+2*n)==0)break;
  if(n==6)return 0;
  U16(b,86+2*n)=s->horse;U8(b,168)++;U8(h,14)=1;
 }
 U32(h,200)=s->horse_c8;U32(h,204)=s->horse_cc;s->horse=0;
 return 100;
}
static void finish(int id) {
 Cargo *s=cargo(id);s->amount=0;s->remain_a=s->remain_b=0;s->flags|=SETTLED;
 if(s->kind==PAIR && same_partner(id)) {
  cargo(s->partner)->flags|=SETTLED;U8(fig(s->partner),14)=2;
 }
 U8(fig(id),14)=2;
}
/* All positive values are widened before addition. Existing negative/corrupt
 * signed slots are not normalized or credited. Military units stay whole. */
static int room_add(u8 *b,int at,int wanted,int whole) {
 int before=I16(b,at);if(before<0)return 0;
 int add=min(wanted,32767-before);if(whole)add=add/100*100;
 I16(b,at)=before+add;return add;
}
static int return_goods(int id) {
 Cargo *s=cargo(id);int amt=s->amount,slot=U8(fig(id),122),res=resource(slot);
 if(res<0)return 0;
 u8 *b=building(s->source);int got;
 if(s->source_type==57) {
  if(res<1 || res>8)return 0;
  int before=I16(b,86+res*2);
  if(before<0)return 0;
  amt=min(amt,32767-before);
  got=FN(0x48B680,int(*)(int,int,int,int))(s->source,res,0,amt);
 } else got=FN(0x4895B0,int(*)(int,int,int))(s->source,res,amt);
 return got>=0 && got<=amt?got:0;
}
static void refund(int id) {
 Cargo *s=cargo(id);s->flags|=CANCEL;
 if(!source_ok(s))return;
 if(s->kind==PAIR) {
  u8 *b=building(s->source);
  s->remain_a-=room_add(b,116,s->remain_a,(s->flags&LEGACY)?0:1);
  s->remain_b-=room_add(b,220,s->remain_b,(s->flags&LEGACY)?0:1);
  if(!s->remain_a && !s->remain_b)finish(id);
 } else {
  int got=s->kind==HORSE?release_horse(id,1):return_goods(id);
  s->amount-=got;if(!s->amount)finish(id);
 }
}
static int endpoint(int id) {
 Cargo *s=cargo(id);
 if(s->flags&CANCEL)return source_ok(s)?s->source:0;
 if(!destination_ok(s))return 0;
 int home=U16(fig(id),90);
 if(valid_building(home) && U16(building(home),22)==(u16)s->reserved && market_root(home)==s->root)return home;
 return s->root;
}
static int at_endpoint(int id) {
 int target=endpoint(id);if(!target)return 0;
 return I16(fig(id),20)==I16(building(target),38) && I16(fig(id),22)==I16(building(target),40);
}
static int route(int id) {
 Cargo *s=cargo(id);int target=endpoint(id);if(!target)return 0;
 u8 *b=building(target),*f=fig(id);int x=I16(b,38),y=I16(b,40);
 if(x<=0 || y<=0 || x>=228 || y>=228)return 0;
 if(!(s->flags&ROUTED) || s->route_target!=target || s->route_serial!=U16(b,22) || I16(f,36)!=x || I16(f,38)!=y || U8(f,17)>=8) {
  FN(0x4D8990,void(*)(int,int))(id,1);
  U16(f,36)=x;U16(f,38)=y;U32(f,40)=(*(int*)0xDA2F80)+x+228*y;
  U32(f,268)|=0x800;U8(f,17)=0;U8(f,89)=FN(0x4E1B20,int(*)(int,int))(id,8);s->flags|=ROUTED;s->route_target=target;s->route_serial=U16(b,22);
 }
 return 1;
}
static void deliver(int id) {
 Cargo *s=cargo(id);
 if(!destination_ok(s) || s->flags&CANCEL)return;
 int slot=U8(fig(id),122);if(slot>=19)return;
 if(s->kind==PAIR && (!same_partner(id) || s->remain_a!=s->amount || s->remain_b!=s->amount)){s->flags|=CANCEL;return;}
 if(s->kind==HORSE && !physical_ok(id)){s->flags|=UNKNOWN;return;}
 int take=s->amount;
 /* Reserve the market representation before committing the physical horse. */
 int before=I16(building(s->root),86+slot*2);
 if(before<0)return;
 take=min(take,32767-before);if(s->kind!=ORDINARY || slot==11 || slot==15)take=take/100*100;
 if(!take)return;
 if(s->kind==HORSE && !release_horse(id,0))return;
 I16(building(s->root),86+slot*2)=before+take;s->amount-=take;
 if(s->kind==PAIR){s->remain_a-=take;s->remain_b-=take;}
 if(!s->amount)finish(id);
}
static int unrecognized_cargo(int id);
/* Called only at native settlement/route-arrival boundaries; no movement. */
int settle(int id) {
 if(!managed(id))return unrecognized_cargo(id);
 Cargo *s=cargo(id);
 if(!valid_cargo(id)){s->flags|=UNKNOWN;return 1;}
 if(s->flags&(SETTLED|UNKNOWN))return 1;
 if(s->kind==AUXILIARY) {
  if(same_partner(id) && cargo(s->partner)->flags&SETTLED)finish(id);
  else if(!same_partner(id)){s->loss=0;finish(id);}
  return 1;
 }
 if(!at_endpoint(id)){route(id);return 1;}
 if(s->flags&CANCEL)refund(id);else deliver(id);
 return 1;
}
static int predecessor_ok(int id) {
 int p=U16(fig(id),104);Cargo *s=cargo(id);
 if(s->flags&PREDECESSOR_LOST || !bounded(p) || U8(fig(p),14)!=1 || U16(fig(p),134)!=s->pred_serial)return 0;
 if(U8(fig(p),10)==37)return market_vendor(p,s->root);
 return managed(p) && cargo(p)->root==s->root && cargo(p)->root_serial==s->root_serial && !(cargo(p)->flags&(SETTLED|CANCEL));
}
/* Frozen generation-2 union: C8 magic, CC flags, D0/D2 root/serial,
 * D4 source serial, D6/D8 pair/serial, DA horse count, DC..E0 IDs,
 * E2 source, E4..FB saved physical-horse words. Never infer quantity from tier.
 * Old records lack predecessor/home generations, so resume through native
 * endpoint routing instead of trusting a possibly recycled predecessor. */
static void copy52(u8 *to,u8 *from){for(int i=0;i<52;i++)to[i]=from[i];}
static void import_state(int id,u8 *old,int kind,int amount) {
 Cargo *s=cargo(id);for(int i=0;i<52;i++)((u8*)s)[i]=0;
 s->magic=MAGIC;s->kind=kind;s->amount=amount;s->flags=LEGACY|PREDECESSOR_LOST;
 s->root=U16(old,8);s->root_serial=U16(old,10);s->source=U16(old,26);s->source_serial=U16(old,12);
 s->partner=U16(old,14);s->partner_serial=U16(old,16);s->reserved=0xFFFFFFFFU;
 if(U32(old,4)&0x100)s->flags|=SOURCE_LOST;
 if(U32(old,4)&0x200)s->flags|=DEST_LOST|CANCEL;
 if(U32(old,4)&0x1000)s->flags|=CANCEL;
 if(valid_building(s->source) && U16(building(s->source),22)==s->source_serial)s->source_type=U16(building(s->source),16);
 else s->flags|=SOURCE_LOST;
 U16(fig(id),116)=0;U16(fig(id),104)=0;
}
static int old_pair(int id,int other) {
 if(!bounded(other) || U8(fig(other),10)!=47 || U8(fig(other),14)==0 || cargo(other)->magic!=OLD_MAGIC)return 0;
 u8 *a=(u8*)cargo(id),*b=(u8*)cargo(other);
 if(U16(a,14)!=other || U16(b,14)!=id || U16(a,16)!=U16(fig(other),134) || U16(b,16)!=U16(fig(id),134))return 0;
 for(int i=8;i<=12;i+=2)if(U16(a,i)!=U16(b,i))return 0;
 return U16(a,26)==U16(b,26) && U16(fig(id),116)==U16(fig(other),116);
}
static int adopt_legacy(int id) {
 u8 saved[52];copy52(saved,(u8*)cargo(id));int k=U32(saved,4)&7,amount=U16(fig(id),116);
 if((U32(saved,4)&~0x1F07U)!=0 || k<1 || k>4 || !U16(saved,8) || amount>300)return 0;
 int slot=U8(fig(id),122);
 if((k==1 && (slot>=19 || resource(slot)<0)) || ((k==2 || k==4) && slot!=15) || (k==3 && slot!=19))return 0;
 if(k==1){import_state(id,saved,ORDINARY,amount);if(U8(fig(id),122)==11 && amount%100)cargo(id)->flags|=CANCEL;if(!amount)finish(id);return 1;}
 if(k==2 || k==3) {
  if(!amount){import_state(id,saved,k==2?PAIR:AUXILIARY,0);finish(id);return 1;}
  int partner=U16(saved,14);if(!old_pair(id,partner))return 0;
  u32 other_flags=U32((u8*)cargo(partner),4);int pk=other_flags&7;
  if((other_flags&~0x1F07U)!=0 || (k==2 && pk!=3)||(k==3 && pk!=2))return 0;
  u8 other[52];copy52(other,(u8*)cargo(partner));
  import_state(id,saved,k==2?PAIR:AUXILIARY,k==2?amount:0);
  import_state(partner,other,k==2?AUXILIARY:PAIR,k==2?0:amount);
  Cargo *owner=cargo(k==2?id:partner);owner->remain_a=owner->remain_b=amount;
  u32 combined=U32(saved,4)|other_flags;
  if(combined&0x100)owner->flags|=SOURCE_LOST;
  if(combined&0x200)owner->flags|=DEST_LOST|CANCEL;
  if(combined&0x1000)owner->flags|=CANCEL;
  if(amount%100)owner->flags|=CANCEL;
  if(!amount)finish(k==2?id:partner);return 1;
 }
 int horses[3],count=0;
 for(int i=0;i<3;i++) {
  int h=U16(saved,20+2*i);if(!h)continue;
  if(!bounded(h) || U8(fig(h),10)!=PHYSICAL_HORSE || U8(fig(h),14)!=2 || U32(fig(h),200)!=OLD_HORSE_MAGIC || U16(fig(h),204)!=id || U16(fig(h),206)!=U16(fig(id),134))return 0;
  for(int j=0;j<count;j++)if(horses[j]==h)return 0;
  horses[count++]=h;
 }
 if(amount!=count*100 || U16(saved,18)!=count)return 0;
 if(!count){import_state(id,saved,HORSE,0);finish(id);return 1;}
 int ids[3];ids[0]=id;
 for(int i=1;i<count;i++) {
  ids[i]=allocate(id,0);
  if(!ids[i]){for(int j=1;j<i;j++)discard(ids[j]);return 0;}
 }
 int home=U16(fig(id),90);
 for(int n=0;n<count;n++) {
  int h=horses[n],index=0;while(U16(saved,20+2*index)!=h)index++;
  import_state(ids[n],saved,HORSE,100);Cargo *s=cargo(ids[n]);s->partner=0;s->partner_serial=0;
  s->horse=h;s->horse_serial=U16(fig(h),134);s->horse_c8=U32(saved,28+8*index);s->horse_cc=U32(saved,32+8*index);
  U16(fig(ids[n]),90)=home;U16(fig(ids[n]),94)=s->source;U8(fig(ids[n]),122)=15;
  U32(fig(h),200)=HORSE_MAGIC;U16(fig(h),204)=ids[n];U16(fig(h),206)=U16(fig(ids[n]),134);
 }
 return 1;
}
static int unrecognized_cargo(int id) {
 if(!bounded(id) || U8(fig(id),10)!=47 || cargo(id)->magic==MAGIC || cargo(id)->magic==OLD_MAGIC)return 0;
 if(U16(fig(id),116))return 1;
 for(int i=0;i<52;i++)if(((u8*)cargo(id))[i])return 1;
 return 0;
}
/* Precondition guard before the unchanged native type47 lifecycle. */
int prepare(int id) {
 if(!bounded(id) || U8(fig(id),10)!=47)return 0;
 if(cargo(id)->magic==OLD_MAGIC && !adopt_legacy(id))return 1; /* unknown/incomplete historical state is held */
 if(!managed(id))return unrecognized_cargo(id);
 Cargo *s=cargo(id);
 if(!valid_cargo(id)){s->flags|=UNKNOWN;return 1;}
 if(s->flags&(SETTLED|UNKNOWN))return 1;
 if(s->kind==AUXILIARY) {
  if(!same_partner(id) || cargo(s->partner)->flags&SETTLED){finish(id);return 1;}
  /* The owner controls all material. The visual auxiliary has no refund. */
  if(cargo(s->partner)->flags&CANCEL)s->flags|=CANCEL;
 }
 if(!source_ok(s))s->flags|=SOURCE_LOST;
 if(!destination_ok(s))s->flags|=DEST_LOST|CANCEL;
 if((s->flags&(SOURCE_LOST|DEST_LOST))==(SOURCE_LOST|DEST_LOST)) {
  s->loss+=s->kind==PAIR?s->remain_a+s->remain_b:s->amount;
  if(s->kind==HORSE)release_horse(id,0);finish(id);return 1;
 }
 if(s->kind==PAIR && (!same_partner(id) || U8(fig(s->partner),14)!=1))s->flags|=CANCEL;
 if(at_endpoint(id) && ((s->flags&(ROUTED|CANCEL)) || !predecessor_ok(id))) {
  settle(id);return 1;
 }
 if((s->flags&(ROUTED|CANCEL)) || !predecessor_ok(id))return route(id)?0:1;
 return 0;
}
int routed(int id) {return managed(id) && (cargo(id)->flags&ROUTED)!=0;}
/* Hooks execute before native demolition and before IDs can be recycled. */
void deleting_building(int id) {
 for(int f=1;f<=COUNT && f<=32767;f++) {
  if(U8(fig(f),10)==47 && cargo(f)->magic==OLD_MAGIC) {
   if(U16(fig(f),0xE2)==id)U32(fig(f),0xCC)|=0x100;
   if(U16(fig(f),0xD0)==id)U32(fig(f),0xCC)|=0x200;
  }
  if(!managed(f) || cargo(f)->flags&SETTLED)continue;
  Cargo *s=cargo(f);
  if(s->source==id)s->flags|=SOURCE_LOST;
  if(s->root==id)s->flags|=DEST_LOST|CANCEL;
  if(U16(fig(f),90)==id)s->reserved=0xFFFFFFFFU;
 }
}
int keep_physical(int id) {
 if(!bounded(id) || U8(fig(id),10)!=PHYSICAL_HORSE)return 0;
 if(U32(fig(id),200)==OLD_HORSE_MAGIC) {
  int o=U16(fig(id),204);
  if(!bounded(o) || U8(fig(o),10)!=47 || cargo(o)->magic!=OLD_MAGIC || U16(fig(o),134)!=U16(fig(id),206) || (U32(fig(o),0xCC)&7)!=4 || !U16(fig(o),116))return 0;
  for(int i=0;i<3;i++)if(U16(fig(o),0xDC+2*i)==id)return 1;
  return 0;
 }
 if(U32(fig(id),200)!=HORSE_MAGIC)return 0;
 int owner=U16(fig(id),204);
 return managed(owner) && U16(fig(owner),134)==U16(fig(id),206) && cargo(owner)->kind==HORSE && cargo(owner)->amount && physical_ok(owner);
}
int keep_figure(int id) {
 if(keep_physical(id) || unrecognized_cargo(id))return 1;
 if(managed(id) && ((cargo(id)->flags&UNKNOWN) || !(cargo(id)->flags&SETTLED))) {U8(fig(id),14)=1;return 1;}
 if(bounded(id) && U8(fig(id),10)==47 && cargo(id)->magic==OLD_MAGIC)return 1;
 if(bounded(id) && (U8(fig(id),10)==37 || U8(fig(id),10)==47)) {
  for(int f=1;f<=COUNT && f<=32767;f++)if(managed(f) && !(cargo(f)->flags&SETTLED) && U16(fig(f),104)==id) {
   cargo(f)->flags|=PREDECESSOR_LOST;U16(fig(f),104)=0;
  }
 }
 return 0;
}

int target(int owner,int vanilla,int base,int floor) {
 return market_root(owner)?max(base*market_factor,floor):vanilla;
}
int threshold(int owner,int vanilla,int base) {
 return market_factor>1 && market_root(owner)?base*market_factor:vanilla;
}
int inventory(int owner,int slot) {
 if(slot==19 && market_root(owner) && FN(0x4200F0,u8(*)(int))(0))slot=15;
 return slot>=0 && slot<20?I16(building(owner),86+2*slot):0;
}
extern int original_dispatch(int,int,int);
int dispatch(int owner,int res,int special) {
 if(market_factor<=1 || special || !market_root(owner))return original_dispatch(owner,res,special);
 int food=FN(0x57B190,u8(*)(int))(res);
 int stock=food?FN(0x40CAC0,int(*)(int))(owner):FN(0x40CC10,int(*)(int,int))(owner,res);
 return stock<(food?1100:400)*market_factor;
}
extern void original_goods_plan(int,int*,int*);
void goods_plan(int owner,int *available,int *plan) {
 if(market_factor<=1 || !market_root(owner)){original_goods_plan(owner,available,plan);return;}
 const int slots[4]={8,11,10,9};int n=0;
 for(int k=0;k<5;k++)plan[k]=-1;
 for(int pass=0;pass<2;pass++)for(int k=0;k<4;k++) {
  int slot=slots[k],stock=I16(building(owner),86+slot*2);
  if(available[slot] && (pass==0?stock==0:stock>0 && stock<400*market_factor))plan[n++]=slot;
 }
}
extern int original_goods_select(int,int*,int*);
int goods_select(int owner,int *available,int *sources) {
 if(market_factor<=1 || !market_root(owner))return original_goods_select(owner,available,sources);
 const int slots[4]={8,11,10,9};int best=-1,amount=400*market_factor;
 for(int k=0;k<4;k++) {
  int slot=slots[k],stock=I16(building(owner),86+slot*2);
  if(available[slot] && stock>=0 && stock<amount){best=slot;amount=stock;}
 }
 if(best<0)return 0;U8(building(owner),174)=best;return sources[best];
}
int hera(int owner,int slot,int gift,int cap) {
 if(!market_root(owner))return 0;
 if(slot<0 || slot>=20 || gift<=0)return 1;
 int before=I16(building(owner),86+slot*2);
 if(before>=0)room_add(building(owner),86+slot*2,min(gift,max(0,cap-before)),0);
 return 1;
}

int inventory_index(int owner,int slot) {
 if(slot==19 && market_root(owner) && FN(0x4200F0,u8(*)(int))(0))slot=15;
 return owner*140+slot;
}
int below(int owner,int stock,int vanilla,int base) {return stock<threshold(owner,vanilla,base);}
