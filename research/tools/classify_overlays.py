import json,os,collections,numpy as np
from PIL import Image
from ddsread import open_rgba
OV=json.load(open('data/facial_overlays.json')); out={}
for k,(c,l) in enumerate(OV.items()):
    r=[]
    for n in l:
        p=f'data/tex/overlays/{n.lower()}.dds'
        if not os.path.exists(p): r.append('missing'); continue
        t=np.asarray(open_rgba(p).resize((256,256)),float)/255; a=t[:,:,3]; m=a>.3
        if m.sum()<4: m=a>=max(a.max()*.5,1/255)
        s=t[m][:,:3]; med=np.median(s,0); mean=s.mean(0)
        r.append('grey' if np.abs(med-.5).max()<.06 else 'mask' if mean[1]>2.2*max(mean[2],.02) and mean[2]<.08 else 'colour')
    out[c]=r; print(k,c,len(l),dict(collections.Counter(r)),'missing:',[n for n,x in zip(l,r) if x=='missing'][:4])
json.dump(out,open('data/overlay_kind.json','w'))
