# The guide's pictures: frames of the recording with everything personal made generic.
import sys
sys.path.insert(0, sys.argv[1] + '/lib')
from PIL import Image, ImageDraw, ImageFont
S, out = sys.argv[1], sys.argv[2]
YELLOW = (255, 210, 63); WHITE = (235, 235, 238); FAINT = (148, 149, 156); BLURPLE = (88, 101, 242)
ID = '123456789012345678'
def font(size, bold=False): return ImageFont.truetype('C:/Windows/Fonts/%s.ttf' % ('segoeuib' if bold else 'segoeui'), size)
def frame(n): return Image.open('%s/frames/f%04d.png' % (S, n)).convert('RGB')

def person(d, x, y, r):   # a plain avatar
    d.ellipse((x - r, y - r, x + r, y + r), fill=BLURPLE)
    d.ellipse((x - r * .34, y - r * .55, x + r * .34, y + r * .13), fill=WHITE)
    d.chord((x - r * .62, y + r * .18, x + r * .62, y + r * 1.05), 180, 360, fill=WHITE)

def ring(d, box, number=None, side='right'):
    x0, y0, x1, y1 = box
    d.rounded_rectangle(box, radius=9, outline=YELLOW, width=4)
    if number:
        cx, cy = (x1 + 20 if side == 'right' else x0 - 20), (y0 + y1) // 2
        d.ellipse((cx - 15, cy - 15, cx + 15, cy + 15), fill=YELLOW)
        d.text((cx, cy), str(number), fill=(20, 20, 20), font=font(21, True), anchor='mm')

def replace(im, box, text=None, size=13, bold=False, colour=WHITE, dx=0):
    fill = im.getpixel((box[2] - 1, box[1]))
    d = ImageDraw.Draw(im)
    d.rectangle(box, fill=fill)
    if text: d.text((box[0] + dx, (box[1] + box[3]) // 2), text, font=font(size, bold), fill=colour, anchor='lm')

def portal(n, name, bottom, rings, edits=()):
    im = frame(n)
    d = ImageDraw.Draw(im)
    d.rectangle((1218, 62, 1262, 96), fill=im.getpixel((1266, 78)))   # the account's picture
    person(d, 1239, 78, 14)
    for e in edits: replace(im, *e)
    d = ImageDraw.Draw(im)
    for r in rings: ring(d, *r)
    im.crop((0, 60, 1272, bottom)).save('%s/%s.png' % (out, name), optimize=True)

portal(2, 'new-application', 400, [((1084, 103, 1194, 141),)])
portal(10, 'create', 500, [((494, 396, 780, 428), 1, 'left'), ((640, 439, 786, 471), 2)])
# The client ID stands in a field of the OAuth2 page.
portal(33, 'add-redirect', 520, [((19, 250, 158, 279), 1), ((276, 468, 352, 496), 2)], [((284, 273, 420, 292), ID)])
portal(43, 'redirect', 430, [((276, 335, 1152, 368), 3, 'right')], [((284, 140, 420, 159), ID)])
portal(53, 'public-client', 706, [((1134, 206, 1175, 232), 1), ((949, 655, 1042, 688), 2)], [((284, 130, 420, 149), ID)])
portal(64, 'application-id', 590, [((19, 197, 158, 226), 1), ((397, 487, 443, 513), 2)],
       [((398, 473, 560, 484), ID, 11, True), ((398, 542, 720, 554), '0' * 64, 11, True)])

# The Discord app: a blank window, with only the parts that say nothing about anyone taken from the frame.
def blank(): return Image.new('RGB', (1280, 720), (26, 26, 30))

def shell():
    im = blank(); d = ImageDraw.Draw(im)
    d.rectangle((48, 56, 261, 720), fill=(32, 32, 36))
    for i in range(12):
        d.rounded_rectangle((11, 24 + i * 50, 38, 51 + i * 50), radius=9, fill=BLURPLE if i == 0 else (52, 53, 60))
    d.rounded_rectangle((54, 59, 256, 81), radius=5, fill=(44, 45, 50))
    d.text((155, 70), 'Find or start a conversation', font=font(12, True), fill=WHITE, anchor='mm')
    for i, word in enumerate(['Friends', 'Message Requests', 'Nitro', 'Shop', 'Quests']):
        d.text((81, 105 + i * 27), word, font=font(13), fill=FAINT, anchor='lm')
        d.ellipse((61, 100 + i * 27, 71, 110 + i * 27), fill=FAINT)
    d.text((60, 248), 'Direct Messages', font=font(12), fill=FAINT, anchor='lm')
    d.rounded_rectangle((54, 259, 256, 287), radius=6, fill=(54, 55, 61))
    for i in range(1, 7):
        person(d, 70, 273 + (i - 1) * 32, 11)
        d.text((89, 273 + (i - 1) * 32), 'Friend %d' % i, font=font(13), fill=WHITE if i == 1 else FAINT, anchor='lm')
    d.rounded_rectangle((8, 676, 254, 712), radius=8, fill=(38, 39, 44))
    person(d, 28, 694, 12)
    d.text((47, 694), 'You', font=font(13, True), fill=WHITE, anchor='lm')
    return im

menu = frame(108).crop((441, 326, 585, 712))
im = shell(); d = ImageDraw.Draw(im)
person(d, 285, 70, 10); d.text((303, 70), 'Friend 1', font=font(13, True), fill=WHITE, anchor='lm')
for who, words, y in [('You', 'Are we still on for tonight?', 190), ('Friend 1', 'Yes, see you at eight.', 250), ('You', 'Great!', 310)]:
    person(d, 286, y + 8, 13)
    d.text((310, y), who, font=font(13, True), fill=WHITE, anchor='lm')
    d.text((310, y + 18), words, font=font(13), fill=(215, 216, 220), anchor='lm')
d.rounded_rectangle((270, 676, 1270, 712), radius=8, fill=(38, 39, 44))
d.text((310, 694), 'Message @Friend 1', font=font(13), fill=FAINT, anchor='lm')
im.paste(menu, (520, 270))
ring(ImageDraw.Draw(im), (523, 530, 663, 558))
im.crop((262, 160, 720, 580)).save(out + '/message-menu.png', optimize=True)

# The cogwheel beside the name, with the buttons next to it taken from the frame.
im = shell()
im.paste(frame(89).crop((150, 682, 250, 706)), (150, 682))
ring(ImageDraw.Draw(im), (224, 681, 250, 707), 1)
im.crop((0, 600, 420, 720)).save(out + '/cogwheel.png', optimize=True)

whole = frame(96)
im = Image.eval(shell(), lambda v: v // 3); d = ImageDraw.Draw(im)
d.rounded_rectangle((174, 48, 1106, 670), radius=10, fill=whole.getpixel((700, 400)))
d.line((342, 48, 342, 670), fill=(50, 51, 56))
im.paste(whole.crop((184, 140, 332, 612)), (184, 140))     # the menu of the settings
im.paste(whole.crop((350, 56, 1100, 230)), (350, 56))      # the Developer page
d = ImageDraw.Draw(im)
person(d, 207, 80, 16); d.text((232, 80), 'You', font=font(14, True), fill=WHITE, anchor='lm')
ring(d, (184, 563, 332, 592), 2); ring(d, (920, 126, 962, 150), 3)
im.crop((174, 48, 1106, 670)).save(out + '/developer-mode.png', optimize=True)
