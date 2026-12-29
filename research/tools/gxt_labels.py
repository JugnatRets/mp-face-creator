import re,json
def jenk(s):
    h=0
    for c in s.lower().encode(): h=(h+c)&0xffffffff; h=(h+(h<<10))&0xffffffff; h^=h>>6
    h=(h+(h<<3))&0xffffffff; h^=h>>11; return (h+(h<<15))&0xffffffff
T={int(l[:8],16):l.rstrip('\n')[9:] for l in open('data/gxt.tsv',encoding='utf8') if len(l)>9 and l[8]=='\t'}
get=lambda s:T.get(jenk(s))
if __name__=='__main__':
    for pre,n in (('CC_EYEBRW_',36),('CC_MKUP_',100),('CC_BLUSH_',40),('CC_LIPSTICK_',12),('HAIR_BEARD',32),('CC_BODY_1_',18),('CC_EYECOLOR_',34),('CC_EYEC_',34),('FACE_E_C_',34),('CC_BEARD_',30),('CC_SKINBLEM_',26)):
        r=[(i,get(f'{pre}{i}')) for i in range(n)]; r=[x for x in r if x[1]]; print(pre,len(r),[t for i,t in r][:12],'...',[t for i,t in r][-3:])
    for w in ('Measles','Rosy Cheeks','Uneven',"Crow's Feet",'Cherub','Benjamin','Hannah','Misty','Emerald','Stubble','Resemblance','Skin Blemishes','Sun Damage','Moles & Freckles','Chest Hair','Brow'):
        print(w,[f'{h:08x}' for h,t in T.items() if t==w][:4])
