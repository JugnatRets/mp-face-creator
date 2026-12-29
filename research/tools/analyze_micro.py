import numpy as np, glob, os
def load(p):
    b=open(p,'rb').read(); nv,ni=np.frombuffer(b,'<i4',2); return np.frombuffer(b,'<f4',nv*8,8).reshape(nv,8), np.frombuffer(b,'<u2',ni,8+nv*32)
names="""nose_thin nose_wide nose_up nose_down nose_long nose_short nose_profile_crooked nose_profile_curved nose_tip_up nose_tip_down nose_broke_left nose_broke_right brow_up brow_down brow_in brow_out cheek_up cheek_down cheek_in cheek_out cheek_puffed cheek_gaunt eyes_wide eyes_squinted lips_fat lips_thin jaw_narrow jaw_wide jaw_round jaw_square chin_up chin_down chin_in chin_out chin_pointed chin_square chin_bum neck_male""".split()
H=np.stack([load(p)[0] for p in sorted(glob.glob('data/mesh/m/head_???_r.g0.bin'))]); P=H[:,:,:3]
mi={n:load(f'data/mesh/micro_m/micro_{n}.g0.bin') for n in names}
idx=load('data/mesh/m/head_000_r.g0.bin')[1]
print('micro indices equal head indices:',all(np.array_equal(i,idx) for v,i in mi.values()))
U=np.stack([v[:,:3] for v,i in mi.values()]); print('raw micro range',U.min((0,1)),U.max((0,1)),' |max|',np.abs(U).max())
isdelta=np.abs(U).max()<0.1; print('stored as offsets:',isdelta)
if not isdelta:
    med=np.median(U,0); d=np.linalg.norm(P-med,axis=2).mean(1)
    print('median micro vs heads: nearest',d.argmin(),f'{d.min()*1000:.3f}mm; vs mean of 46: {np.linalg.norm(P.mean(0)-med,axis=1).mean()*1000:.3f}mm; mean 0-20: {np.linalg.norm(P[:21].mean(0)-med,axis=1).mean()*1000:.3f}; mean 21-41: {np.linalg.norm(P[21:42].mean(0)-med,axis=1).mean()*1000:.3f}')
    base=med
else: base=0
D=U-base; ref=P[0]
print(f"{'slot':>4} {'morph':22}{'moved':>6}{'max mm':>8}   centre of motion (x,y,z)    main direction")
for k,n in enumerate(names):
    L=np.linalg.norm(D[k],axis=1); mv=L>5e-5; w=L/L.sum() if L.sum() else L
    c=(ref*w[:,None]).sum(0); a=np.abs(ref[:,0]); dd=(D[k]*w[:,None]).sum(0)
    print(f"{k//2 if k<36 else k-18:>4} {n:22}{mv.sum():>6}{L.max()*1000:>8.2f}   {np.round(c,3)}   {np.round(dd*1000,2)}")
np.savez('data/morphs.npz',heads=H,micro=D,idx=idx,names=np.array(names))
