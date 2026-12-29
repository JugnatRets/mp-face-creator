import ctypes,sys,glob,os
D=ctypes.WinDLL('d3dcompiler_47.dll')
def dis(b):
    blob=ctypes.c_void_p(); hr=D.D3DDisassemble(b,ctypes.c_size_t(len(b)),0,None,ctypes.byref(blob))
    if hr: return f'; failed {hr&0xffffffff:x}'
    vt=ctypes.cast(ctypes.cast(blob,ctypes.POINTER(ctypes.c_void_p))[0],ctypes.POINTER(ctypes.c_void_p))
    gp=ctypes.WINFUNCTYPE(ctypes.c_void_p,ctypes.c_void_p)(vt[3])(blob); gs=ctypes.WINFUNCTYPE(ctypes.c_size_t,ctypes.c_void_p)(vt[4])(blob)
    return ctypes.string_at(gp,gs).decode('latin1').rstrip('\0')
for f in sorted(glob.glob(sys.argv[1]+'/*.dxbc')): open(f[:-5]+'.asm','w').write(dis(open(f,'rb').read()))
