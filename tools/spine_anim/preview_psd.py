import sys
from psd_tools import PSDImage
from PIL import Image, ImageDraw
psd=PSDImage.open(sys.argv[1]); out=sys.argv[2]
print(psd.size)
psd.composite().save(out+'_comp.png')
ls=[l for l in psd.descendants() if not l.is_group()]
W=220; cols=6; rows=(len(ls)+cols-1)//cols
sheet=Image.new('RGBA',(cols*W,rows*(W+18)),(60,60,70,255)); d=ImageDraw.Draw(sheet)
for i,l in enumerate(ls):
    im=l.composite()
    if im is None: continue
    im.thumbnail((W-6,W-6)); x=(i%cols)*W; y=(i//cols)*(W+18)
    sheet.alpha_composite(im.convert('RGBA'),(x+3,y+3)); d.text((x+3,y+W),f"{l.name} {l.bbox}",fill='white')
sheet.save(out+'_layers.png')
