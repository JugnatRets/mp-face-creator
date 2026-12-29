# Where does the eye atlas cell land on the head texture? Fit cell -> skin texture by least squares over position and size.
import numpy as np
from PIL import Image
E=Image.open('data/tex/eye/mp_eye_colour.dds').convert('RGBA')
for h,cells in (('000_a_whi',(0,1,4,5)),('021_a_whi',(0,))):
    S=np.asarray(Image.open(f'data/tex/skin/head_diff_{h}.dds').convert('RGB'),float)
    for cell in cells:
        c=E.crop((cell%8*64,cell//8*64,cell%8*64+64,cell//8*64+64)); best=[]
        def err(x,y,w,hh):
            t=np.asarray(c.resize((w,hh),Image.BILINEAR),float); a=t[:,:,3]/255; r=S[y:y+hh,x:x+w]
            if r.shape[:2]!=(hh,w): return 1e9
            return (np.abs(r-t[:,:,:3]).mean(2)*a).sum()/a.sum()
        g=[(err(x,y,w,hh),x,y,w,hh) for w in range(92,133,8) for hh in range(92,133,8) for x in range(380,512-w+1,4) for y in range(380,512-hh+1,4)]
        b=min(g)
        for step in (2,1):
            b=min([b]+[(err(b[1]+i*step,b[2]+j*step,b[3]+k*step,b[4]+l*step),b[1]+i*step,b[2]+j*step,b[3]+k*step,b[4]+l*step) for i in range(-3,4) for j in range(-3,4) for k in range(-3,4) for l in range(-3,4)])
        print(h,'cell',cell,'err %.2f  x=%d y=%d w=%d h=%d'%b)
a=np.asarray(E)[:64,:64,3]; print('cell alpha: corner',a[0,0],'centre',a[32,32],'edge mid',a[32,0],a[0,32],'coverage',(a>128).mean())
