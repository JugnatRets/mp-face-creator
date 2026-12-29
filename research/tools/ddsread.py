import numpy as np
from PIL import Image
def open_rgba(p):
    try: return Image.open(p).convert('RGBA')
    except NotImplementedError:      # A8: GPU samples it as rgb=0, a=value
        b=open(p,'rb').read(); h,w=np.frombuffer(b,'<u4',2,12); a=np.frombuffer(b,'u1',int(w*h),128).reshape(h,w)
        o=np.zeros((h,w,4),'u1'); o[:,:,3]=a; return Image.fromarray(o)
