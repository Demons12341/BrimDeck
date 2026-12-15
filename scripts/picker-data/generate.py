# Builds src/BrimDeck.Core/Picker/PickerData.json, the emoji, kaomoji and symbols of the clipboard page's "表情" and "符号".
#
#   python scripts/picker-data/generate.py [download folder]
#
# The emoji come from Unicode's emoji-test.txt (fully qualified, no skin tones; flags of subdivisions left out, as Windows
# draws them as a plain black flag). Names and keywords come from Unicode CLDR (Chinese and English). The symbols and their
# groups, the Chinese names CLDR lacks, and the kaomoji are BrimDeck's own (symbols.txt, kaomoji.txt). BrimDeck itself leaves
# out, on the computer it runs on, the emoji the system's emoji font cannot draw as one picture (PickerFonts).
# The data files are under the Unicode License v3 (ThirdPartyNotices.txt).
import json, os, re, sys, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..'))
OUT = os.path.join(ROOT, 'src', 'BrimDeck.Core', 'Picker', 'PickerData.json')
CACHE = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.environ.get('TEMP', '/tmp'), 'brimdeck-picker-data')
CLDR = 'https://raw.githubusercontent.com/unicode-org/cldr-json/main/cldr-json/'
SOURCES = {
    'emoji-test.txt': 'https://www.unicode.org/Public/emoji/latest/emoji-test.txt',
    'UnicodeData.txt': 'https://www.unicode.org/Public/UCD/latest/ucd/UnicodeData.txt',
    'zh.json': CLDR + 'cldr-annotations-full/annotations/zh/annotations.json',
    'zh-derived.json': CLDR + 'cldr-annotations-derived-full/annotationsDerived/zh/annotations.json',
    'en.json': CLDR + 'cldr-annotations-full/annotations/en/annotations.json',
    'en-derived.json': CLDR + 'cldr-annotations-derived-full/annotationsDerived/en/annotations.json',
}

def fetch(name):
    path = os.path.join(CACHE, name)
    if not os.path.exists(path):
        os.makedirs(CACHE, exist_ok=True)
        with urllib.request.urlopen(SOURCES[name]) as r, open(path, 'wb') as f: f.write(r.read())
    return path

def bare(text): return text.replace('️', '')

def annotations(lang):
    found = {}
    for name, key in ((lang + '-derived.json', 'annotationsDerived'), (lang + '.json', 'annotations')):
        data = json.load(open(fetch(name), encoding='utf-8'))[key]['annotations']
        for text, a in data.items(): found[bare(text)] = a
    return found

ZH, EN = annotations('zh'), annotations('en')
UNICODE_NAMES = {}
for line in open(fetch('UnicodeData.txt'), encoding='utf-8'):
    f = line.split(';')
    if f[1] and not f[1].startswith('<'): UNICODE_NAMES[int(f[0], 16)] = f[1].lower()

def names(text, own_zh=None, own_kw=()):
    zh, en = ZH.get(bare(text), {}), EN.get(bare(text), {})
    zh_name = own_zh or (zh.get('tts') or [''])[0]
    en_name = (en.get('tts') or [''])[0] or (UNICODE_NAMES.get(ord(text[0]), '') if len(text) == 1 else '')
    words = []
    for w in list(own_kw) + zh.get('default', []) + en.get('default', []):
        if w and w not in words and w != zh_name and w != en_name: words.append(w)
    return [text, zh_name, en_name, words]

# ---- Emoji ----
GROUPS = {'Smileys & Emotion': ('笑脸与情感', 'smileys'), 'People & Body': ('人物与身体', 'people'), 'Animals & Nature': ('动物与自然', 'nature'),
          'Food & Drink': ('食物与饮料', 'food'), 'Travel & Places': ('旅行与地点', 'travel'), 'Activities': ('活动', 'activities'),
          'Objects': ('物品', 'objects'), 'Symbols': ('标志', 'signs'), 'Flags': ('标志', 'signs')}
SIGNS_EN = 'Symbols and flags'
emoji, order, group = {}, [], None
for line in open(fetch('emoji-test.txt'), encoding='utf-8'):
    if line.startswith('# group:'): group = line[8:].strip(); continue
    m = re.match(r'^([0-9A-F ]+?)\s*;\s*fully-qualified\s*#\s*(\S+)\s+E[\d.]+\s', line)
    if not m or group == 'Component': continue
    points = [int(x, 16) for x in m.group(1).split()]
    if any(0x1F3FB <= p <= 0x1F3FF for p in points) or any(0xE0020 <= p <= 0xE007F for p in points): continue
    zh, gid = GROUPS[group]
    if gid not in emoji: emoji[gid] = {'id': gid, 'zh': zh, 'en': SIGNS_EN if gid == 'signs' else group, 'items': []}; order.append(gid)
    emoji[gid]['items'].append(names(m.group(2)))

# ---- Symbols (symbols.txt): "# id|中文名|English name" starts a group; then one symbol a line: "symbol|中文名|关键词 关键词" ----
symbols, current = [], None
for line in open(os.path.join(HERE, 'symbols.txt'), encoding='utf-8'):
    line = line.rstrip('\n')
    if not line.strip(): continue
    if line.startswith('# '):
        gid, zh, en = line[2:].split('|'); current = {'id': gid, 'zh': zh, 'en': en, 'items': []}; symbols.append(current); continue
    text, zh, kw = (line.split('|') + ['', ''])[:3]
    item = names(text, zh or None, kw.split())
    if not item[1]: raise SystemExit('No Chinese name: ' + text)
    current['items'].append(item)

# ---- Kaomoji (kaomoji.txt), separated by tabs, as some kaomoji hold "|": kaomoji, 中文关键词, English keywords ----
kaomoji = []
for line in open(os.path.join(HERE, 'kaomoji.txt'), encoding='utf-8'):
    line = line.rstrip('\n')
    if not line.strip(): continue
    text, zh, en = line.split(chr(9))
    kaomoji.append([text, '', '', zh.split() + en.split()])

data = {'emoji': [emoji[g] for g in order], 'kaomoji': kaomoji, 'symbols': symbols}
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, 'w', encoding='utf-8', newline='\n') as f: json.dump(data, f, ensure_ascii=False, separators=(',', ':'))
print(OUT, sum(len(g['items']) for g in data['emoji']), 'emoji,', len(kaomoji), 'kaomoji,', sum(len(g['items']) for g in symbols), 'symbols')
