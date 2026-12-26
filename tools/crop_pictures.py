#!/usr/bin/env python3
"""Crops the user's remade pictures (NEW REAH folder) to the sizes the mod ships, into <folder>/crops/.

Usage: python3 tools/crop_pictures.py ["/home/manny/Pictures/rhea_/NEW REAH/"]
Needs Pillow. Review the crops before copying them into Server/Characters/rhea (see CLAUDE.md, "Her pictures").
The centre fractions per picture keep her head in frame; change them when a picture is redone.
"""
import os, sys
from PIL import Image
src=(sys.argv[1] if len(sys.argv)>1 else "/home/manny/Pictures/rhea_/NEW REAH/").rstrip("/")+"/"; out=src+"crops/"; os.makedirs(out, exist_ok=True)
def load(n): return Image.open(src+n).convert("RGB")
def box(im, w, h, cx, cy):
    # largest w:h box centred on (cx, cy) as fractions, kept inside the image
    W,H=im.size; r=w/h
    bw,bh=(W,W/r) if W/H<r else (H*r,H)
    x=min(max(cx*W-bw/2,0),W-bw); y=min(max(cy*H-bh/2,0),H-bh)
    return im.crop((round(x),round(y),round(x+bw),round(y+bh))).resize((w,h),Image.LANCZOS)
def save(im,name): im.save(out+name,quality=92); print(name, im.size)
# Quest pictures, 628x354: (file, out name, centre x, centre y)
quest=[("rhea_coffee_v2.jpeg","rhea_quest.jpg",.5,.38),("rhea_medstation_v2.jpeg","rhea_medstation.jpg",.5,.5),
       ("rhea_radio_v2.jpeg","rhea_radio.jpg",.5,.42),("rhea_cigarette_v2.jpeg","rhea_cigarette.jpg",.5,.55),
       ("rhea_smile_v2.jpeg","rhea_smile.jpg",.5,.40),("rhea_checkup_v2.jpeg","rhea_checkup.jpg",.5,.5),
       ("rhea_reading_v2.jpeg","rhea_reading.jpg",.5,.5),("hot-coffee_v2.jpeg","rhea_hotcoffee.jpg",.5,.5),
       ("rhea_rifle_v2.jpeg","rhea_rifle.jpg",.5,.5)]
for f,n,cx,cy in quest: save(box(load(f),628,354,cx,cy),n)
# Geared quest picture: the square portrait on its own grey, as before
g=load("rhea_geared_v2.jpeg"); bg=g.getpixel((8,8))
c=Image.new("RGB",(628,354),bg); c.paste(g.resize((354,354),Image.LANCZOS),(137,0)); save(c,"rhea_geared.jpg")
# Portraits 600x800, to the waist
save(box(load("rhea_casual_v2.jpeg"),600,800,.62,.5),"portrait.jpg")
save(box(load("rhea_casual_ADIK_v2.jpeg"),600,800,.62,.5),"portrait-adik.jpg")
save(box(load("rhea_geared_masked_ADIK_V2.jpeg"),600,800,.5,.5),"portrait-geared-adik.jpg")
save(box(load("rhea_geared_masked.jpeg"),600,800,.5,.5),"portrait-geared.jpg")
# Trader photo 256, head and chest (box in fractions of the square original; named for its new address)
W=g.size[0]; a=g.crop(tuple(round(f*W) for f in (.322,.068,.752,.498))).resize((256,256),Image.LANCZOS)
a.save(out+"rhea_geared_v4.png"); print("rhea_geared_v4.png",a.size)
