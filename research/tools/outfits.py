import re,glob,collections,json,os
root=r"D:\SteamLibrary\steamapps\common\Grand Theft Auto V\menyooStuff\Outfit"
def parse(p):
    s=open(p,encoding='latin1').read(); a=s.find('<HeadFeatures'); b=s.find('</HeadFeatures>')
    if a<0 or b<0: return None
    h=s[a:b]; g=lambda t,d=0:float(m.group(1)) if (m:=re.search(rf'<{t}>([^<]*)<',h)) else d
    r={k:int(g(k)) for k in ('ShapeFatherId','ShapeMotherId','ShapeOverrideId','ToneFatherId','ToneMotherId','ToneOverrideId','HairColour','HairColourStreaks','EyeColour')}
    r.update({k:g(k) for k in ('ShapeVal','ToneVal','OverrideVal','IsP')})
    ff=h[h.find('<FacialFeatures>'):h.find('</FacialFeatures>')]; r['features']=[float(x) for x in re.findall(r'<\w+>([-\d.eE+]+)</',ff)]
    r['overlays']=[tuple(float(x) for x in t) for t in re.findall(r'index="(-?\d+)" colour="(-?\d+)" colourSecondary="(-?\d+)" opacity="([-\d.eE+]+)"',h)]
    m=re.search(r'<ModelHash>(0x[0-9a-fA-F]+)',s); r['model']=m.group(1).lower() if m else ''; r['file']=os.path.relpath(p,root); return r
if __name__=='__main__':
    R=[r for p in glob.glob(root+r'\**\*.xml',recursive=True) if (r:=parse(p))]
    print('faces parsed',len(R),collections.Counter(r['model'] for r in R)); 
    print('feature counts',collections.Counter(len(r['features']) for r in R),'overlay counts',collections.Counter(len(r['overlays']) for r in R))
    big=[r for r in R if max(r['ShapeFatherId'],r['ShapeMotherId'],r['ShapeOverrideId'],r['ToneFatherId'],r['ToneMotherId'],r['ToneOverrideId'])>45]
    print('using head IDs over 45:',len(big), 'max id',max(max(r['ShapeFatherId'],r['ShapeMotherId'],r['ShapeOverrideId']) for r in R))
    out=[f for r in R for f in r['features'] if abs(f)>1.0001]; print('slider values beyond +-1:',len(out),min(out,default=0),max(out,default=0))
    print('neg values on one-way sliders: chin_bum',sum(r['features'][18]<0 for r in R if len(r['features'])>19),' neck',sum(r['features'][19]<0 for r in R if len(r['features'])>19),' cheek puffed side',sum(r['features'][10]<0 for r in R if len(r['features'])>19))
    json.dump(R,open('data/outfits.json','w'))
