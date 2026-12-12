from pathlib import Path
import struct, zlib, math
root=Path(__file__).parent
svg='''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"><defs><linearGradient id="plum" x2="0" y2="1"><stop stop-color="#684A70"/><stop offset="1" stop-color="#35243F"/></linearGradient><linearGradient id="gold" x2="0" y2="1"><stop stop-color="#F5D48F"/><stop offset="1" stop-color="#D5954C"/></linearGradient></defs><rect x="10" y="12" width="236" height="236" rx="53" fill="#26182B" opacity=".46"/><rect x="10" y="8" width="236" height="236" rx="53" fill="url(#plum)"/><rect x="17" y="15" width="222" height="222" rx="47" fill="none" stroke="#BA93B8" stroke-opacity=".4" stroke-width="2"/><path d="M61 75 130 54 160 165 88 184Z" fill="#D99C5C"/><path d="M96 65H161L200 103V182H96Z" fill="#FFF2D6"/><path d="M161 65 200 103H161Z" fill="#E8BC75"/><rect x="112" y="111" width="60" height="8" rx="4" fill="#7D526D"/><rect x="112" y="131" width="48" height="7" rx="3.5" fill="#A97581"/><rect x="49" y="177" width="158" height="21" rx="8" fill="url(#gold)"/><rect x="56" y="181" width="144" height="2.5" rx="1.25" fill="#FBE9C2"/></svg>'''
(root/'paperstand.svg').write_text(svg,encoding='utf-8')
def rr(x,y,x1,y1,x2,y2,r):
    cx=max(x1+r,min(x,x2-r)); cy=max(y1+r,min(y,y2-r))
    return (x-cx)**2+(y-cy)**2<=r*r
def poly(x,y,pts):
    sign=None
    for (ax,ay),(bx,by) in zip(pts,pts[1:]+pts[:1]):
        cr=(bx-ax)*(y-ay)-(by-ay)*(x-ax)
        if cr:
            pos=cr>0
            if sign is not None and pos!=sign:return False
            sign=pos
    return True
def blend(a,b,t): return tuple(round(x*(1-t)+y*t) for x,y in zip(a,b))
def paint(x,y):
    if not rr(x,y,10,8,246,244,53):
        return (38,24,43,117) if rr(x,y,10,12,246,248,53) else (0,0,0,0)
    color=blend((104,74,112),(53,36,63),max(0,min(1,(y-8)/236)))
    if rr(x,y,16,14,240,238,49) and not rr(x,y,18,16,238,236,47):
        color=blend(color,(186,147,184),.4)
    if poly(x,y,[(61,75),(130,54),(160,165),(88,184)]):color=(217,156,92)
    if poly(x,y,[(96,65),(161,65),(200,103),(200,182),(96,182)]):color=(255,242,214)
    if poly(x,y,[(161,65),(200,103),(161,103)]):color=(232,188,117)
    if rr(x,y,112,111,172,119,4):color=(125,82,109)
    if rr(x,y,112,131,160,138,3.5):color=(169,117,129)
    if rr(x,y,49,177,207,198,8):color=blend((245,212,143),(213,149,76),(y-177)/21)
    if rr(x,y,56,181,200,183.5,1.25):color=(251,233,194)
    return (*color,255)
def chunk(k,v):
    return struct.pack('>I',len(v))+k+v+struct.pack('>I',zlib.crc32(k+v)&0xffffffff)
def png(n):
    s=4 if n<=64 else 2
    raw=bytearray()
    for yy in range(n):
        raw.append(0)
        for xx in range(n):
            sums=[0,0,0,0]
            for sy in range(s):
                for sx in range(s):
                    p=paint((xx+(sx+.5)/s)*256/n,(yy+(sy+.5)/s)*256/n)
                    for k in range(3):sums[k]+=p[k]*p[3]
                    sums[3]+=p[3]
            raw.extend([round(sums[k]/sums[3]) if sums[3] else 0 for k in range(3)]+[round(sums[3]/(s*s))])
    return b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',n,n,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(raw,9))+chunk(b'IEND',b'')
sizes=[16,20,24,32,40,48,64,128,256]
images=[png(n) for n in sizes]
head=struct.pack('<HHH',0,1,len(images)); pos=6+16*len(images)
for n,b in zip(sizes,images):
    head+=struct.pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(b),pos);pos+=len(b)
(root/'paperstand.ico').write_bytes(head+b''.join(images))
(root/'paperstand.png').write_bytes(images[-1])
print('Paperstand icon: '+', '.join(map(str,sizes)))
