import numpy as np, json, glob, os, sys
from PIL import Image, ImageDraw
from ddsread import open_rgba
D='data/'; Z=np.load(D+'morphs.npz'); HEADS=Z['heads']; MIC=Z['micro']; IDX=Z['idx'].reshape(-1,3).astype(int); UV=HEADS[0][:,6:8]
OV=json.load(open(D+'facial_overlays.json')); CAT=list(OV); KIND=json.load(open(D+'overlay_kind.json'))
img=lambda p:np.asarray(open_rgba(p).resize((512,512),Image.BILINEAR),float)/255
SK={int(os.path.basename(p)[10:13]):p for p in glob.glob(D+'tex/skin/head_diff_*.dds')}
PAL={1:np.asarray(Image.open(D+'tex/share/mp_hair_tint.dds').convert('RGB'),float)/255,2:np.asarray(Image.open(D+'tex/share/mp_makeup_tint.dds').convert('RGB'),float)/255}
EYE=Image.open(D+'tex/eye/mp_eye_colour.dds').convert('RGBA')
lerp=lambda a,b,t:a+(b-a)*t
def shape(o):
    P=lerp(lerp(HEADS[o['ShapeFatherId']],HEADS[o['ShapeMotherId']],o['ShapeVal']),HEADS[o['ShapeOverrideId']],o['OverrideVal'])[:,:3].astype(float)
    for k,f in enumerate(o['features']):
        m=(2*k+(f>0)) if k<18 else 18+k   # negative = first morph of the pair, positive = second
        P+=abs(f)*MIC[m]
    return P
TINT={1:1,2:1,10:1,4:1,5:2,8:2}   # overlay id -> palette, as Menyoo's GetPedHeadOverlayColourType
def skin(o,over=True):
    T=lerp(lerp(img(SK[o['ToneFatherId']]),img(SK[o['ToneMotherId']]),o['ToneVal']),img(SK[o['ToneOverrideId']]),o['OverrideVal'])[:,:,:3]
    miss=[]
    for k in ((7,0,6,3,9,5,4,8,2,1) if over else ()):
        i,c,c2,op=o['overlays'][k]; i=int(i)
        if i>=255 or i<0 or i>=len(OV[CAT[k]]): continue
        p=D+'tex/overlays/'+OV[CAT[k]][i].lower()+'.dds'
        if not os.path.exists(p): miss.append(OV[CAT[k]][i]); continue
        t=img(p); a=t[:,:,3:]*op; rgb=t[:,:,:3]; kind=KIND[CAT[k]][i]; tinted=kind=='mask'
        if k in TINT and c>=0 and tinted:   # psPaletteBlend
            pal=PAL[TINT[k]]; g=np.clip((t[:,:,1]*63).round().astype(int),0,63); rgb=lerp(pal[int(c)][g],pal[max(int(c2),0)][g],t[:,:,:1]); T=lerp(T,rgb,a)
        elif kind=='grey': T=lerp(T,np.where(T<.5,2*T*rgb,1-2*(1-T)*(1-rgb)),a)   # psOverlay
        else: T=lerp(T,rgb,a)   # plain alpha
    e=int(o['EyeColour'])
    if 0<=e<32:
        x0,y0,x1,y1=400,402,502,504; c=np.asarray(EYE.crop((e%8*64,e//8*64,e%8*64+64,e//8*64+64)).resize((x1-x0,y1-y0),Image.BILINEAR),float)/255
        T=T.copy(); T[y0:y1,x0:x1]=lerp(T[y0:y1,x0:x1],c[:,:,:3],c[:,:,3:])
    return T,miss
key=np.unique(np.round(HEADS[0][:,:3],5),axis=0,return_inverse=True)[1].ravel()
def normals(P):
    n=np.cross(P[IDX[:,1]]-P[IDX[:,0]],P[IDX[:,2]]-P[IDX[:,0]]); a=np.zeros((key.max()+1,3))
    for j in range(3): np.add.at(a,key[IDX[:,j]],n)
    n=a[key]; return n/np.maximum(np.linalg.norm(n,axis=1,keepdims=True),1e-12)
def render(P,T,yaw=0,S=420):
    N=normals(P); 
    if (N[:,1]*(P[:,1]-P[:,1].mean())).sum()<0: N=-N
    a=np.radians(yaw); R=np.array([[np.cos(a),-np.sin(a),0],[np.sin(a),np.cos(a),0],[0,0,1]]); Q=P@R.T; M=N@R.T
    cam=1.1; d=Q[:,1]+cam; f=S*3.55*cam/1.1; X=S/2+Q[:,0]/d*f*.98; Y=S*.52-(Q[:,2]-0.68)/d*f*.98
    zb=np.full((S,S),1e9); C=np.zeros((S,S,3))+np.array([.16,.17,.2])
    L=[(np.array([-.45,-.8,.45]),1.0),(np.array([.8,-.45,.1]),.32)]; L=[(l/np.linalg.norm(l),w) for l,w in L]
    for t in IDX:
        x,y=X[t],Y[t]; ar=(x[1]-x[0])*(y[2]-y[0])-(x[2]-x[0])*(y[1]-y[0])
        if abs(ar)<1e-9: continue
        x0,x1,y0,y1=max(int(x.min()),0),min(int(x.max())+2,S),max(int(y.min()),0),min(int(y.max())+2,S)
        if x0>=x1 or y0>=y1: continue
        gx,gy=np.meshgrid(np.arange(x0,x1)+.5,np.arange(y0,y1)+.5)
        w1=((gx-x[0])*(y[2]-y[0])-(x[2]-x[0])*(gy-y[0]))/ar; w2=((x[1]-x[0])*(gy-y[0])-(gx-x[0])*(y[1]-y[0]))/ar; w0=1-w1-w2
        z=w0*d[t[0]]+w1*d[t[1]]+w2*d[t[2]]; ok=(w0>=-1e-6)&(w1>=-1e-6)&(w2>=-1e-6)&(z<zb[y0:y1,x0:x1])
        if not ok.any(): continue
        W=np.stack([w0[ok],w1[ok],w2[ok]],1); n=W@M[t]; n/=np.linalg.norm(n,axis=1,keepdims=True); uv=(W@UV[t])%1
        u=np.minimum(uv*512,511.0).astype(int); c=T[u[:,1],u[:,0]]; li=.34+sum(w*np.clip(n@l,0,1) for l,w in L)
        C[y0:y1,x0:x1][ok]=np.clip(c**2.2*li[:,None],0,1)**(1/2.2); zb[y0:y1,x0:x1][ok]=z[ok]
    return Image.fromarray((C*255).astype('u1'))
def grid(cells,cols,out,S=420):
    im=Image.new('RGB',(cols*S,((len(cells)+cols-1)//cols)*(S+22)),(20,20,24)); dr=ImageDraw.Draw(im)
    for k,(i,t) in enumerate(cells): im.paste(i,(k%cols*S,k//cols*(S+22)+22)); dr.text((k%cols*S+8,k//cols*(S+22)+5),t,fill=(230,230,230))
    im.save(out)
if __name__=='__main__':
    R=json.load(open(D+'outfits.json')); by={r['file']:r for r in R}
    base=dict(ShapeFatherId=0,ShapeMotherId=21,ShapeOverrideId=0,ToneFatherId=0,ToneMotherId=21,ToneOverrideId=0,ShapeVal=0.,ToneVal=0.,OverrideVal=0.,EyeColour=2,features=[0.]*20,overlays=[(255,0,0,0)]*13)
    if sys.argv[1]=='mix': grid([(render(shape(o),skin(o)[0]),f'Benjamin (0) -> Hannah (21)  mix {m}') for m in (0,.5,1) for o in [dict(base,ShapeVal=m,ToneVal=m)]]+[(render(shape(o),skin(o)[0]),t) for t,fs in (('nose wide +1',{0:1}),('jaw square +1',{14:1}),('chin out +1',{16:1})) for o in [dict(base,ShapeVal=.5,ToneVal=.5,features=[float(fs.get(i,0)) for i in range(20)])]],3,D+'proof_mix.png')
    else:
        cells=[]
        for name in sys.argv[2:]:
            o=by[name]; T,m=skin(o); P=shape(o); print(name,o['model'],'ids',o['ShapeFatherId'],o['ShapeMotherId'],o['ShapeOverrideId'],'missing overlays',m); cells+=[(render(P,T,y),f'{name}  yaw {y}') for y in (0,38)]
        grid(cells,2 if len(cells)<4 else 4,D+'proof_outfits.png')
