import numpy as np, zlib, struct
def write_png(path, rgb):  # rgb uint8 HxWx3
    h,w,_=rgb.shape
    raw=b''.join(b'\x00'+rgb[y].tobytes() for y in range(h))
    def chunk(t,d): return struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d)&0xffffffff)
    open(path,'wb').write(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',w,h,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(raw,6))+chunk(b'IEND',b''))
def tone(x, white):
    y=np.clip(x/white,0,None); y=y/(1+y)*2  # 1 at white
    return (np.clip(y,0,1)**(1/2.2)*255+0.5).astype(np.uint8)
