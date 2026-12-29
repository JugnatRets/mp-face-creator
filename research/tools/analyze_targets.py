import numpy as np, glob, os, sys
def load(p):
    b=open(p,'rb').read(); nv,ni=np.frombuffer(b,'<i4',2)
    v=np.frombuffer(b,'<f4',nv*8,8).reshape(nv,8); i=np.frombuffer(b,'<u2',ni,8+nv*32); return v,i
S={}
for d in ('targets','m','f'):
    S[d]=[load(p) for p in sorted(glob.glob(f'data/mesh/{d}/head_???_r.g0.bin'))]
    v0,i0=S['m' if 'm' in S else d][0]
print({k:len(v) for k,v in S.items()})
ref=S['m'][0]
for d in S:
    print(d,'same indices:',sum(np.array_equal(i,ref[1]) for v,i in S[d]),'/',len(S[d]),' max uv diff vs male0:',max(np.abs(v[:,6:]-ref[0][:,6:]).max() for v,i in S[d]))
T=np.stack([v[:,:3] for v,i in S['targets']]); M=np.stack([v[:,:3] for v,i in S['m']]); F=np.stack([v[:,:3] for v,i in S['f']])
print('bbox m0',M[0].min(0),M[0].max(0)); print('bbox t0',T[0].min(0),T[0].max(0))
# which base is each target built on: per-axis median over a group is robust because each target only moves a small region
for name,g in (('0-39',T[:40]),('40-79',T[40:]),('even',T[::2]),('odd',T[1::2])):
    b=np.median(g,0); n=(np.linalg.norm(g-b,axis=2)>2e-4).sum(1); print(name,'moved verts per target: min/med/max',n.min(),int(np.median(n)),n.max())
for name,G in (('male',M),('female',F)):
    for tn,t in (('t[:40]',T[:40]),('t[40:]',T[40:])):
        b=np.median(t,0); d=np.linalg.norm(G-b,axis=2).mean(1); print(tn,'median vs nearest',name,'head',d.argmin(),f'{d.min()*1000:.2f}mm','vs mean head',f'{np.linalg.norm(G.mean(0)-b,axis=1).mean()*1000:.2f}mm')
